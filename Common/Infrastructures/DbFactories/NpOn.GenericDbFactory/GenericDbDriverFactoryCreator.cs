using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Infrastructures.DbFactories.NpOn.GenericDbFactory.FactoryResults;
using Common.Infrastructures.NpOn.CassandraExtCm.Connections;
using Common.Infrastructures.NpOn.ClickHouseExtCm.Connections;
using Common.Infrastructures.NpOn.DuckDbExtCm.Connections;
using Common.Infrastructures.NpOn.ElasticSearchExtCm.Connections;
using Common.Infrastructures.NpOn.MongoDbExtCm.Connections;
using Common.Infrastructures.NpOn.MssqlExtCm.Connections;
using Common.Infrastructures.NpOn.MySqlExtCm.Connections;
using Common.Infrastructures.NpOn.PostgresExtCm.Connections;
using Common.Infrastructures.NpOn.RedisExtCm.Connections;
using Common.Infrastructures.NpOn.SqliteExtCm.Connections;
using Common.Infrastructures.NpOn.YugaByteExtCm.Connections;

namespace Common.Infrastructures.DbFactories.NpOn.GenericDbFactory;

/// <summary>
/// khởi tạo cùng Starter
/// </summary>
public class GenericDbDriverFactoryCreator
{
    public EDb DbType { get; set; }
    private List<EDbError>? DbErrors { get; set; }
    public List<string>? DbErrorStrings => DbErrors?.Select(e => e.GetDisplayName()).ToList();

    // private 
    private INpOnConnectOption? _connectOptions;
    private IDbDriverFactory? _dbDriverFactory;
    public IDbDriverFactory? GetDbDriverFactory => _dbDriverFactory;
    private readonly int _connectionNumber = 1;

    private void SetDefaultFieldWithoutValue()
    {
        DbErrors ??= null;
        _connectOptions ??= null;
        _dbDriverFactory ??= null;
    }

    public GenericDbDriverFactoryCreator(EDb dbType, string connectString, int connectionNumber = 1)
    {
        if (!dbType.IsValid())
        {
            SetDefaultFieldWithoutValue();
            return;
        }

        _connectionNumber = connectionNumber;
        switch (dbType)
        {
            case EDb.Postgres:
                _connectOptions = new PostgresConnectOption().SetConnectionString(connectString);
                _dbDriverFactory = ConnectionCreator(dbType).GetAwaiter().GetResult();
                break;
            case EDb.Mssql:
                _connectOptions = new MssqlConnectOption().SetConnectionString(connectString);
                _dbDriverFactory = ConnectionCreator(dbType).GetAwaiter().GetResult();
                break;
            case EDb.MongoDb:
                _connectOptions = new MongoNpOnDbConnectOption().SetConnectionString(connectString);
                _dbDriverFactory = ConnectionCreator(dbType).GetAwaiter().GetResult();
                break;
            case EDb.Cassandra:
                _connectOptions = new CassandraConnectOption().SetConnectionString(connectString);
                _dbDriverFactory = ConnectionCreator(dbType).GetAwaiter().GetResult();
                break;
            case EDb.ScyllaDb:
                _connectOptions = new CassandraConnectOption().SetConnectionString(connectString);
                _dbDriverFactory = ConnectionCreator(dbType).GetAwaiter().GetResult();
                break;
            case EDb.Redis:
                _connectOptions = new RedisConnectOption().SetConnectionString(connectString);
                _dbDriverFactory = ConnectionCreator(dbType).GetAwaiter().GetResult();
                break;
            case EDb.ElasticSearch:
                _connectOptions = new ElasticSearchConnectOption().SetConnectionString(connectString);
                _dbDriverFactory = ConnectionCreator(dbType).GetAwaiter().GetResult();
                break;
            case EDb.YugaBytePg:
                _connectOptions = new YugaByteConnectOption().SetConnectionString(connectString);
                _dbDriverFactory = ConnectionCreator(dbType).GetAwaiter().GetResult();
                break;
            case EDb.ClickHouse:
                _connectOptions = new ClickHouseConnectOption().SetConnectionString(connectString);
                _dbDriverFactory = ConnectionCreator(dbType).GetAwaiter().GetResult();
                break;
            case EDb.MySql:
                _connectOptions = new MySqlConnectOption().SetConnectionString(connectString);
                _dbDriverFactory = ConnectionCreator(dbType).GetAwaiter().GetResult();
                break;
            case EDb.DuckDb:
                _connectOptions = new DuckDbConnectOptions().SetConnectionString(connectString);
                _dbDriverFactory = ConnectionCreator(dbType).GetAwaiter().GetResult();
                break;
            case EDb.Sqlite:
                _connectOptions = new SqliteConnectOptions().SetConnectionString(connectString);
                _dbDriverFactory = ConnectionCreator(dbType).GetAwaiter().GetResult();
                break;
        }
    }

    private async Task<IDbDriverFactory?> ConnectionCreator(EDb dbType)
    {
        try
        {
            DbErrors ??= [];
            IDbDriverFactory factory = new GenericDbDriverFactory(dbType, _connectOptions!, _connectionNumber);
            if (factory.GetConnectionNumbers != 0)
            {
                if (factory.FirstValidConnection == null)
                    _ = await factory.OpenConnections();
                if (factory.FirstValidConnection == null)
                {
                    DbErrors.Add(EDbError.CreateConnection);
                    return null;
                }
            }
            return factory;
        }
        catch
        {
            return null;
        }
    }
}