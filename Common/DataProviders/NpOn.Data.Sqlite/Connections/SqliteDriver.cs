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
using Common.Infrastructures.NpOn.SqliteExtCm.Results;
using Microsoft.Data.Sqlite;

namespace Common.Infrastructures.NpOn.SqliteExtCm.Connections;

public class SqliteDriver : NpOnDbDriver
{
    protected SqliteConnection? Connection;
    protected readonly IObjectPool<SqliteResultSetWrapper>? ResultSetPool;

    public sealed override string Name { get; set; } = "NpOn-V2.SqliteDriver";
    public sealed override string Version { get; set; } = "1.0";
    public override bool IsValidSession => Connection is { State: ConnectionState.Open };
    public override EDbPoolStrategy? PreferredPoolStrategy => EDbPoolStrategy.BoundedFactoryPool;

    public SqliteConnectOptions? SqliteOption => Option as SqliteConnectOptions;

    public SqliteDriver(INpOnConnectOption option, IObjectPoolStore? objectPoolStore = null) : base(option)
    {
        if (objectPoolStore != null)
            ResultSetPool = objectPoolStore.GetPool(() => new SqliteResultSetWrapper());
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

        Connection = new SqliteConnection(Option.ConnectionString);
        await Connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        if (SqliteOption != null)
        {
            foreach (var pragma in SqliteOption.BuildPragmaStatements())
            {
                await using var cmd = Connection.CreateCommand();
                cmd.CommandText = pragma;
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        Version = Connection.ServerVersion.AsEmptyString();
        Name = $"SQLite ({Connection.DataSource})";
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
        return new SqliteResultSetWrapper().SetFail(error);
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
        return new SqliteResultSetWrapper().SetFail(ex);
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
            await using var sqliteCmd = Connection.CreateCommand();
            sqliteCmd.CommandText = commandText;
            if (transaction != null)
                sqliteCmd.Transaction = transaction.DbTransaction as SqliteTransaction;

            if (parameters != null)
            {
                foreach (var param in parameters)
                {
                    var name = param.ParamName.StartsWith('@') || param.ParamName.StartsWith('$') || param.ParamName.StartsWith(':')
                        ? param.ParamName
                        : $"@{param.ParamName}";
                    var rawVal = param.ParamValue;
                    DbType? targetDbType = param.ParamType switch
                    {
                        DbType dt => dt,
                        int rawInt when Enum.IsDefined(typeof(DbType), rawInt) => (DbType)rawInt,
                        _ => null
                    };
                    if (targetDbType.HasValue && rawVal is string strVal)
                    {
                        rawVal = targetDbType.Value switch
                        {
                            DbType.Int32 or DbType.Int16 or DbType.Int64 or DbType.Byte or DbType.SByte
                                when long.TryParse(strVal, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long l) => l,
                            DbType.Boolean when bool.TryParse(strVal, out bool b) => b,
                            DbType.Double or DbType.Single when double.TryParse(strVal, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) => d,
                            _ => rawVal
                        };
                    }
                    var converted = SqliteUtils.ConvertToSqliteParameterValue(rawVal);
                    sqliteCmd.Parameters.AddWithValue(name, converted);
                }
            }

            await using var reader = await sqliteCmd.ExecuteReaderAsync();

            SqliteResultSetWrapper resultSet;
            if (ResultSetPool != null)
            {
                resultSet = ResultSetPool.Get();
                resultSet.Reset();
                resultSet.ReturnToPool = w => ResultSetPool.Return(w);
            }
            else
            {
                resultSet = new SqliteResultSetWrapper();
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
                $"SELECT {execFuncCommand.FuncName.Trim()}({string.Join(",", execFuncCommand.Parameters?.Select(p => $"@{p.ParamName}") ?? [])})",
                execFuncCommand.Parameters),
            _ => (string.Empty, null)
        };
    }
}
