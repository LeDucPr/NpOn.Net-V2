using System.Data;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonDb.DbTransactions;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.Transactions;
using Common.Infrastructures.NpOn.DuckDbExtCm.Results;
using DuckDB.NET.Data;

namespace Common.Infrastructures.NpOn.DuckDbExtCm.Connections;

public class DuckDbDriver : NpOnDbDriver
{
    protected DuckDBConnection? Connection;
    protected readonly IObjectPool<DuckDbResultSetWrapper>? ResultSetPool;

    public sealed override string Name { get; set; } = "NpOn-V2.DuckDbDriver";
    public sealed override string Version { get; set; } = "1.0";
    public override bool IsValidSession => Connection is { State: ConnectionState.Open };
    public override EDbPoolStrategy? PreferredPoolStrategy => EDbPoolStrategy.BoundedFactoryPool;

    public DuckDbConnectOptions? DuckDbOption => Option as DuckDbConnectOptions;

    public DuckDbDriver(INpOnConnectOption option, IObjectPoolStore? objectPoolStore = null) : base(option)
    {
        if (objectPoolStore != null)
            ResultSetPool = objectPoolStore.GetPool(() => new DuckDbResultSetWrapper());
    }

    public override object? GetConnection() => Connection;

    public override async Task ConnectAsync(CancellationToken cancellationToken)
    {
        if (IsValidSession) return;

        var stale = Interlocked.Exchange(ref Connection, null);
        if (stale != null)
        {
            try
            {
                await stale.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore errors disposing stale connection.
            }
        }

        Connection = new DuckDBConnection(Option.ConnectionString ?? "DataSource=:memory:");
        await Connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        if (DuckDbOption is { AutoConfigureExtensions: true })
        {
            foreach (var stmt in DuckDbOption.BuildExtensionSetupStatements())
            {
                await using var cmd = Connection.CreateCommand();
                cmd.CommandText = stmt;
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        Version = Connection.ServerVersion.AsEmptyString();
        Name = $"DuckDB ({Connection.DataSource})";
    }

    public override async Task DisconnectAsync()
    {
        var conn = Interlocked.Exchange(ref Connection, null);
        if (conn != null)
        {
            try
            {
                await conn.CloseAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore close errors.
            }
            finally
            {
                try
                {
                    await conn.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Ignore dispose errors.
                }
            }
        }
    }

    public override async Task<INpOnWrapperResult> Execute(IBaseNpOnDbCommand? command)
    {
        if (!IsValidSession || Connection == null)
            return CreateFailResult(EDbError.Connection);

        var (commandText, parameters) = CommandCustomBuilder(command);
        if (command == null || string.IsNullOrWhiteSpace(commandText))
            return CreateFailResult(EDbError.Command);

        return await ExecuteReaderInternalAsync(commandText, parameters, null);
    }

    public override async Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>> ExecuteWithTransaction(
        IEnumerable<IBaseNpOnDbCommand> commands,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidSession || Connection == null)
            await ConnectAsync(cancellationToken);

        return await TransactionWrapper(async transaction =>
        {
            var results = new Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>();
            foreach (var command in commands)
            {
                var (commandText, parameters) = CommandCustomBuilder(command);
                if (string.IsNullOrWhiteSpace(commandText))
                {
                    results[command] = CreateFailResult(EDbError.Command);
                    break;
                }

                var result = await ExecuteReaderInternalAsync(commandText, parameters, transaction);
                results[command] = result;
                if (!result.Status)
                    break;
            }
            return results;
        }, cancellationToken);
    }

    protected override async Task<INpOnDbTransaction> CreateTransaction(CancellationToken cancellationToken = default)
    {
        if (!IsValidSession || Connection == null)
            await ConnectAsync(cancellationToken);

        var dbTx = await Connection!.BeginTransactionAsync(cancellationToken);
        return new NpOnDbTransaction(dbTx);
    }

    protected INpOnWrapperResult CreateFailResult(EDbError error)
    {
        if (ResultSetPool != null)
        {
            var wrapper = ResultSetPool.Get();
            wrapper.Reset();
            wrapper.SetFail(error);
            wrapper.ReturnToPool = w => ResultSetPool.Return(w);
            return wrapper;
        }
        return new DuckDbResultSetWrapper().SetFail(error);
    }

    protected INpOnWrapperResult CreateFailResult(Exception ex)
    {
        if (ResultSetPool != null)
        {
            var wrapper = ResultSetPool.Get();
            wrapper.Reset();
            wrapper.SetFail(ex);
            wrapper.ReturnToPool = w => ResultSetPool.Return(w);
            return wrapper;
        }
        return new DuckDbResultSetWrapper().SetFail(ex);
    }

    protected async Task<INpOnWrapperResult> ExecuteReaderInternalAsync(
        string commandText,
        IEnumerable<INpOnDbCommandParam>? parameters,
        INpOnDbTransaction? transaction)
    {
        if (!IsValidSession) await ConnectAsync(default);
        if (!IsValidSession || Connection == null) return CreateFailResult(EDbError.Connection);

        try
        {
            await using var duckCmd = Connection.CreateCommand();
            duckCmd.CommandText = commandText;
            if (transaction != null)
                duckCmd.Transaction = transaction.DbTransaction as DuckDBTransaction;

            if (parameters != null)
            {
                foreach (var param in parameters)
                {
                    var cleanName = param.ParamName.TrimStart('@', '$', ':');
                    var converted = DuckDbUtils.ConvertToDuckDbParameterValue(param.ParamValue);
                    duckCmd.Parameters.Add(new DuckDBParameter(cleanName, converted));
                }
            }

            await using var reader = await duckCmd.ExecuteReaderAsync();

            DuckDbResultSetWrapper resultSet;
            if (ResultSetPool != null)
            {
                resultSet = ResultSetPool.Get();
                resultSet.Reset();
                resultSet.ReturnToPool = w => ResultSetPool.Return(w);
            }
            else
            {
                resultSet = new DuckDbResultSetWrapper();
            }

            resultSet.Init(reader);
            return resultSet;
        }
        catch (Exception ex)
        {
            return CreateFailResult(ex);
        }
        finally
        {
            ResetSessionTimeout();
        }
    }

    private static (string CommandText, List<INpOnDbCommandParam>? Parameters) CommandCustomBuilder(
        IBaseNpOnDbCommand? command)
    {
        return command switch
        {
            INpOnDbCommand execCommand => (execCommand.CommandText, execCommand.Parameters),
            INpOnDbExecFuncCommand execFuncCommand => (
                $"SELECT {execFuncCommand.FuncName.Trim()}({string.Join(",", execFuncCommand.Parameters?.Select(p => $"${p.ParamName.TrimStart('@', '$', ':')}") ?? [])})",
                execFuncCommand.Parameters),
            _ => (string.Empty, null)
        };
    }
}
