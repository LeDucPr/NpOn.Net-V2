using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.NpOn.ZeroMqExtCm.Commands;
using Common.Infrastructures.NpOn.ZeroMqExtCm.Connections;
using Common.Infrastructures.NpOn.ZeroMqExtCm.Results;

namespace Common.Infrastructures.NpOn.ZeroMqExtCm.TwoWay;

public class ZeroMqTwoWayProvider : IZeroMqTwoWayProvider
{
    public int HandlerCount { get; private set; }
    public IDbDriverFactory? Factory { get; set; }
    public EDb DbType { get; set; }

    private readonly List<BaseZeroMqTwoWayHandler> _handlers = [];
    private readonly ZeroMqConnectOption _connectOption;
    private bool _isDestroyed;

    public bool BuildFactory(out string? errorString)
    {
        errorString = null;

        if (Factory != null)
        {
            Factory.Reset().GetAwaiter().GetResult();
            Factory = null;
        }

        _isDestroyed = false;

        // Bind only ONE server RouterSocket per endpoint; binding HandlerCount times causes AddressAlreadyInUseException.
        const int serverConnectionCount = 1;
        if (HandlerCount > 0)
        {
            _connectOption.IsServerMode = true;
        }

        Factory = new ZeroMqDriverFactory(_connectOption, serverConnectionCount);

        if (_handlers.Count == 0)
            return true;

        NpOnDbConnection? connection = null;
        try
        {
            connection = Factory.GetConnectionAsync().GetAwaiter().GetResult();
            if (connection == null)
            {
                errorString = "Failed to acquire ZeroMQ server connection.";
                return false;
            }

            foreach (var handler in _handlers)
            {
                var channel = handler.Channel;
                Func<string, Task<string>> callback = async payload =>
                    await handler.ParseAndTriggerAsync(payload).ConfigureAwait(false);

                var command = new ZeroMqCommand(channel, callback);
                var result = connection.Driver.Execute(command).GetAwaiter().GetResult();
                if (!(result?.Status ?? false))
                {
                    errorString = $"Failed to register handler for channel {channel}.";
                    return false;
                }
            }

            return true;
        }
        finally
        {
            if (connection != null)
            {
                Factory.ReleaseConnection(connection);
            }
        }
    }

    public ZeroMqTwoWayProvider(INpOnConnectOption connectOption)
    {
        DbType = EDb.ZeroMqRunAsDbFlow;
        connectOption = connectOption.SetSessionTimeout(0);
        if (connectOption is not ZeroMqConnectOption zmqConnectOption)
            throw new ArgumentException(
                $"Expected {nameof(ZeroMqConnectOption)} but received {connectOption.GetType().Name}.",
                nameof(connectOption));
        _connectOption = zmqConnectOption;
    }

    public static ZeroMqTwoWayProvider? operator +(ZeroMqTwoWayProvider? factory,
        BaseZeroMqTwoWayHandler? handler)
    {
        if (factory == null || handler == null)
            return factory;

        if (factory._isDestroyed)
            throw new ObjectDisposedException(nameof(ZeroMqTwoWayProvider),
                "Cannot add handlers after DestroyInternal has been called.");

        factory._handlers.Add(handler);
        factory.HandlerCount++;
        return factory;
    }

    public void DestroyInternal()
    {
        if (_isDestroyed) return;
        _isDestroyed = true;

        if (Factory != null)
        {
            Factory.Reset().GetAwaiter().GetResult();
            Factory = null;
        }

        _handlers.Clear();
        HandlerCount = 0;
    }

    public Task<INpOnWrapperResult?> SendAsync<TRequest>(TRequest request)
    {
        if (request is ZeroMqMessage zMsg && !string.IsNullOrWhiteSpace(zMsg.Channel))
        {
            return SendRawAsync(zMsg.Channel, zMsg.Payload ?? string.Empty);
        }

        string resolvedChannel = _handlers.Count == 1
            ? _handlers[0].Channel
            : typeof(TRequest).Name;

        return SendAsync(resolvedChannel, request);
    }

    public Task<INpOnWrapperResult?> SendAsync<TRequest>(string channel, TRequest request)
    {
        if (string.IsNullOrWhiteSpace(channel))
            throw new ArgumentException("Target ZeroMQ channel must not be empty.", nameof(channel));

        var json = JsonModeWithCache.ToJson(request) ?? string.Empty;
        return SendRawAsync(channel, json);
    }

    private async Task<INpOnWrapperResult?> SendRawAsync(string channel, string payload)
    {
        var command = new ZeroMqCommand(channel, payload);
        if (Factory == null)
            return new ZeroMqResultSetWrapper().SetFail(EDbError.Connection);

        NpOnDbConnection? connection = null;
        try
        {
            connection = await Factory.GetConnectionAsync().ConfigureAwait(false);
            if (connection == null)
                return new ZeroMqResultSetWrapper().SetFail(EDbError.Connection);

            if (connection.Driver is not ZeroMqDriver zmqDriver)
                return new ZeroMqResultSetWrapper().SetFail(EDbError.Connection);

            return await zmqDriver.Execute(command).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return new ZeroMqResultSetWrapper().SetFail(EDbError.Connection);
        }
        finally
        {
            if (connection != null)
            {
                Factory.ReleaseConnection(connection);
            }
        }
    }

    public void Dispose()
    {
        DestroyInternal();
    }
}
