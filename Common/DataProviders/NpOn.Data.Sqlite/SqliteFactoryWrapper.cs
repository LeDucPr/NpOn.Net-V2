using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Infrastructures.DbFactories.NpOn.SqliteFactory.FactoryResults;
using Common.Infrastructures.NpOn.SqliteExtCm.Connections;

namespace Common.Infrastructures.DbFactories.NpOn.SqliteFactory;

/// <summary>
/// UDAL factory wrapper for SQLite databases.
/// </summary>
public class SqliteFactoryWrapper : BaseDbFactoryWrapper, ISqliteFactoryWrapper
{
    /// <summary>
    /// Initializes a new instance of <see cref="SqliteFactoryWrapper"/> from a connection string.
    /// </summary>
    public SqliteFactoryWrapper(
        string openConnectString,
        IObjectPoolStore? poolStore = null,
        int connectionNumber = 1,
        bool isUseCaching = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(openConnectString);
        DbType = EDb.Sqlite;
        Factory = new SqliteDriverFactory(
            option: new SqliteConnectOptions().SetConnectionString(openConnectString),
            poolStore: poolStore,
            connectionNumber: connectionNumber);
        if (isUseCaching)
        {
            this.AddToDbFactoryWrapperCache();
        }
    }

    /// <summary>
    /// Initializes a new instance of <see cref="SqliteFactoryWrapper"/> from an <see cref="INpOnConnectOption"/>.
    /// </summary>
    public SqliteFactoryWrapper(
        INpOnConnectOption connectOption,
        IObjectPoolStore? poolStore = null,
        int connectionNumber = 1,
        bool isUseCaching = true)
    {
        ArgumentNullException.ThrowIfNull(connectOption);
        if (connectOption is not SqliteConnectOptions)
        {
            throw new ArgumentException("connectOption must be a SqliteConnectOptions.", nameof(connectOption));
        }

        DbType = EDb.Sqlite;
        Factory = new SqliteDriverFactory(
            option: connectOption,
            poolStore: poolStore,
            connectionNumber: connectionNumber);
        if (isUseCaching)
        {
            this.AddToDbFactoryWrapperCache();
        }
    }
}
