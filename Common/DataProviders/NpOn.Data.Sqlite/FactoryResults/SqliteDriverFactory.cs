using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Infrastructures.NpOn.SqliteExtCm.Connections;

namespace Common.Infrastructures.DbFactories.NpOn.SqliteFactory.FactoryResults;

/// <summary>
/// Driver factory responsible for creating pooled <see cref="SqliteDriver"/> connections.
/// </summary>
public class SqliteDriverFactory : BaseDbDriverFactory
{
    private readonly IObjectPoolStore? _poolStore;

    /// <summary>
    /// Initializes a new instance of <see cref="SqliteDriverFactory"/>.
    /// </summary>
    public SqliteDriverFactory(
        INpOnConnectOption option,
        IObjectPoolStore? poolStore = null,
        int connectionNumber = 1)
        : base(EDb.Sqlite, option, connectionNumber)
    {
        _poolStore = poolStore;
    }

    /// <inheritdoc />
    protected override NpOnDbConnection InitConnection() => CreateSqliteConnection(Option);

    private NpOnDbConnection CreateSqliteConnection(INpOnConnectOption? option)
    {
        if (option == null)
        {
            throw new InvalidOperationException(
                "Connection options have not been set or are invalid. Call WithOptions() with valid options before creating connections.");
        }

        if (option is not SqliteConnectOptions sqliteOptions)
        {
            throw new ArgumentException("Invalid options for SQLite. Expected SqliteConnectOptions.", nameof(option));
        }

        INpOnDbDriver driver = new SqliteDriver(sqliteOptions, _poolStore);
        return new NpOnDbConnection<SqliteDriver>(driver);
    }
}
