using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Microsoft.Extensions.Logging;

namespace Common.Infrastructures.NpOn.CassandraExtCm.Connections;

public class CassandraConnectOption : NpOnDbConnectOption<CassandraDriver>
{
    public IObjectPoolStore? PoolStore { get; set; }
    public EDb DbType { get; private set; } = EDb.Cassandra;

    public CassandraConnectOption SetDbType(EDb dbType)
    {
        if (dbType is not (EDb.Cassandra or EDb.ScyllaDb))
            throw new ArgumentOutOfRangeException(
                nameof(dbType),
                dbType,
                "CassandraConnectOption only supports EDb.Cassandra or EDb.ScyllaDb.");

        DbType = dbType;
        return this;
    }

    public override bool IsConnectValid()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(Keyspace))
            {
                Logger.LogError($"Keyspace is require for {GetType()}");
                throw new ArgumentNullException($"{GetType()} is require {nameof(Keyspace)}");
            }

            if (string.IsNullOrWhiteSpace(ConnectionString))
            {
                Logger.LogError($"ConnectionString is require for {GetType()}");
                throw new ArgumentNullException($"{GetType()} is require {nameof(ConnectionString)}");
            }

            // if (Port == null || Port == 0) // Default = 9042 (Cassandra/ScyllaDb)
            // {
            //     _logger.LogError($"Port is require for {GetType()}");
            //     throw new ArgumentNullException($"{GetType()} is require {nameof(Port)}");
            // }
        }
        catch (ArgumentNullException)
        {
            return false;
        }
        return base.IsValid();
    }

    public override bool IsValid(string? propertyName = null)
    {
        if (propertyName == null)
            return true;
        return propertyName switch
        {
            nameof(SetConnectionString) => !string.IsNullOrWhiteSpace(ConnectionString),
            nameof(SetKeyspace) => !string.IsNullOrWhiteSpace(Keyspace),
            nameof(SetDatabaseName) => !string.IsNullOrWhiteSpace(DatabaseName),
            nameof(SetCollectionName) => !string.IsNullOrWhiteSpace(CollectionName),
            _ => true
        };
    }
}