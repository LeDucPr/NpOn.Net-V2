using System.Data;
using System.Data.Common;
using System.Net.Sockets;
using Common.Extensions.NpOn.CommonDb.Bulk;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonDb.DbTransactions;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.Transactions;
using Common.Infrastructures.NpOn.MySqlExtCm.Results;
using MySqlConnector;

namespace Common.Infrastructures.NpOn.MySqlExtCm.Connections;

public class MySqlDriver : NpOnDbDriver
{
    private const uint DefaultConnectionIdleTimeoutSeconds = 45;
    private const uint DefaultConnectionLifeTimeSeconds = 300;
    private const uint DefaultKeepaliveSeconds = 15;
    private const uint DefaultConnectionTimeoutSeconds = 5;

    protected MySqlConnection? Connection;
    protected readonly IObjectPool<MySqlResultSetWrapper>? ResultSetPool;

    public override string Name { get; set; } = "NpOn-V2.MySqlDriver";
    public override string Version { get; set; } = "1.0";

    public override bool IsValidSession => Connection is { State: ConnectionState.Open };
    public override EDbPoolStrategy? PreferredPoolStrategy => EDbPoolStrategy.NativeDriverPool;

    public MySqlDriver(INpOnConnectOption option, IObjectPoolStore? objectPoolStore = null) : base(option)
    {
        // Get the pool for MySqlResultSetWrapper if store is provided.
        if (objectPoolStore != null)
        {
            ResultSetPool = objectPoolStore.GetPool(() => new MySqlResultSetWrapper());
        }
    }

    public static string HardenConnectionString(string rawConnectionString)
    {
        if (string.IsNullOrWhiteSpace(rawConnectionString))
            return rawConnectionString;

        var explicitKeys = ExtractNormalizedKeys(rawConnectionString);
        var builder = new MySqlConnectionStringBuilder(rawConnectionString);

        if (!explicitKeys.Contains("Pooling"))
            builder.Pooling = true;

        if (!explicitKeys.Contains("ConnectionIdleTimeout"))
            builder.ConnectionIdleTimeout = DefaultConnectionIdleTimeoutSeconds;

        if (!explicitKeys.Contains("ConnectionLifeTime"))
            builder.ConnectionLifeTime = DefaultConnectionLifeTimeSeconds;

        if (!explicitKeys.Contains("Keepalive"))
            builder.Keepalive = DefaultKeepaliveSeconds;

        if (!explicitKeys.Contains("ConnectionTimeout")
            && !explicitKeys.Contains("ConnectTimeout")
            && !explicitKeys.Contains("Timeout"))
        {
            builder.ConnectionTimeout = DefaultConnectionTimeoutSeconds;
        }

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
        if (IsValidSession)
        {
            return; // Already connected.
        }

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
        Connection = new MySqlConnection(hardenedConnStr);
        await Connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        Version = Connection.ServerVersion;
        Name = Connection.Database;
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

    protected override async Task<INpOnDbTransaction> CreateTransaction(CancellationToken cancellationToken = default)
    {
        if (!IsValidSession || Connection == null)
        {
            throw new InvalidOperationException("Connection is not open.");
        }

        var npgsqlTransaction = await Connection.BeginTransactionAsync(cancellationToken);
        return new NpOnDbTransaction(npgsqlTransaction);
    }

    public override async Task<INpOnWrapperResult> Execute(IBaseNpOnDbCommand? command)
    {
        if (!IsValidSession || Connection == null)
        {
            return CreateFailResult(EDbError.Connection);
        }

        var commandBuilder = CommandCustomBuilder(command);
        if (command == null || string.IsNullOrWhiteSpace(commandBuilder.CommandText))
        {
            return CreateFailResult(EDbError.Command);
        }

        return await ExecuteReaderInternalAsync(commandBuilder.CommandText, commandBuilder.Parameters, null,
            command.IsFetchKeyInfo);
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
                    var commandBuilder = CommandCustomBuilder(command);
                    var result = await ExecuteReaderInternalAsync
                        (commandBuilder.CommandText, commandBuilder.Parameters, transaction, command.IsFetchKeyInfo);
                    results.Add(command, result); // dict
                    // If a command fails, break the loop immediately so the Wrapper can handle Rollback
                    if (!result.Status)
                    {
                        break;
                    }
                }

                return results;
            },
            cancellationToken);
    }


    #region private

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

        return new MySqlResultSetWrapper().SetFail(error);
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

        return new MySqlResultSetWrapper().SetFail(ex);
    }

    protected async Task<INpOnWrapperResult> ExecuteReaderInternalAsync(
        string commandText,
        IEnumerable<INpOnDbCommandParam>? parameters,
        INpOnDbTransaction? transaction = null,
        bool fetchKeyInfo = false)
    {
        try
        {
            await using var pgCommand = new MySqlCommand(commandText, Connection);
            if (transaction?.DbTransaction is MySqlTransaction dbTransaction) // use transaction 
            {
                pgCommand.Transaction = dbTransaction;
            }

            if (parameters != null)
            {
                foreach (var prm in parameters)
                {
                    var pgParam = new MySqlParameter { ParameterName = prm.ParamName };

                    var targetDbType = MySqlDbType.VarChar;
                    if (prm is INpOnDbCommandParam<MySqlDbType> typedParam)
                        targetDbType = typedParam.ParamType;
                    else if (prm.ParamType is MySqlDbType directEnum)
                        targetDbType = directEnum;
                    else if (prm.ParamType is int rawInt && Enum.IsDefined(typeof(MySqlDbType), rawInt))
                        targetDbType = (MySqlDbType)rawInt;

                    var adoNetValue = MySqlUtils.ConvertStringToMySqlConnectorType(prm.ParamValue, targetDbType);

                    if (targetDbType != MySqlDbType.VarChar)
                        pgParam.MySqlDbType = targetDbType;

                    pgParam.Value = adoNetValue ?? DBNull.Value;
                    pgCommand.Parameters.Add(pgParam);
                }
            }

            // Transaction (using)
            CommandBehavior commandBehavior = fetchKeyInfo ? CommandBehavior.KeyInfo : CommandBehavior.Default;
            await using var reader = await pgCommand.ExecuteReaderAsync(commandBehavior);

            if (ResultSetPool != null)
            {
                var wrapper = ResultSetPool.Get();
                wrapper.Reset();
                wrapper.Init(reader);
                wrapper.ReturnToPool = w => ResultSetPool.Return(w); // Set return action
                return wrapper;
            }

            ResetSessionTimeout();
            return new MySqlResultSetWrapper(reader);
        }
        catch (MySqlException ex) when (IsMySqlConnectionError(ex))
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
                string commandText = $"SELECT * FROM {funcName}({paramNamesJoin})";
                return (commandText, execFuncCommand.Parameters);
            }
            default:
                return (string.Empty, null);
        }
    }
    
    private static bool IsMySqlConnectionError(MySqlException ex)
    {
        int code = ex.Number;
        return MySqlConnectionErrorCodes.Contains(code) 
               || MySqlClientErrorCodes.Contains(code)
               || ex.InnerException is SocketException
               || ex.InnerException is IOException;
    }

    /// <summary>
    /// High-throughput MySQL/MariaDB native bulk loader via <see cref="MySqlBulkCopy"/> streaming from <see cref="ObjectArrayDataReader"/>.
    /// Requires <c>AllowLoadLocalInfile=true</c> on the connection string and <c>local_infile=1</c> on the MySQL server.
    /// </summary>
    public async Task<INpOnWrapperResult> BulkCopyAsync(
        string tableName,
        IReadOnlyList<string> columns,
        IReadOnlyList<object?[]> rows,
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
            var bulkCopy = new MySqlBulkCopy(Connection)
            {
                DestinationTableName = tableName,
                BulkCopyTimeout = 120
            };

            for (int i = 0; i < columns.Count; i++)
            {
                bulkCopy.ColumnMappings.Add(new MySqlBulkCopyColumnMapping(i, columns[i]));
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

            var result = new MySqlResultSetWrapper();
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
    /// High-throughput atomic MySQL/MariaDB Native Bulk MERGE (UPSERT):
    /// Creates a TEMPORARY staging table, streams rows via MySqlBulkCopy, and executes a single atomic
    /// INSERT INTO target SELECT ... FROM staging ON DUPLICATE KEY UPDATE inside a transaction.
    /// </summary>
    public async Task<INpOnWrapperResult> BulkMergeAsync(
        string tableName,
        IReadOnlyList<string> columns,
        IReadOnlyList<string> primaryKeyColumns,
        IReadOnlyList<object?[]> rows,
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

        string stagingTable = $"`_npon_stg_{Guid.NewGuid():N}`";
        try
        {
            string backtickCols = string.Join(", ", columns.Select(c => $"`{c}`"));
            string aliasedCols = string.Join(", ", columns.Select(c => $"__new.`{c}`"));
            var pkSet = new HashSet<string>(primaryKeyColumns, StringComparer.OrdinalIgnoreCase);
            var updateCols = columns.Where(c => !pkSet.Contains(c)).ToList();

            // Create temporary staging table BEFORE BeginTransactionAsync to avoid implicit DDL commit inside InnoDB tx.
            await using (var createCmd = Connection.CreateCommand())
            {
                createCmd.CommandText = $"CREATE TEMPORARY TABLE {stagingTable} LIKE {tableName};";
                await createCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using var tx = await Connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            var bulkCopy = new MySqlBulkCopy(Connection, tx)
            {
                DestinationTableName = stagingTable,
                BulkCopyTimeout = 120
            };

            for (int i = 0; i < columns.Count; i++)
            {
                bulkCopy.ColumnMappings.Add(new MySqlBulkCopyColumnMapping(i, columns[i]));
            }

            using (var reader = new ObjectArrayDataReader(columns, rows))
            {
                await bulkCopy.WriteToServerAsync(reader, cancellationToken).ConfigureAwait(false);
            }

            string duplicateClause = updateCols.Count > 0
                ? "ON DUPLICATE KEY UPDATE " + string.Join(", ", updateCols.Select(c => $"`{c}` = __new.`{c}`"))
                : $"ON DUPLICATE KEY UPDATE `{columns[0]}` = `{columns[0]}`";

            await using (var mergeCmd = Connection.CreateCommand())
            {
                mergeCmd.Transaction = tx;
                mergeCmd.CommandTimeout = 120;
                mergeCmd.CommandText =
                    $"INSERT INTO {tableName} ({backtickCols}) SELECT {aliasedCols} FROM {stagingTable} AS __new {duplicateClause};";
                await mergeCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

            // Drop temporary table outside transaction to avoid implicit DDL commit
            await using (var dropCmd = Connection.CreateCommand())
            {
                dropCmd.CommandText = $"DROP TEMPORARY TABLE IF EXISTS {stagingTable};";
                await dropCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (ResultSetPool != null)
            {
                var wrapper = ResultSetPool.Get();
                wrapper.Reset();
                wrapper.SetSuccess();
                wrapper.ReturnToPool = w => ResultSetPool.Return(w);
                return wrapper;
            }

            var result = new MySqlResultSetWrapper();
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
                    cleanup.CommandText = $"DROP TEMPORARY TABLE IF EXISTS {stagingTable};";
                    await cleanup.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch
            {
                // Ignore temp table cleanup errors
            }
            return CreateFailResult(ex);
        }
        finally
        {
            ResetSessionTimeout();
        }
    }

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<MySqlConnection, MySqlTransaction, CancellationToken, Task<TResult>> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (!IsValidSession || Connection == null)
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            if (!IsValidSession || Connection == null)
                throw new InvalidOperationException("MySQL connection is not valid or closed.");
        }

        await using var tx = await Connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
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

    public async Task ReleaseAdvisoryLocksAsync(
        IEnumerable<string> lockKeys,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidSession || Connection == null)
            return;

        foreach (string key in lockKeys)
        {
            if (string.IsNullOrWhiteSpace(key))
                continue;

            try
            {
                await using var relCmd = Connection.CreateCommand();
                relCmd.CommandText = "SELECT RELEASE_LOCK(@__rel);";
                relCmd.Parameters.AddWithValue("@__rel", key);
                await relCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort advisory lock release on the owning connection/session
            }
        }
    }

    // MySQL error codes liên quan đến mất kết nối
    private static readonly int[] MySqlConnectionErrorCodes =
    {
        1040, // Too many connections
        1042, // Can't get hostname for your address
        1043, // Bad handshake
        1045, // Access denied (wrong credentials)
        1049, // Unknown database
        1053, // Server shutdown in progress
        1077, // MySQL shutdown in progress
        1080, // Forcing close of thread
        1152, // Aborted connection
        1153, // Packet bigger than max_allowed_packet
        1154, // Read error from connection pipe
        1156, // Packets out of order
        1158, // Error reading communication packets
        1159, // Timeout reading communication packets
        1160, // Error writing communication packets
        1161, // Timeout writing communication packets
    };

    // Client error codes (prefix 2xxx)
    private static readonly int[] MySqlClientErrorCodes =
    {
        2002, // Can't connect through socket
        2003, // Can't connect to MySQL server on host
        2006, // MySQL server has gone away
        2013, // Lost connection during query
        2026, // SSL connection error
    };

    #endregion private
}