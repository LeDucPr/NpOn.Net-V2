using System.Text;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectCachings;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.Transactions;
using Common.Infrastructures.NpOn.ZeroMqExtCm.Commands;
using Common.Infrastructures.NpOn.ZeroMqExtCm.Results;
using NetMQ;
using NetMQ.Sockets;

namespace Common.Infrastructures.NpOn.ZeroMqExtCm.Connections;

public class ZeroMqDriver : NpOnDbDriver
{
    private const byte FrameFlagRequest = 0;
    private const byte FrameFlagReply = 1;
    private const byte FrameFlagReplyError = 2;
    private const int DefaultHighWatermark = 10_000;
    private static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(5);

    private NetMQSocket? _socket;
    private NetMQPoller? _poller;
    private NetMQQueue<NetMQMessage>? _sendQueue;
    private bool _isServerMode;
    private volatile bool _isConnected;

    protected readonly IObjectPool<ZeroMqResultSetWrapper>? ResultSetPool;

    public override string Name { get; set; } = "NpOn-V2.ZeroMqDriver";
    public override string Version { get; set; } = "4.0.4.2";

    // Strict NetMQ thread-affinity: never read socket.Options cross-thread.
    public override bool IsValidSession => _isConnected;

    private readonly WrapperCacheStore<string, Func<string, Task<string>>> _callbacks = new();
    private readonly WrapperCacheStore<string, TaskCompletionSource<INpOnWrapperResult>> _pendingRequests = new();

    public ZeroMqDriver(INpOnConnectOption option, IObjectPoolStore? objectPoolStore = null) : base(option)
    {
        if (objectPoolStore != null)
        {
            ResultSetPool = objectPoolStore.GetPool(() => new ZeroMqResultSetWrapper());
        }
    }

    public override async Task ConnectAsync(CancellationToken cancellationToken)
    {
        if (_isConnected) return;

        await DisconnectAsync().ConfigureAwait(false);

        _isServerMode = Option is ZeroMqConnectOption zOpt && zOpt.IsServerMode;
        string identityId = IndexerMode.CreateGuid().ToString("N");

        _socket = _isServerMode ? new RouterSocket() : new DealerSocket();
        _socket.Options.Linger = TimeSpan.Zero;
        _socket.Options.SendHighWatermark = DefaultHighWatermark;
        _socket.Options.ReceiveHighWatermark = DefaultHighWatermark;

        if (!_isServerMode)
        {
            _socket.Options.Identity = Encoding.UTF8.GetBytes(identityId);
        }

        _sendQueue = new NetMQQueue<NetMQMessage>();
        _poller = new NetMQPoller { _socket, _sendQueue };

        _socket.ReceiveReady += OnReceiveReady;
        _sendQueue.ReceiveReady += OnSendReady;

        const int retryCount = 3;
        Exception? lastException = null;

        for (int i = 0; i < retryCount; i++)
        {
            try
            {
                if (Option.ConnectionString != null)
                {
                    if (_isServerMode)
                        _socket.Bind(Option.ConnectionString);
                    else
                        _socket.Connect(Option.ConnectionString);
                }

                lastException = null;
                break;
            }
            catch (Exception ex)
            {
                lastException = ex;
                if (i < retryCount - 1)
                {
                    var delay = TimeSpan.FromSeconds(Math.Pow(2, i + 1));
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        if (lastException != null)
        {
            await DisconnectAsync().ConfigureAwait(false);
            throw lastException;
        }

        Version = "4.0.4.2";
        Name = $"NpOn-V2.ZeroMqDriver.{(_isServerMode ? "Router" : "Dealer")}.{identityId[..8]}";

        _isConnected = true;
        _poller.RunAsync();
    }

    /// <summary>
    /// Native multi-frame binary layout (zero double-JSON envelope):
    /// Dealer (client): [MsgId, Channel, PayloadBytes, Flags]
    /// Router (server): [ClientIdentity, MsgId, Channel, PayloadBytes, Flags]
    /// </summary>
    private static NetMQMessage BuildWireMessage(
        byte[]? clientIdentity,
        string msgId,
        string channel,
        string? payload,
        byte flags)
    {
        var netMsg = new NetMQMessage(clientIdentity != null ? 5 : 4);
        if (clientIdentity != null)
        {
            netMsg.Append(clientIdentity);
        }

        netMsg.Append(Encoding.UTF8.GetBytes(msgId));
        netMsg.Append(Encoding.UTF8.GetBytes(channel));
        netMsg.Append(string.IsNullOrEmpty(payload) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(payload));
        netMsg.Append(new[] { flags });
        return netMsg;
    }

    private void OnReceiveReady(object? sender, NetMQSocketEventArgs e)
    {
        try
        {
            var msg = e.Socket.ReceiveMultipartMessage();
            int offset = _isServerMode ? 1 : 0;
            int minFrames = offset + 3; // [Identity?], MsgId, Channel, PayloadBytes, [Flags?]
            if (msg.FrameCount < minFrames)
                return;

            byte[]? clientIdentity = _isServerMode ? msg[0].ToByteArray(copy: true) : null;
            string msgId = msg[offset].ConvertToString(Encoding.UTF8);
            string channel = msg[offset + 1].ConvertToString(Encoding.UTF8);
            string payload = msg[offset + 2].ConvertToString(Encoding.UTF8);
            byte flags = msg.FrameCount > offset + 3 && msg[offset + 3].BufferSize > 0
                ? msg[offset + 3].Buffer[0]
                : FrameFlagRequest;

            bool isReply = flags == FrameFlagReply || flags == FrameFlagReplyError;
            bool isError = flags == FrameFlagReplyError;

            if (isReply)
            {
                if (_pendingRequests.TryRemove(msgId, out var tcs) && tcs != null)
                {
                    if (isError)
                    {
                        tcs.TrySetResult(CreateFailResult(new Exception(payload)));
                    }
                    else
                    {
                        var wrapper = ResultSetPool?.Get() ?? new ZeroMqResultSetWrapper();
                        if (ResultSetPool != null) wrapper.Reset();
                        wrapper.Init(payload);
                        if (ResultSetPool != null) wrapper.ReturnToPool = w => ResultSetPool.Return(w);
                        tcs.TrySetResult(wrapper);
                    }
                }
            }
            else
            {
                if (_callbacks.TryGetValue(channel, out var handler) && handler != null)
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            var responsePayload = await handler(payload).ConfigureAwait(false);
                            var replyNetMsg = BuildWireMessage(
                                clientIdentity, msgId, channel, responsePayload, FrameFlagReply);
                            TryEnqueueSend(replyNetMsg);
                        }
                        catch (Exception ex)
                        {
                            var errorNetMsg = BuildWireMessage(
                                clientIdentity, msgId, channel, ex.Message, FrameFlagReplyError);
                            TryEnqueueSend(errorNetMsg);
                        }
                    });
                }
                else
                {
                    var notFoundNetMsg = BuildWireMessage(
                        clientIdentity, msgId, channel,
                        $"No ZeroMQ handler registered for channel '{channel}'.",
                        FrameFlagReplyError);
                    TryEnqueueSend(notFoundNetMsg);
                }
            }
        }
        catch
        {
            // Keep poller thread alive on malformed frame or transient socket error.
        }
    }

    private void TryEnqueueSend(NetMQMessage netMsg)
    {
        if (!_isConnected)
            return;

        try
        {
            _sendQueue?.Enqueue(netMsg);
        }
        catch (ObjectDisposedException)
        {
            // Driver is shutting down.
        }
    }

    private void OnSendReady(object? sender, NetMQQueueEventArgs<NetMQMessage> e)
    {
        try
        {
            while (e.Queue.TryDequeue(out var msg, TimeSpan.Zero))
            {
                _socket?.SendMultipartMessage(msg);
            }
        }
        catch
        {
            // Keep poller thread alive on transient send error.
        }
    }

    public override Task DisconnectAsync()
    {
        _isConnected = false;

        if (_poller != null)
        {
            try
            {
                if (_poller.IsRunning)
                {
                    // Blocking Stop() guarantees the poller thread has completely exited
                    // before disposing _poller, _sendQueue, and _socket.
                    _poller.Stop();
                }
            }
            catch
            {
                // Ignore if already stopped.
            }

            try { _poller.Dispose(); } catch { }
            _poller = null;
        }

        if (_sendQueue != null)
        {
            _sendQueue.ReceiveReady -= OnSendReady;
            try { _sendQueue.Dispose(); } catch { }
            _sendQueue = null;
        }

        if (_socket != null)
        {
            _socket.ReceiveReady -= OnReceiveReady;
            try { _socket.Close(); } catch { }
            try { _socket.Dispose(); } catch { }
            _socket = null;
        }

        foreach (var tcs in _pendingRequests.Values)
        {
            tcs.TrySetCanceled();
        }

        _pendingRequests.Clear();

        return Task.CompletedTask;
    }

    protected override Task<INpOnDbTransaction> CreateTransaction(CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException("ZeroMQ does not support transactions.");
    }

    public override async Task<INpOnWrapperResult> Execute(IBaseNpOnDbCommand? command)
    {
        if (!_isConnected || _sendQueue == null)
            return CreateFailResult(EDbError.Connection);

        if (command is ZeroMqCommand zmqCmd && zmqCmd.Callback != null)
        {
            _callbacks[zmqCmd.CommandText] = zmqCmd.Callback;
            return CreateSuccessResult();
        }

        const int retryCount = 1;
        Exception? lastException = null;

        for (int i = 0; i < retryCount; i++)
        {
            try
            {
                return await ExecuteInternal(command).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is NetMQException or TaskCanceledException or TimeoutException)
            {
                lastException = ex;
                if (i < retryCount - 1)
                {
                    var delay = TimeSpan.FromSeconds(Math.Pow(2, i + 1));
                    await Task.Delay(delay).ConfigureAwait(false);
                }
            }
        }

        return CreateFailResult(lastException ?? new Exception("Unknown error during ZeroMQ execution"));
    }

    private async Task<INpOnWrapperResult> ExecuteInternal(IBaseNpOnDbCommand? command)
    {
        if (command is ZeroMqCommand zcmd)
        {
            var msgId = zcmd.MessageId ?? IndexerMode.CreateGuid().ToString("N");
            byte flags = zcmd.IsReply ? FrameFlagReply : FrameFlagRequest;
            var netMsg = BuildWireMessage(null, msgId, zcmd.CommandText, zcmd.Payload, flags);

            if (zcmd.IsReply)
            {
                TryEnqueueSend(netMsg);
                return CreateSuccessResult();
            }

            var tcs = new TaskCompletionSource<INpOnWrapperResult>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingRequests[msgId] = tcs;

            TryEnqueueSend(netMsg);

            using var timeoutCts = new CancellationTokenSource(DefaultRequestTimeout);
            var timeoutTask = Task.Delay(DefaultRequestTimeout, timeoutCts.Token);
            var completedTask = await Task.WhenAny(tcs.Task, timeoutTask).ConfigureAwait(false);

            if (completedTask == timeoutTask)
            {
                _pendingRequests.TryRemove(msgId, out _);
                throw new TimeoutException("ZeroMQ request timed out");
            }

            await timeoutCts.CancelAsync().ConfigureAwait(false);
            return await tcs.Task.ConfigureAwait(false);
        }

        var rawMsg = new NetMQMessage();
        rawMsg.Append(command?.ToString() ?? string.Empty);
        TryEnqueueSend(rawMsg);
        return CreateSuccessResult();
    }

    public override Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>> ExecuteWithTransaction(
        IEnumerable<IBaseNpOnDbCommand> commands,
        CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException("ZeroMQ does not support transactions.");
    }

    #region private

    protected INpOnWrapperResult CreateFailResult(EDbError error)
    {
        var wrapper = ResultSetPool?.Get() ?? new ZeroMqResultSetWrapper();
        if (ResultSetPool != null) wrapper.Reset();
        wrapper.SetFail(error);
        if (ResultSetPool != null) wrapper.ReturnToPool = w => ResultSetPool.Return(w);
        return wrapper;
    }

    protected INpOnWrapperResult CreateFailResult(Exception ex)
    {
        var wrapper = ResultSetPool?.Get() ?? new ZeroMqResultSetWrapper();
        if (ResultSetPool != null) wrapper.Reset();
        wrapper.SetFail(ex);
        if (ResultSetPool != null) wrapper.ReturnToPool = w => ResultSetPool.Return(w);
        return wrapper;
    }

    protected INpOnWrapperResult CreateSuccessResult()
    {
        var wrapper = ResultSetPool?.Get() ?? new ZeroMqResultSetWrapper();
        if (ResultSetPool != null)
            wrapper.Reset();
        wrapper.Init("OK");
        wrapper.SetSuccess();
        if (ResultSetPool != null)
            wrapper.ReturnToPool = w => ResultSetPool.Return(w);
        return wrapper;
    }

    #endregion private
}
