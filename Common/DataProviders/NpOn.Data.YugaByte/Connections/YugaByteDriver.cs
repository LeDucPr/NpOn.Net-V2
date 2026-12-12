using System.Collections.Concurrent;
using System.Data.Common;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.NpOn.PostgresExtCm.Connections;
using Common.Infrastructures.NpOn.YugaByteExtCm.Results;
using Npgsql;

namespace Common.Infrastructures.NpOn.YugaByteExtCm.Connections;

public class YugaByteDriver : PostgresDriver
{
    private const int DefaultKeepaliveSeconds = 15;
    private const int DefaultConnectionIdleLifetimeSeconds = 45;
    private const int DefaultConnectionPruningIntervalSeconds = 10;
    private const int DefaultConnectionLifetimeSeconds = 300;
    private const int DefaultConnectTimeoutSeconds = 5;

    private static readonly ConcurrentDictionary<string, NpgsqlDataSource> YugaByteDataSourceCache =
        new(StringComparer.Ordinal);

    private static readonly ConcurrentDictionary<string, (string Version, string Name)> YugaByteMetadataCache =
        new(StringComparer.Ordinal);
    private readonly IObjectPool<YugaByteResultSetWrapper>? _ybResultSetPool;

    public sealed override string Name { get; set; } = "NpOn-V2.YugaByteDriver";
    public sealed override string Version { get; set; } = "1.0";
    public override EDbPoolStrategy? PreferredPoolStrategy => EDbPoolStrategy.NativeDriverPool;

    public YugaByteDriver(INpOnConnectOption option, IObjectPoolStore? objectPoolStore = null) 
        : base(option, objectPoolStore)
    {
        _ybResultSetPool = objectPoolStore?.GetPool(() => new YugaByteResultSetWrapper());
    }

    public new static string HardenConnectionString(string rawConnectionString)
    {
        if (string.IsNullOrWhiteSpace(rawConnectionString))
            return rawConnectionString;

        var explicitKeys = ExtractNormalizedKeys(rawConnectionString);
        var builder = new NpgsqlConnectionStringBuilder(rawConnectionString);

        if (!explicitKeys.Contains("Pooling"))
            builder.Pooling = true;

        if (!explicitKeys.Contains("Keepalive"))
            builder.KeepAlive = DefaultKeepaliveSeconds;

        if (!explicitKeys.Contains("ConnectionIdleLifetime"))
            builder.ConnectionIdleLifetime = DefaultConnectionIdleLifetimeSeconds;

        if (!explicitKeys.Contains("ConnectionPruningInterval"))
            builder.ConnectionPruningInterval = DefaultConnectionPruningIntervalSeconds;

        if (!explicitKeys.Contains("ConnectionLifetime"))
            builder.ConnectionLifetime = DefaultConnectionLifetimeSeconds;

        if (!explicitKeys.Contains("Timeout")
            && !explicitKeys.Contains("ConnectTimeout")
            && !explicitKeys.Contains("ConnectionTimeout"))
        {
            builder.Timeout = DefaultConnectTimeoutSeconds;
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

    private static NpgsqlDataSource GetOrCreateYugaByteDataSource(string hardenedConnectionString)
    {
        if (YugaByteDataSourceCache.TryGetValue(hardenedConnectionString, out var existing))
            return existing;

        var created = NpgsqlDataSource.Create(hardenedConnectionString);
        if (YugaByteDataSourceCache.TryAdd(hardenedConnectionString, created))
            return created;

        created.Dispose();
        return YugaByteDataSourceCache[hardenedConnectionString];
    }

    public static string BuildConnectionString(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            return connectionString;

        string finalConnString = connectionString;

        // Check if it's potentially a list of hosts without standard Npgsql prefix
        if (!connectionString.Contains("Host=", StringComparison.OrdinalIgnoreCase) &&
            !connectionString.Contains("Server=", StringComparison.OrdinalIgnoreCase))
        {
            // Normalize separators to comma (standard for Npgsql multi-host)
            var hosts = connectionString.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                                       .Select(h => h.Trim());
            var hostList = string.Join(",", hosts);
            finalConnString = $"Host={hostList};Database=yugabyte;";
        }

        // Add Yugabyte/Npgsql smart load balancing parameter if not present
        if (!ExtractNormalizedKeys(finalConnString).Contains("LoadBalanceHosts"))
        {
            finalConnString = finalConnString.TrimEnd(';') + ";Load Balance Hosts=true;";
        }

        return finalConnString;
    }

    public override async Task ConnectAsync(CancellationToken cancellationToken)
    {
        if (IsValidSession) return;

        var connectionString = Option.ConnectionString;
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("YugaByteDB connection string is required.");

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

        string finalConnString = BuildConnectionString(connectionString);
        var connBuilder = new DbConnectionStringBuilder { ConnectionString = finalConnString };
        bool hasUser =
            (connBuilder.TryGetValue("Username", out var u1) && !string.IsNullOrWhiteSpace(u1?.ToString())) ||
            (connBuilder.TryGetValue("User Id", out var u2) && !string.IsNullOrWhiteSpace(u2?.ToString())) ||
            (connBuilder.TryGetValue("UID", out var u3) && !string.IsNullOrWhiteSpace(u3?.ToString()));
        bool hasPassword =
            (connBuilder.TryGetValue("Password", out var p1) && !string.IsNullOrWhiteSpace(p1?.ToString())) ||
            (connBuilder.TryGetValue("PWD", out var p2) && !string.IsNullOrWhiteSpace(p2?.ToString()));
        if (!hasUser || !hasPassword)
        {
            throw new InvalidOperationException(
                "YugaByteDB connection string must explicitly specify Username and Password.");
        }

        string hardenedConnString = HardenConnectionString(finalConnString);
        var dataSource = GetOrCreateYugaByteDataSource(hardenedConnString);
        Connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        if (!YugaByteMetadataCache.TryGetValue(hardenedConnString, out var metadata))
        {
            metadata = (
                Connection.PostgreSqlVersion.ToString(),
                $"YugabyteDB Cluster ({Connection.Host})");
            YugaByteMetadataCache.TryAdd(hardenedConnString, metadata);
        }

        Version = metadata.Version;
        Name = metadata.Name;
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

    // Override fail result creators to use YugaByte specific wrappers
    protected override INpOnWrapperResult CreateFailResult(EDbError error)
    {
        if (_ybResultSetPool != null)
        {
            var wrapper = _ybResultSetPool.Get();
            wrapper.Reset();
            wrapper.SetFail(error);
            wrapper.ReturnToPool = w => _ybResultSetPool.Return((YugaByteResultSetWrapper)w);
            return wrapper;
        }

        return new YugaByteResultSetWrapper().SetFail(error);
    }

    protected override INpOnWrapperResult CreateFailResult(Exception ex)
    {
        if (_ybResultSetPool != null)
        {
            var wrapper = _ybResultSetPool.Get();
            wrapper.Reset();
            wrapper.SetFail(ex);
            wrapper.ReturnToPool = w => _ybResultSetPool.Return((YugaByteResultSetWrapper)w);
            return wrapper;
        }

        return new YugaByteResultSetWrapper().SetFail(ex);
    }
}
