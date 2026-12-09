using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.Connections;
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

namespace Common.Infrastructures.DbFactories.NpOn.GenericDbFactory.FactoryResults;

public class GenericDbDriverFactory : BaseDbDriverFactory
{
    public GenericDbDriverFactory(EDb dbType, INpOnConnectOption option, int connectionNumber = 1)
        : base(dbType, option, connectionNumber)
    {
    }

    protected override NpOnDbConnection InitConnection()
    {
        if (Option == null)
        {
            throw new InvalidOperationException(
                "Connection options have not been set or are invalid. Call WithOptions() with valid options before creating connections.");
        }

        return DbType switch
        {
            EDb.Cassandra or EDb.ScyllaDb => CreateCassandraConnection(Option),
            EDb.Postgres => CreatePostgresConnection(Option),
            EDb.YugaBytePg => CreateYugaByteConnection(Option),
            EDb.MongoDb => CreateMongoDbConnection(Option),
            EDb.Mssql => CreateMssqlDbConnection(Option),
            EDb.MySql => CreateMySqlConnection(Option),
            EDb.Redis => CreateRedisDbConnection(Option),
            EDb.ClickHouse => CreateClickHouseDbConnection(Option),
            EDb.ElasticSearch => CreateElasticSearchConnection(Option),
            EDb.DuckDb => CreateDuckDbConnection(Option),
            EDb.Sqlite => CreateSqliteConnection(Option),
            _ => throw new NotSupportedException($"The database type '{DbType}' is not supported.")
        };
    }


    #region Cassandra

    private NpOnDbConnection CreateCassandraConnection(INpOnConnectOption option)
    {
        if (option is not CassandraConnectOption cassandraOptions)
        {
            throw new ArgumentException("Invalid options for Cassandra. Expected CassandraConnectOptions.",
                nameof(option));
        }

        INpOnDbDriver driver = CreateCassandraDriver(cassandraOptions);
        return new NpOnDbConnection<CassandraDriver>(driver);
    }

    private INpOnDbDriver CreateCassandraDriver(INpOnConnectOption option)
    {
        if (option is not CassandraConnectOption cassandraOptions)
        {
            throw new ArgumentException("Invalid options provided for CassandraCM. Expected CassandraConnectOptions.",
                nameof(option));
        }

        return new CassandraDriver(cassandraOptions);
    }

    #endregion Cassandra


    #region Postgres

    private NpOnDbConnection CreatePostgresConnection(INpOnConnectOption option)
    {
        if (option is not PostgresConnectOption postgresOptions)
        {
            throw new ArgumentException("Invalid options for Postgres. Expected PostgresConnectOptions.",
                nameof(option));
        }

        INpOnDbDriver driver = CreatePostgresDriver(postgresOptions);
        return new NpOnDbConnection<PostgresDriver>(driver);
    }

    private INpOnDbDriver CreatePostgresDriver(INpOnConnectOption option)
    {
        if (option is not PostgresConnectOption postgresOptions)
        {
            throw new ArgumentException("Invalid options provided for PostgresSQL. Expected PostgresConnectOptions.",
                nameof(option));
        }

        return new PostgresDriver(postgresOptions);
    }

    #endregion Postgres


    #region MongoDb

    private NpOnDbConnection CreateMongoDbConnection(INpOnConnectOption option)
    {
        if (option is not MongoNpOnDbConnectOption mongoOptions)
        {
            throw new ArgumentException("Invalid options for MongoDB. Expected MongoDbConnectOptions.",
                nameof(option));
        }

        INpOnDbDriver driver = CreateMongoDbDriver(mongoOptions);
        return new NpOnDbConnection<MongoDbDriver>(driver);
    }

    private INpOnDbDriver CreateMongoDbDriver(INpOnConnectOption option)
    {
        if (option is not MongoNpOnDbConnectOption mongoOptions)
        {
            throw new ArgumentException("Invalid options provided for MongoDB. Expected MongoDbConnectOptions.",
                nameof(option));
        }

        return new MongoDbDriver(mongoOptions);
    }

    #endregion MongoDb


    #region Mssql

    private NpOnDbConnection CreateMssqlDbConnection(INpOnConnectOption option)
    {
        if (option is not MssqlConnectOption mssqlOptions)
        {
            throw new ArgumentException("Invalid options for Mssql. Expected MssqlConnectOptions.",
                nameof(option));
        }

        INpOnDbDriver driver = CreateMssqlDriver(mssqlOptions);
        return new NpOnDbConnection<MssqlDriver>(driver);
    }

    private INpOnDbDriver CreateMssqlDriver(INpOnConnectOption option)
    {
        if (option is not MssqlConnectOption mssqlOptions)
        {
            throw new ArgumentException("Invalid options provided for Mssql. Expected MssqlConnectOptions.",
                nameof(option));
        }

        return new MssqlDriver(mssqlOptions);
    }

    #endregion Mssql


    #region Redis

    private NpOnDbConnection CreateRedisDbConnection(INpOnConnectOption option)
    {
        if (option is not RedisConnectOption redisOptions)
        {
            throw new ArgumentException("Invalid options for Redis. Expected RedisConnectOptions.",
                nameof(option));
        }

        INpOnDbDriver driver = CreateRedisDriver(redisOptions);
        return new NpOnDbConnection<RedisDriver>(driver);
    }

    private INpOnDbDriver CreateRedisDriver(INpOnConnectOption option)
    {
        if (option is not RedisConnectOption redisOptions)
        {
            throw new ArgumentException("Invalid options provided for Redis. Expected RedisConnectOptions.",
                nameof(option));
        }

        return new RedisDriver(redisOptions);
    }

    #endregion Redis


    #region ClickHouse

    private NpOnDbConnection CreateClickHouseDbConnection(INpOnConnectOption option)
    {
        if (option is not ClickHouseConnectOption clickHouseOptions)
        {
            throw new ArgumentException("Invalid options for ClickHouse. Expected ClickHouseConnectOptions.",
                nameof(option));
        }

        INpOnDbDriver driver = CreateClickHouseDriver(clickHouseOptions);
        return new NpOnDbConnection<ClickHouseDriver>(driver);
    }

    private INpOnDbDriver CreateClickHouseDriver(INpOnConnectOption option)
    {
        if (option is not ClickHouseConnectOption clickHouseOptions)
        {
            throw new ArgumentException("Invalid options provided for ClickHouse. Expected ClickHouseConnectOptions.",
                nameof(option));
        }

        return new ClickHouseDriver(clickHouseOptions);
    }

    #endregion ClickHouse


    #region ElasticSearch

    private NpOnDbConnection CreateElasticSearchConnection(INpOnConnectOption option)
    {
        if (option is not ElasticSearchConnectOption elasticOptions)
        {
            throw new ArgumentException("Invalid options for ElasticSearch. Expected ElasticSearchConnectOptions.",
                nameof(option));
        }

        INpOnDbDriver driver = CreateElasticSearchDriver(elasticOptions);
        return new NpOnDbConnection<ElasticSearchDriver>(driver);
    }

    private INpOnDbDriver CreateElasticSearchDriver(INpOnConnectOption option)
    {
        if (option is not ElasticSearchConnectOption elasticOptions)
        {
            throw new ArgumentException(
                "Invalid options provided for ElasticSearch. Expected ElasticSearchConnectOptions.",
                nameof(option));
        }

        return new ElasticSearchDriver(elasticOptions);
    }

    #endregion ElasticSearch


    #region YugaBytePg

    private NpOnDbConnection CreateYugaByteConnection(INpOnConnectOption option)
    {
        if (option is not YugaByteConnectOption ybOptions)
        {
            throw new ArgumentException("Invalid options for YugaBytePg. Expected YugaByteConnectOption.",
                nameof(option));
        }

        INpOnDbDriver driver = new YugaByteDriver(ybOptions, ybOptions.PoolStore);
        return new NpOnDbConnection<YugaByteDriver>(driver);
    }

    #endregion YugaBytePg


    #region MySql

    private NpOnDbConnection CreateMySqlConnection(INpOnConnectOption option)
    {
        if (option is not MySqlConnectOption mysqlOptions)
        {
            throw new ArgumentException("Invalid options for MySql. Expected MySqlConnectOption.",
                nameof(option));
        }

        INpOnDbDriver driver = new MySqlDriver(mysqlOptions, mysqlOptions.PoolStore);
        return new NpOnDbConnection<MySqlDriver>(driver);
    }

    #endregion MySql


    #region DuckDb

    private NpOnDbConnection CreateDuckDbConnection(INpOnConnectOption option)
    {
        if (option is not DuckDbConnectOptions duckOptions)
        {
            throw new ArgumentException("Invalid options for DuckDb. Expected DuckDbConnectOptions.",
                nameof(option));
        }

        INpOnDbDriver driver = new DuckDbDriver(duckOptions);
        return new NpOnDbConnection<DuckDbDriver>(driver);
    }

    #endregion DuckDb


    #region Sqlite

    private NpOnDbConnection CreateSqliteConnection(INpOnConnectOption option)
    {
        if (option is not SqliteConnectOptions sqliteOptions)
        {
            throw new ArgumentException("Invalid options for Sqlite. Expected SqliteConnectOptions.",
                nameof(option));
        }

        INpOnDbDriver driver = new SqliteDriver(sqliteOptions);
        return new NpOnDbConnection<SqliteDriver>(driver);
    }

    #endregion Sqlite
}