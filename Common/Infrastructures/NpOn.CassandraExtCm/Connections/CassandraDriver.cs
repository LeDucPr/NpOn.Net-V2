using System.Collections.Concurrent;
using Cassandra;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.Transactions;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Infrastructures.NpOn.CassandraExtCm.Cql;
using Common.Infrastructures.NpOn.CassandraExtCm.Results;

namespace Common.Infrastructures.NpOn.CassandraExtCm.Connections;

public class CassandraDriver : NpOnDbDriver
{
    private ICluster? _cluster;
    private ISession? _session;
    protected ISession? Session { get => _session; set => _session = value; }
    private readonly IObjectPool<CassandraResultSetWrapper>? _resultSetPool;
    public sealed override string Name { get; set; }
    public sealed override string Version { get; set; }

    public override bool IsValidSession => _session is { IsDisposed: false };
    public override EDbPoolStrategy? PreferredPoolStrategy => EDbPoolStrategy.MultiplexedSingleton;

    public CassandraDriver(CassandraConnectOption option, IObjectPoolStore? objectPoolStore = null) : base(option)
    {
        if (objectPoolStore != null)
        {
            _resultSetPool = objectPoolStore.GetPool(() => new CassandraResultSetWrapper());
        }
    }

    public override async Task ConnectAsync(CancellationToken cancellationToken)
    {
        if (IsValidSession)
        {
            return;
        }

        var staleSession = Interlocked.Exchange(ref _session, null);
        if (staleSession != null && !staleSession.IsDisposed)
        {
            try
            {
                await staleSession.ShutdownAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore errors shutting down stale session.
            }
        }

        if (_cluster == null)
        {
            var cassandraBuilder = Cluster.Builder();
            int? resolvedPort = Option.Port;
            if (Option.ContactAddresses is { Length: > 0 })
            {
                cassandraBuilder.AddContactPoints(Option.ContactAddresses);
            }
            else if (!string.IsNullOrWhiteSpace(Option.ConnectionString))
            {
                var hosts = new List<string>();
                foreach (var token in Option.ConnectionString.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    int colonIdx = token.LastIndexOf(':');
                    if (colonIdx > 0 && int.TryParse(token[(colonIdx + 1)..], out int parsedPort) && parsedPort > 0)
                    {
                        hosts.Add(token[..colonIdx]);
                        resolvedPort ??= parsedPort;
                    }
                    else
                    {
                        hosts.Add(token);
                    }
                }
                if (hosts.Count > 0)
                {
                    cassandraBuilder.AddContactPoints(hosts);
                }
            }

            if (resolvedPort is > 0)
            {
                cassandraBuilder.WithPort(resolvedPort.Value);
            }

            _cluster = cassandraBuilder.Build();
            Name = cassandraBuilder.ApplicationName;
            Version = cassandraBuilder.ApplicationVersion;
        }

        _session = await _cluster.ConnectAsync(Option.Keyspace).ConfigureAwait(false);
    }

    public override async Task DisconnectAsync()
    {
        var session = Interlocked.Exchange(ref _session, null);
        var cluster = Interlocked.Exchange(ref _cluster, null);
        bool shutdownImmediate = Option?.IsShutdownImmediate ?? false;

        if (!shutdownImmediate)
        {
            if (session != null)
            {
                try
                {
                    await session.ShutdownAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Ignore session shutdown errors on dropped cluster connection.
                }
            }

            if (cluster != null)
            {
                try
                {
                    await cluster.ShutdownAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Ignore cluster shutdown errors on dropped connection.
                }
            }
        }
        else
        {
            try
            {
                session?.Dispose();
            }
            catch
            {
                // Ignore session dispose errors.
            }

            try
            {
                cluster?.Dispose();
            }
            catch
            {
                // Ignore cluster dispose errors.
            }
        }
    }

    public override async Task<INpOnWrapperResult> Execute(IBaseNpOnDbCommand? command)
    {
        if (!IsValidSession || _session == null)
            return CreateFailResult(EDbError.Session);
        if (command is not INpOnDbCommand execCommand)
            return CreateFailResult(EDbError.Command);
        if (string.IsNullOrWhiteSpace(execCommand.CommandText))
            return CreateFailResult(EDbError.CommandText);

        try
        {
            SimpleStatement statement;
            if (execCommand.Parameters != null && execCommand.Parameters.Any())
            {
                var values = new List<object?>();
                foreach (var prm in execCommand.Parameters)
                {
                    var targetDbType = ECassandraDbType.Unknown;
                    if (prm is NpOnDbCommandParam<ECassandraDbType> typedParam)
                        targetDbType = typedParam.ParamType;

                    // value and type logic
                    if (targetDbType != ECassandraDbType.Unknown)
                    {
                        // Here you can do custom casting inside driver if specific ECassandraDbType requires it
                        // For Cassandra driver DataStax, most primitive matching is fine
                        values.Add(prm.ParamValue);
                    }
                    else
                    {
                        values.Add(prm.ParamValue);
                    }
                }

                statement = new SimpleStatement(execCommand.CommandText, values.ToArray());
            }
            else
            {
                statement = new SimpleStatement(execCommand.CommandText);
            }

            if (command is CassandraCommand cassCmd)
            {
                if (cassCmd.ConsistencyLevel.HasValue)
                    statement.SetConsistencyLevel(cassCmd.ConsistencyLevel.Value);
                if (cassCmd.SerialConsistencyLevel.HasValue)
                    statement.SetSerialConsistencyLevel(cassCmd.SerialConsistencyLevel.Value);
            }

            RowSet rowSet = await _session.ExecuteAsync(statement).ConfigureAwait(false);

            HashSet<string>? primaryKeys = null;
            if (rowSet.Columns.Length > 0)
            {
                // Lấy Keyspace và Table từ metadata trong RowSet (đầu tiên)
                var firstCol = rowSet.Columns[0];
                if (!string.IsNullOrEmpty(firstCol.Keyspace) && !string.IsNullOrEmpty(firstCol.Table))
                    primaryKeys = GetPrimaryKeys(firstCol.Keyspace, firstCol.Table);
            }

            if (_resultSetPool != null)
            {
                var wrapper = _resultSetPool.Get();
                wrapper.Reset();
                wrapper.Init(rowSet, primaryKeys);
                wrapper.ReturnToPool = w => _resultSetPool.Return(w);
                return wrapper;
            }

            return new CassandraResultSetWrapper(rowSet, primaryKeys);
        }
        catch (Cassandra.NoHostAvailableException)
        {
            // No Cassandra node is reachable
            throw; // System.Data.Common.DbException
        }
        // TCP connection error to the cluster
        catch (ReadTimeoutException ex)
        {
            return CreateFailResult(ex);
        }
        catch (WriteTimeoutException ex)
        {
            return CreateFailResult(ex);
        }
        catch (UnavailableException)
        {
            throw; // Not enough replicas alive to execute the query
        }
        catch (DriverInternalError)
        {
            throw; // Driver internal error (usually a bug or corrupted state)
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

    public override Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>> ExecuteWithTransaction(
        IEnumerable<IBaseNpOnDbCommand> commands,
        CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException(
            "Cassandra/ScyllaDB does not support multi-partition ACID transactions; use single-partition Paxos LWT.");
    }

    protected override Task<INpOnDbTransaction> CreateTransaction(CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException(
            "Cassandra/ScyllaDB does not support multi-partition ACID transactions; use single-partition Paxos LWT.");
    }

    private INpOnWrapperResult CreateFailResult(EDbError error)
    {
        if (_resultSetPool != null)
        {
            var wrapper = _resultSetPool.Get();
            wrapper.Reset();
            wrapper.SetFail(error);
            wrapper.ReturnToPool = w => _resultSetPool.Return(w);
            return wrapper;
        }

        return new CassandraResultSetWrapper().SetFail(error);
    }

    private INpOnWrapperResult CreateFailResult(Exception ex)
    {
        if (_resultSetPool != null)
        {
            var wrapper = _resultSetPool.Get();
            wrapper.Reset();
            wrapper.SetFail(ex);
            wrapper.ReturnToPool = w => _resultSetPool.Return(w);
            return wrapper;
        }

        return new CassandraResultSetWrapper().SetFail(ex);
    }

    private static readonly ConcurrentDictionary<string, HashSet<string>> PrimaryKeyCache = new(StringComparer.OrdinalIgnoreCase);

    private HashSet<string> GetPrimaryKeys(string keyspaceName, string tableName)
    {
        if (!SqlIdentifierValidator.IsValidIdentifier(keyspaceName) ||
            !SqlIdentifierValidator.IsValidIdentifier(tableName))
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var cacheKey = $"{keyspaceName}.{tableName}";
        if (PrimaryKeyCache.TryGetValue(cacheKey, out var cached))
            return cached;

        var primaryKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_cluster == null) return primaryKeys;

        try
        {
            var table = _cluster.Metadata.GetTable(keyspaceName, tableName);
            if (table != null)
            {
                if (table.PartitionKeys != null)
                    foreach (var col in table.PartitionKeys)
                        primaryKeys.Add(col.Name);

                if (table.ClusteringKeys != null)
                    foreach (var cluster in table.ClusteringKeys)
                        primaryKeys.Add(cluster.Item1.Name);
            }
        }
        catch
        {
            // Fallback for ScyllaDB schema parser compatibility
            try
            {
                if (_session != null)
                {
                    var stmt = new SimpleStatement(
                        "SELECT column_name, kind FROM system_schema.columns WHERE keyspace_name = ? AND table_name = ?",
                        keyspaceName,
                        tableName);
                    var rs = _session.Execute(stmt);
                    foreach (var row in rs)
                    {
                        var kind = row.GetValue<string>("kind");
                        if (kind == "partition_key" || kind == "clustering")
                        {
                            primaryKeys.Add(row.GetValue<string>("column_name"));
                        }
                    }
                }
            }
            catch
            {
                // Non-fatal
            }
        }

        PrimaryKeyCache[cacheKey] = primaryKeys;
        return primaryKeys;
    }

    /// <summary>
    /// High-throughput Cassandra/ScyllaDB bulk write using a cached Prepared Statement + Bounded Concurrent Async Fan-out.
    /// Avoids multi-partition UNLOGGED BATCH coordinator bottlenecks per ScyllaDB/Cassandra official best practices.
    /// </summary>
    public async Task<INpOnWrapperResult> BulkInsertAsync(
        string tableName,
        IReadOnlyList<string> columns,
        IReadOnlyList<object?[]> rows,
        int maxDegreeOfParallelism = 64,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tableName) || columns.Count == 0 || rows.Count == 0)
            return new CassandraResultSetWrapper().SetFail(EDbError.Command);

        if (!IsValidSession || _session == null)
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            if (!IsValidSession || _session == null)
                return new CassandraResultSetWrapper().SetFail(EDbError.Connection);
        }

        try
        {
            string colList = string.Join(", ", columns);
            string placeholders = string.Join(", ", Enumerable.Repeat("?", columns.Count));
            string cql = $"INSERT INTO {tableName} ({colList}) VALUES ({placeholders})";
            PreparedStatement prepared = await _session.PrepareAsync(cql).ConfigureAwait(false);

            int concurrency = Math.Max(1, Math.Min(maxDegreeOfParallelism, rows.Count));
            using var gate = new SemaphoreSlim(concurrency, concurrency);
            var tasks = new Task[rows.Count];

            for (int r = 0; r < rows.Count; r++)
            {
                object?[] rowValues = rows[r];
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                tasks[r] = ExecuteBoundRowAsync(_session, prepared, rowValues, gate);
            }

            await Task.WhenAll(tasks).ConfigureAwait(false);

            if (_resultSetPool != null)
            {
                var wrapper = _resultSetPool.Get();
                wrapper.Reset();
                wrapper.SetSuccess();
                wrapper.ReturnToPool = w => _resultSetPool.Return(w);
                return wrapper;
            }

            var result = new CassandraResultSetWrapper();
            result.SetSuccess();
            return result;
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

    private static async Task ExecuteBoundRowAsync(
        ISession session,
        PreparedStatement prepared,
        object?[] rowValues,
        SemaphoreSlim gate)
    {
        try
        {
            BoundStatement bound = prepared.Bind(rowValues);
            await session.ExecuteAsync(bound).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    // protected override async ValueTask DisposeAsyncCore()
    // {
    //     await DisconnectAsync().ConfigureAwait(false);
    // }
}