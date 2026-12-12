using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Infrastructures.NpOn.MongoDbExtCm.Connections;

namespace Common.Infrastructures.DbFactories.NpOn.MongoDbFactory.FactoryResults;

public class MongoDbDriverFactory : BaseDbDriverFactory
{
    public MongoDbDriverFactory(INpOnConnectOption option, IObjectPoolStore? poolStore = null,
        int connectionNumber = 1) : base(EDb.MongoDb, option, connectionNumber)
    {
        _ = poolStore;
    }

    protected override NpOnDbConnection InitConnection() => CreateMongoConnection(Option);

    private NpOnDbConnection CreateMongoConnection(INpOnConnectOption? option)
    {
        if (option == null)
        {
            throw new InvalidOperationException(
                "Connection options have not been set or are invalid. Call WithOptions() with valid options before creating connections.");
        }

        if (option is not MongoNpOnDbConnectOption mongoOptions)
        {
            throw new ArgumentException("Invalid options for MongoDB. Expected MongoNpOnDbConnectOption.", nameof(option));
        }

        INpOnDbDriver driver = new MongoDbDriver(mongoOptions);
        return new NpOnDbConnection<MongoDbDriver>(driver);
    }
}
