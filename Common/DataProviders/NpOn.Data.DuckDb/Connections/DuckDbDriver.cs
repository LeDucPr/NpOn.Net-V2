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
                            DbType.Guid when Guid.TryParse(strVal, out Guid g) => g,
                            DbType.Int32 when int.TryParse(strVal, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int i) => i,
                            DbType.Int64 when long.TryParse(strVal, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long l) => l,
                            DbType.Int16 when short.TryParse(strVal, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out short s) => s,
                            DbType.Boolean when bool.TryParse(strVal, out bool b) => b,
                            DbType.Decimal when decimal.TryParse(strVal, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal dec) => dec,
                            DbType.Double when double.TryParse(strVal, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) => d,
                            DbType.Single when float.TryParse(strVal, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) => f,
                            DbType.DateTime when DateTime.TryParse(strVal, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime dtVal) => dtVal,
                            DbType.DateTimeOffset when DateTimeOffset.TryParse(strVal, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out DateTimeOffset dtoVal) => dtoVal,
                            DbType.Date when DateOnly.TryParse(strVal, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateOnly dOnly) => dOnly,
                            DbType.Time when TimeOnly.TryParse(strVal, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out TimeOnly tOnly) => tOnly,
                            _ => rawVal
                        };
                    }
                    var converted = DuckDbUtils.ConvertToDuckDbParameterValue(rawVal);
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

    /// <summary>
    /// High-throughput DuckDB native C++ vectorized bulk ingestion via <see cref="DuckDBAppender"/>.
    /// Streams millions of rows/sec directly into DuckDB tables bypassing SQL parsing.
    /// Note: DuckDB Appender writes columns in table definition order.
    /// </summary>
    public Task<INpOnWrapperResult> BulkInsertAsync(
        string tableName,
        IReadOnlyList<object?[]> rows,
        CancellationToken cancellationToken = default) =>
        BulkInsertAsync(tableName, rows, columnCount: null, cancellationToken);

    public async Task<INpOnWrapperResult> BulkInsertAsync(
        string tableName,
        IReadOnlyList<object?[]> rows,
        int? columnCount,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tableName) || rows.Count == 0)
            return CreateFailResult(EDbError.Command);

        if (!IsValidSession || Connection == null)
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            if (!IsValidSession || Connection == null)
                return CreateFailResult(EDbError.Connection);
        }

        try
        {
            using var appender = Connection.CreateAppender(tableName);
            for (int r = 0; r < rows.Count; r++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var row = appender.CreateRow();
                var values = rows[r];
                int colCount = columnCount.HasValue ? Math.Min(columnCount.Value, values.Length) : values.Length;
                for (int c = 0; c < colCount; c++)
                {
                    AppendTypedValue(row, values[c]);
                }
                row.EndRow();
            }
            appender.Close();

            if (ResultSetPool != null)
            {
                var wrapper = ResultSetPool.Get();
                wrapper.Reset();
                wrapper.SetSuccess();
                wrapper.ReturnToPool = w => ResultSetPool.Return(w);
                return wrapper;
            }

            var result = new DuckDbResultSetWrapper();
            result.SetSuccess();
            return result;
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

    /// <summary>
    /// High-throughput atomic DuckDB Native Bulk MERGE (UPSERT):
    /// Creates a TEMP staging table, streams rows via DuckDBAppender, and executes INSERT OR REPLACE INTO target.
    /// </summary>
    public Task<INpOnWrapperResult> BulkMergeAsync(
        string tableName,
        IReadOnlyList<object?[]> rows,
        CancellationToken cancellationToken = default) =>
        BulkMergeAsync(tableName, rows, columnCount: null, cancellationToken);

    public async Task<INpOnWrapperResult> BulkMergeAsync(
        string tableName,
        IReadOnlyList<object?[]> rows,
        int? columnCount,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tableName) || rows.Count == 0)
            return CreateFailResult(EDbError.Command);

        if (!IsValidSession || Connection == null)
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            if (!IsValidSession || Connection == null)
                return CreateFailResult(EDbError.Connection);
        }

        string stagingTable = $"_npon_stg_{Guid.NewGuid():N}";
        try
        {
            await using (var createCmd = Connection.CreateCommand())
            {
                createCmd.CommandText = $"CREATE TEMP TABLE {stagingTable} AS SELECT * FROM {tableName} WHERE 1 = 0;";
                await createCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            using (var appender = Connection.CreateAppender(stagingTable))
            {
                for (int r = 0; r < rows.Count; r++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var row = appender.CreateRow();
                    var values = rows[r];
                    int colCount = columnCount.HasValue ? Math.Min(columnCount.Value, values.Length) : values.Length;
                    for (int c = 0; c < colCount; c++)
                    {
                        AppendTypedValue(row, values[c]);
                    }
                    row.EndRow();
                }
                appender.Close();
            }

            await using (var mergeCmd = Connection.CreateCommand())
            {
                mergeCmd.CommandText = $"INSERT OR REPLACE INTO {tableName} SELECT * FROM {stagingTable}; DROP TABLE {stagingTable};";
                await mergeCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (ResultSetPool != null)
            {
                var wrapper = ResultSetPool.Get();
                wrapper.Reset();
                wrapper.SetSuccess();
                wrapper.ReturnToPool = w => ResultSetPool.Return(w);
                return wrapper;
            }

            var result = new DuckDbResultSetWrapper();
            result.SetSuccess();
            return result;
        }
        catch (Exception ex)
        {
            try
            {
                if (IsValidSession && Connection != null)
                {
                    await using var cleanup = Connection.CreateCommand();
                    cleanup.CommandText = $"DROP TABLE IF EXISTS {stagingTable};";
                    await cleanup.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch
            {
                // Ignore temp cleanup errors
            }
            return CreateFailResult(ex);
        }
        finally
        {
            ResetSessionTimeout();
        }
    }

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<DuckDBConnection, DuckDBTransaction, CancellationToken, Task<TResult>> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (!IsValidSession || Connection == null)
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            if (!IsValidSession || Connection == null)
                throw new InvalidOperationException("DuckDB connection is not valid or closed.");
        }

        await using var tx = (DuckDBTransaction)await Connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await action(Connection, tx, cancellationToken).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        finally
        {
            ResetSessionTimeout();
        }
    }

    private static void AppendTypedValue(IDuckDBAppenderRow row, object? val)
    {
        switch (val)
        {
            case null or DBNull:
                row.AppendNullValue();
                break;
            case bool b:
                row.AppendValue(b);
                break;
            case sbyte sb:
                row.AppendValue(sb);
                break;
            case byte by:
                row.AppendValue(by);
                break;
            case short s:
                row.AppendValue(s);
                break;
            case ushort us:
                row.AppendValue(us);
                break;
            case int i:
                row.AppendValue(i);
                break;
            case uint ui:
                row.AppendValue(ui);
                break;
            case long l:
                row.AppendValue(l);
                break;
            case ulong ul:
                row.AppendValue(ul);
                break;
            case float f:
                row.AppendValue(f);
                break;
            case double d:
                row.AppendValue(d);
                break;
            case decimal dec:
                row.AppendValue(dec);
                break;
            case string str:
                row.AppendValue(str);
                break;
            case Guid g:
                row.AppendValue(g);
                break;
            case DateTime dt:
                row.AppendValue(dt);
                break;
            case DateOnly dOnly:
                row.AppendValue(dOnly);
                break;
            case TimeOnly tOnly:
                row.AppendValue(tOnly);
                break;
            case byte[] bytes:
                row.AppendValue(bytes);
                break;
            case Enum e:
                row.AppendValue(Convert.ToInt32(e));
                break;
            default:
                row.AppendValue(val.ToString());
                break;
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
