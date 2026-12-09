using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Infrastructures.NpOn.DuckDbExtCm.Connections;

namespace Common.Infrastructures.DbFactories.NpOn.DuckDbFactory.FactoryResults;

public class DuckDbDriverFactory : BaseDbDriverFactory
{
    private readonly IObjectPoolStore? _poolStore;

    public DuckDbDriverFactory(INpOnConnectOption option, IObjectPoolStore? poolStore = null,
        int connectionNumber = 1) : base(EDb.DuckDb, option, connectionNumber)
    {
        _poolStore = poolStore;
    }

    protected override NpOnDbConnection InitConnection() => CreateDuckDbConnection(Option);

    private NpOnDbConnection CreateDuckDbConnection(INpOnConnectOption? option)
    {
        if (option == null)
        {
            throw new InvalidOperationException(
                "Connection options have not been set or are invalid. Call WithOptions() with valid options before creating connections.");
        }

        if (option is not DuckDbConnectOptions duckOptions)
        {
            throw new ArgumentException("Invalid options for DuckDB. Expected DuckDbConnectOptions.", nameof(option));
        }

        INpOnDbDriver driver = new DuckDbDriver(duckOptions, _poolStore);
        return new NpOnDbConnection<DuckDbDriver>(driver);
    }
}
