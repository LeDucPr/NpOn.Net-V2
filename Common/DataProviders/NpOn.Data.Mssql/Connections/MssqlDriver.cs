using System.Data;
using System.Data.Common;
using Common.Extensions.NpOn.CommonDb.Bulk;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonDb.DbTransactions;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.Transactions;
using Common.Infrastructures.NpOn.MssqlExtCm.Results;
using Microsoft.Data.SqlClient;

namespace Common.Infrastructures.NpOn.MssqlExtCm.Connections;

public class MssqlDriver : NpOnDbDriver
{
    private const int DefaultConnectTimeoutSeconds = 5;
    private const int DefaultConnectRetryCount = 2;
    private const int DefaultConnectRetryIntervalSeconds = 1;

    protected SqlConnection? Connection;
    protected readonly IObjectPool<MssqlResultSetWrapper>? ResultSetPool;

    public sealed override string Name { get; set; } = "NpOn-V2.MssqlDriver";
    public sealed override string Version { get; set; } = "1.0";

    public override bool IsValidSession => Connection is { State: ConnectionState.Open };
    public override EDbPoolStrategy? PreferredPoolStrategy => EDbPoolStrategy.NativeDriverPool;

    public MssqlDriver(INpOnConnectOption option, IObjectPoolStore? objectPoolStore = null) : base(option)
    {
        if (objectPoolStore != null)
        {
            ResultSetPool = objectPoolStore.GetPool(() => new MssqlResultSetWrapper());
        }
    }

    public static string HardenConnectionString(string rawConnectionString)
    {
        if (string.IsNullOrWhiteSpace(rawConnectionString))
            return rawConnectionString;

        var explicitKeys = ExtractNormalizedKeys(rawConnectionString);
        var builder = new SqlConnectionStringBuilder(rawConnectionString);

        if (!explicitKeys.Contains("Pooling"))
            builder.Pooling = true;

        if (!explicitKeys.Contains("ConnectTimeout")
            && !explicitKeys.Contains("ConnectionTimeout")
            && !explicitKeys.Contains("Timeout"))
        {
            builder.ConnectTimeout = DefaultConnectTimeoutSeconds;
        }

        if (!explicitKeys.Contains("ConnectRetryCount"))
            builder.ConnectRetryCount = DefaultConnectRetryCount;

        if (!explicitKeys.Contains("ConnectRetryInterval"))
            builder.ConnectRetryInterval = DefaultConnectRetryIntervalSeconds;

        return builder.ConnectionString;
    }

    private static HashSet<string> ExtractNormalizedKeys(string rawConnectionString)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rawBuilder = new DbConnectionStringBuilder { ConnectionString = rawConnectionString };
        foreach (string key in rawBuilder.Keys)
        {
            keys.Add(key.Replace(" ", string.Empty, StringComparison.Ordinal));
        }

        return keys;
    }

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

        var hardenedConnStr = HardenConnectionString(Option.ConnectionString ?? string.Empty);
        Connection = new SqlConnection(hardenedConnStr);
        await Connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        Version = Connection.ServerVersion.AsEmptyString();
        Name = $"MSSQL Server {Connection.DataSource}";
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
                // Ignore close errors on dropped sockets.
            }
            finally
            {
                try
                {
                    await conn.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Ignore dispose errors on dropped sockets.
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

        return await ExecuteReaderInternalAsync(commandText, parameters, null, command.IsFetchKeyInfo);
    }

    public override async Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>> ExecuteWithTransaction(
        IEnumerable<IBaseNpOnDbCommand> commands,
        CancellationToken cancellationToken = default)
    {
        return await TransactionWrapper(async (transaction) =>
        {
            var results = new Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>();
            foreach (var command in commands)
            {
                var (commandText, parameters) = CommandCustomBuilder(command);
                if (string.IsNullOrWhiteSpace(commandText))
                {
                    results.Add(command, CreateFailResult(EDbError.Command));
                    break;
                }

                var res = await ExecuteReaderInternalAsync(commandText, parameters, transaction,
                    command.IsFetchKeyInfo);
                results.Add(command, res);
                if (!res.Status)
                {
                    break;
                }
            }

            return results;
        }, cancellationToken);
    }

    protected override async Task<INpOnDbTransaction> CreateTransaction(CancellationToken cancellationToken = default)
    {
        if (!IsValidSession) await ConnectAsync(cancellationToken);
        if (Connection == null) throw new InvalidOperationException("Could not open connection for transaction");

        var sqlTransaction = (SqlTransaction)await Connection.BeginTransactionAsync(cancellationToken);
        return new NpOnDbTransaction(sqlTransaction);
    }

    #region protected helpers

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

        return new MssqlResultSetWrapper().SetFail(error);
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

        return new MssqlResultSetWrapper().SetFail(ex);
    }

    protected async Task<INpOnWrapperResult> ExecuteReaderInternalAsync(
        string commandText,
        IEnumerable<INpOnDbCommandParam>? parameters,
        INpOnDbTransaction? transaction = null,
        bool fetchKeyInfo = false)
    {
        if (!IsValidSession && transaction == null) await ConnectAsync(CancellationToken.None);
        if (!IsValidSession && transaction == null) return CreateFailResult(EDbError.Connection);
        if (string.IsNullOrWhiteSpace(commandText)) return CreateFailResult(EDbError.Command);

        try
        {
            await using var sqlCommand = Connection!.CreateCommand();
            sqlCommand.CommandText = commandText;

            if (transaction != null)
                sqlCommand.Transaction = (SqlTransaction)transaction.DbTransaction;

            if (parameters != null)
            {
                foreach (var param in parameters)
                {
                    var sqlParam = new SqlParameter { ParameterName = param.ParamName };

                    var targetSqlDbType = SqlDbType.Variant;
                    if (param is INpOnDbCommandParam<SqlDbType> typedParam)
                        targetSqlDbType = typedParam.ParamType;
                    else if (param.ParamType is SqlDbType directEnum)
                        targetSqlDbType = directEnum;
                    else if (param.ParamType is int rawInt && Enum.IsDefined(typeof(SqlDbType), rawInt))
                        targetSqlDbType = (SqlDbType)rawInt;

                    var adoNetValue = MssqlUtils.ConvertStringToMssqlType(param.ParamValue, targetSqlDbType);

                    if (targetSqlDbType != SqlDbType.Variant)
                        sqlParam.SqlDbType = targetSqlDbType;

                    sqlParam.Value = adoNetValue ?? DBNull.Value;
                    sqlCommand.Parameters.Add(sqlParam);
                }
            }

            CommandBehavior behavior = fetchKeyInfo ? CommandBehavior.KeyInfo : CommandBehavior.Default;
            await using var reader = await sqlCommand.ExecuteReaderAsync(behavior);

            MssqlResultSetWrapper resultSet;
            if (ResultSetPool != null)
            {
                resultSet = ResultSetPool.Get();
                resultSet.Reset();
                resultSet.ReturnToPool = w => ResultSetPool.Return(w);
            }
            else
            {
                resultSet = new MssqlResultSetWrapper();
            }

            resultSet.Init(reader);
            return resultSet;
        }
        catch (SqlException ex) when (IsMssqlConnectionDead(ex))
        {
            throw; // System.Data.Common.DbException
        }
        catch (ObjectDisposedException)
        {
            throw;
        }
        catch (InvalidOperationException) when (!IsValidSession)
        {
            throw;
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
        switch (command)
        {
            case INpOnDbCommand execCommand:
                return (execCommand.CommandText, execCommand.Parameters);

            case INpOnDbExecFuncCommand execFuncCommand:
            {
                List<string>? paramNames = execFuncCommand.Parameters?.Select(p => $"@{p.ParamName}").ToList();
                string paramNamesJoin = (paramNames != null && paramNames.Any())
                    ? string.Join(",", paramNames)
                    : string.Empty;
                string funcName = execFuncCommand.FuncName.Trim();
                // MSSQL stored procedure call syntax or EXEC function
                string commandText = $"EXEC {funcName} {paramNamesJoin}";
                return (commandText, execFuncCommand.Parameters);
            }
            default:
                return (string.Empty, null);
        }
    }

    /// <summary>
    /// High-throughput MSSQL native TDS Bulk Load via <see cref="SqlBulkCopy"/> streaming from <see cref="ObjectArrayDataReader"/>.
    /// Eliminates the 2,100-parameter SQL Server cap and achieves 100,000+ rows/sec.
    /// </summary>
    public async Task<INpOnWrapperResult> BulkCopyAsync(
        string tableName,
        IReadOnlyList<string> columns,
        IReadOnlyList<object?[]> rows,
        int batchSize = 5_000,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tableName) || columns.Count == 0 || rows.Count == 0)
            return CreateFailResult(EDbError.Command);

        if (!IsValidSession || Connection == null)
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            if (!IsValidSession || Connection == null)
                return CreateFailResult(EDbError.Connection);
        }

        try
        {
            using var bulkCopy = new SqlBulkCopy(Connection)
            {
                DestinationTableName = tableName,
                BatchSize = Math.Max(1, Math.Min(batchSize, rows.Count)),
                EnableStreaming = true,
                BulkCopyTimeout = 120
            };

            for (int i = 0; i < columns.Count; i++)
            {
                bulkCopy.ColumnMappings.Add(columns[i], columns[i]);
            }

            using var reader = new ObjectArrayDataReader(columns, rows);
            await bulkCopy.WriteToServerAsync(reader, cancellationToken).ConfigureAwait(false);

            if (ResultSetPool != null)
            {
                var wrapper = ResultSetPool.Get();
                wrapper.Reset();
                wrapper.SetSuccess();
                wrapper.ReturnToPool = w => ResultSetPool.Return(w);
                return wrapper;
            }

            var result = new MssqlResultSetWrapper();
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
    /// High-throughput atomic MSSQL Native Bulk MERGE (UPSERT):
    /// Creates a local #temp staging table, streams rows via SqlBulkCopy, and executes a single atomic T-SQL MERGE.
    /// Automatically deduplicates duplicate PKs within the same batch (last-write-wins).
    /// </summary>
    public async Task<INpOnWrapperResult> BulkMergeAsync(
        string tableName,
        IReadOnlyList<string> columns,
        IReadOnlyList<string> primaryKeyColumns,
        IReadOnlyList<object?[]> rows,
        int batchSize = 5_000,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tableName) || columns.Count == 0 || primaryKeyColumns.Count == 0 || rows.Count == 0)
            return CreateFailResult(EDbError.Command);

        if (!IsValidSession || Connection == null)
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            if (!IsValidSession || Connection == null)
                return CreateFailResult(EDbError.Connection);
        }

        try
        {
            IReadOnlyList<object?[]> dedupedRows = DeduplicateRowsByPk(columns, primaryKeyColumns, rows);
            string stagingTable = $"[#npon_stg_{Guid.NewGuid():N}]";
            string bracketCols = string.Join(", ", columns.Select(c => $"[{c}]"));
            string sourceCols = string.Join(", ", columns.Select(c => $"S.[{c}]"));

            var pkSet = new HashSet<string>(primaryKeyColumns, StringComparer.OrdinalIgnoreCase);
            var updateCols = columns.Where(c => !pkSet.Contains(c)).ToList();
            string joinCond = string.Join(" AND ", primaryKeyColumns.Select(pk => $"T.[{pk}] = S.[{pk}]"));

            await using var tx = (SqlTransaction)await Connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            await using (var createCmd = Connection.CreateCommand())
            {
                createCmd.Transaction = tx;
                createCmd.CommandText = $"SELECT TOP 0 {bracketCols} INTO {stagingTable} FROM {tableName};";
                await createCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            using (var bulkCopy = new SqlBulkCopy(Connection, SqlBulkCopyOptions.Default, tx)
            {
                DestinationTableName = stagingTable,
                BatchSize = Math.Max(1, Math.Min(batchSize, dedupedRows.Count)),
                EnableStreaming = true,
                BulkCopyTimeout = 120
            })
            {
                for (int i = 0; i < columns.Count; i++)
                {
                    bulkCopy.ColumnMappings.Add(columns[i], columns[i]);
                }

                using var reader = new ObjectArrayDataReader(columns, dedupedRows);
                await bulkCopy.WriteToServerAsync(reader, cancellationToken).ConfigureAwait(false);
            }

            string matchedClause = updateCols.Count > 0
                ? $"WHEN MATCHED THEN UPDATE SET {string.Join(", ", updateCols.Select(c => $"T.[{c}] = S.[{c}]"))} "
                : string.Empty;

            await using (var mergeCmd = Connection.CreateCommand())
            {
                mergeCmd.Transaction = tx;
                mergeCmd.CommandTimeout = 120;
                mergeCmd.CommandText =
                    $"MERGE INTO {tableName} AS T USING {stagingTable} AS S ON ({joinCond}) " +
                    $"{matchedClause}" +
                    $"WHEN NOT MATCHED THEN INSERT ({bracketCols}) VALUES ({sourceCols}); " +
                    $"DROP TABLE {stagingTable};";
                await mergeCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

            if (ResultSetPool != null)
            {
                var wrapper = ResultSetPool.Get();
                wrapper.Reset();
                wrapper.SetSuccess();
                wrapper.ReturnToPool = w => ResultSetPool.Return(w);
                return wrapper;
            }

            var result = new MssqlResultSetWrapper();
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

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<SqlConnection, SqlTransaction, CancellationToken, Task<TResult>> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (!IsValidSession || Connection == null)
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            if (!IsValidSession || Connection == null)
                throw new InvalidOperationException("MSSQL connection is not valid or closed.");
        }

        await using var tx = (SqlTransaction)await Connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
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

    private static IReadOnlyList<object?[]> DeduplicateRowsByPk(
        IReadOnlyList<string> columns,
        IReadOnlyList<string> primaryKeyColumns,
        IReadOnlyList<object?[]> rows)
    {
        if (rows.Count <= 1) return rows;

        int[] pkIndices = new int[primaryKeyColumns.Count];
        for (int p = 0; p < primaryKeyColumns.Count; p++)
        {
            int idx = -1;
            for (int c = 0; c < columns.Count; c++)
            {
                if (string.Equals(columns[c], primaryKeyColumns[p], StringComparison.OrdinalIgnoreCase))
                {
                    idx = c;
                    break;
                }
            }
            if (idx < 0) return rows;
            pkIndices[p] = idx;
        }

        var lastIndexByKey = new Dictionary<string, int>(rows.Count, StringComparer.Ordinal);
        bool hasDuplicate = false;
        for (int r = 0; r < rows.Count; r++)
        {
            string key = pkIndices.Length == 1
                ? rows[r][pkIndices[0]]?.ToString() ?? "<NULL>"
                : string.Join("\u001F", pkIndices.Select(i => rows[r][i]?.ToString() ?? "<NULL>"));
            if (lastIndexByKey.ContainsKey(key))
                hasDuplicate = true;
            lastIndexByKey[key] = r;
        }

        if (!hasDuplicate) return rows;

        var result = new List<object?[]>(lastIndexByKey.Count);
        foreach (int idx in lastIndexByKey.Values.OrderBy(i => i))
        {
            result.Add(rows[idx]);
        }
        return result;
    }

    private static bool IsMssqlConnectionDead(SqlException ex)
    {
        // Characteristic Error Numbers for connection loss / timeout
        // -2: Timeout expired (Execute timeout)
        // 2, 53: Network-related or instance-specific error (Server not found)
        // 10053, 10054: Connection forcibly closed / Software caused connection abort
        // 10060: Connection timed out (Network timeout)
        // 10061: Connection refused (Server down or not listening on port)
        // 40xxx: Transient / connection drop errors commonly encountered on Azure SQL
        int[] deadConnectionErrors = { -2, 2, 53, 10053, 10054, 10060, 10061, 40143, 40197, 40501, 40613 };

        // Class >= 20 indicates severe errors that cause SQL Server to automatically close the current connection
        return deadConnectionErrors.Contains(ex.Number) || ex.Class >= 20;
    }

    #endregion
}