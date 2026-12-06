using System.ComponentModel.DataAnnotations;

namespace Common.Extensions.NpOn.CommonEnums.DatabaseEnums;

public enum EDb : byte
{
    [Display(Name = "Unknown")] Unknown = 0,
    [Display(Name = "Cassandra")] Cassandra = 1,
    [Display(Name = "ScyllaDb")] ScyllaDb = 2,
    [Display(Name = "Postgres")] Postgres = 3,
    [Display(Name = "MongoDb")] MongoDb = 4,
    [Display(Name = "Mssql")] Mssql = 5,
    [Display(Name = "Redis")] Redis = 6,
    [Display(Name = "ElasticSearch")] ElasticSearch = 7,
    [Display(Name = "YugaBytePg")] YugaBytePg = 8,
    [Display(Name = "ClickHouse")] ClickHouse = 9,
    [Display(Name = "MySql")] MySql = 10,
    [Display(Name = "Neo4j")] Neo4J = 11,
    [Display(Name = "ZeroMqRunAsDbFlow")] ZeroMqRunAsDbFlow = 12,
    [Display(Name = "MinIo")] MinIo = 13,
    [Display(Name = "Sqlite")] Sqlite = 14,
    [Display(Name = "DuckDb")] DuckDb = 15,
    [Display(Name = "Mqtt")] Mqtt = 16,
    [Display(Name = "Nats")] Nats = 17,
}

public static class EDbExtension
{
    public static EDbLanguage ChooseLanguage(this EDb db)
    {
        return db switch
        {
            EDb.Unknown => throw new NotSupportedException($"The database language for '{db}' is not supported."),
            EDb.Cassandra => EDbLanguage.Cql,
            EDb.ScyllaDb => EDbLanguage.Cql,
            EDb.Postgres => EDbLanguage.Sql,
            EDb.Mssql => EDbLanguage.Sql,
            EDb.MongoDb => EDbLanguage.Bson,
            EDb.Redis => EDbLanguage.Json,
            EDb.ElasticSearch => EDbLanguage.Json,
            EDb.YugaBytePg => EDbLanguage.Sql,
            EDb.ClickHouse => EDbLanguage.Sql,
            EDb.MySql => EDbLanguage.Sql,
            EDb.Neo4J => EDbLanguage.Cypher,
            EDb.MinIo => EDbLanguage.Json,
            EDb.Sqlite => EDbLanguage.Sql,
            EDb.DuckDb => EDbLanguage.Sql,
            EDb.Mqtt => EDbLanguage.Json,
            EDb.Nats => EDbLanguage.Json,
            _ => throw new NotSupportedException($"The database language for '{db}' is not supported."),
        };
    }

    public static bool IsValid(this EDb dbType)
    {
        List<EDb> validTypes =
        [
            EDb.Cassandra,
            EDb.ScyllaDb,
            EDb.Postgres,
            EDb.Mssql,
            EDb.MongoDb,
            EDb.Redis,
            EDb.ElasticSearch,
            EDb.YugaBytePg,
            EDb.ClickHouse,
            EDb.MySql,
            EDb.Neo4J,
            EDb.MinIo,
            EDb.Sqlite,
            EDb.DuckDb,
            EDb.Mqtt,
            EDb.Nats,
        ];
        if (validTypes.Contains(dbType)) return true;
        return false;
    }

    public static EDbPoolStrategy GetPoolStrategy(this EDb db)
    {
        return db switch
        {
            EDb.Postgres or EDb.YugaBytePg or EDb.Mssql or EDb.MySql or EDb.ClickHouse
                => EDbPoolStrategy.NativeDriverPool,
            EDb.Cassandra or EDb.ScyllaDb or EDb.Redis or EDb.MongoDb or EDb.ElasticSearch
                or EDb.Neo4J or EDb.MinIo or EDb.Mqtt or EDb.Nats
                => EDbPoolStrategy.MultiplexedSingleton,
            EDb.Sqlite or EDb.DuckDb or EDb.ZeroMqRunAsDbFlow or EDb.Unknown
                => EDbPoolStrategy.BoundedFactoryPool,
            _ => EDbPoolStrategy.BoundedFactoryPool,
        };
    }

    public static ETransferCapability GetTransferCapability(this EDb db)
    {
        return db switch
        {
            EDb.Postgres or EDb.YugaBytePg or EDb.Mssql or EDb.MySql or EDb.Sqlite or EDb.DuckDb
                => ETransferCapability.ReadTabular
                   | ETransferCapability.WriteTabular
                   | ETransferCapability.MergeUpsert
                   | ETransferCapability.BatchWrite
                   | ETransferCapability.AutoSchemaDdl,
            EDb.ClickHouse
                => ETransferCapability.ReadTabular
                   | ETransferCapability.WriteTabular
                   | ETransferCapability.BatchWrite
                   | ETransferCapability.AutoSchemaDdl,
            EDb.Cassandra or EDb.ScyllaDb
                => ETransferCapability.ReadTabular
                   | ETransferCapability.WriteTabular
                   | ETransferCapability.MergeUpsert
                   | ETransferCapability.BatchWrite
                   | ETransferCapability.AutoSchemaDdl,
            EDb.MongoDb or EDb.ElasticSearch or EDb.Redis or EDb.Neo4J
                => ETransferCapability.ReadTabular
                   | ETransferCapability.WriteTabular
                   | ETransferCapability.MergeUpsert
                   | ETransferCapability.BatchWrite
                   | ETransferCapability.DocumentFlatten,
            EDb.MinIo
                => ETransferCapability.ReadTabular
                   | ETransferCapability.WriteTabular
                   | ETransferCapability.BatchWrite
                   | ETransferCapability.DocumentFlatten,
            EDb.Mqtt or EDb.Nats
                => ETransferCapability.StreamOnly,
            EDb.ZeroMqRunAsDbFlow or EDb.Unknown
                => ETransferCapability.None,
            _ => ETransferCapability.None,
        };
    }

    public static EDbTransferCompatibility CheckTransferCompatibility(this EDb source, EDb target)
    {
        ETransferCapability sourceCapability = source.GetTransferCapability();
        if (!sourceCapability.HasFlag(ETransferCapability.ReadTabular))
            return EDbTransferCompatibility.UnsupportedSource;

        ETransferCapability targetCapability = target.GetTransferCapability();
        if (!targetCapability.HasFlag(ETransferCapability.WriteTabular))
            return EDbTransferCompatibility.UnsupportedTarget;

        if (sourceCapability.HasFlag(ETransferCapability.DocumentFlatten)
            || targetCapability.HasFlag(ETransferCapability.DocumentFlatten))
            return EDbTransferCompatibility.ConditionalWithFlatten;

        return EDbTransferCompatibility.Supported;
    }
}