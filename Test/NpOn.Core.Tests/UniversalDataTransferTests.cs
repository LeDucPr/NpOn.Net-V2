using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.Transfers;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;
using Common.Extensions.NpOn.ICommonDb.Transfers;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Infrastructures.NpOn.DuckDbExtCm.Connections;
using Common.Infrastructures.NpOn.SqliteExtCm.Connections;
using NpOn.Core.Tests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

#region Transfer Verification ReadModels

public sealed record TransferMultiTypeRModel : NpOnBaseGrpcObject
{
    public int Id { get; set; }
    public long BigVal { get; set; }
    public double Score { get; set; }
    public bool IsActive { get; set; }
    public string? Label { get; set; }
    public Guid ExtGuid { get; set; }
    public DateTime CreatedUtc { get; set; }
    public string? Note { get; set; }
    public int? OptCode { get; set; }

    public override Dictionary<string, string>? FieldMap { get; protected set; }

    public TransferMultiTypeRModel()
    {
        CreateDefaultFieldMapper();
    }

    protected override void FieldMapper()
    {
        FieldMap ??= new(StringComparer.OrdinalIgnoreCase);
        FieldMap[nameof(Id)] = "id";
        FieldMap[nameof(BigVal)] = "big_val";
        FieldMap[nameof(Score)] = "score";
        FieldMap[nameof(IsActive)] = "is_active";
        FieldMap[nameof(Label)] = "label";
        FieldMap[nameof(ExtGuid)] = "ext_guid";
        FieldMap[nameof(CreatedUtc)] = "created_utc";
        FieldMap[nameof(Note)] = "note";
        FieldMap[nameof(OptCode)] = "opt_code";
    }
}

public sealed record AccSrvAccountTransferRModel : NpOnBaseGrpcObject
{
    public Guid Id { get; set; }
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? FullName { get; set; }
    public string? PhoneNumber { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? AvatarUrl { get; set; }
    public int? Permission { get; set; }
    public string? Email { get; set; }
    public int Status { get; set; }

    public override Dictionary<string, string>? FieldMap { get; protected set; }

    public AccSrvAccountTransferRModel()
    {
        CreateDefaultFieldMapper();
    }

    protected override void FieldMapper()
    {
        FieldMap ??= new(StringComparer.OrdinalIgnoreCase);
        FieldMap[nameof(Id)] = "id";
        FieldMap[nameof(Username)] = "username";
        FieldMap[nameof(Password)] = "password";
        FieldMap[nameof(FullName)] = "full_name";
        FieldMap[nameof(PhoneNumber)] = "phone_number";
        FieldMap[nameof(CreatedAt)] = "created_at";
        FieldMap[nameof(UpdatedAt)] = "updated_at";
        FieldMap[nameof(AvatarUrl)] = "avatar_url";
        FieldMap[nameof(Permission)] = "permission";
        FieldMap[nameof(Email)] = "email";
        FieldMap[nameof(Status)] = "status";
    }
}

public sealed class TransferNestedPayloadDto
{
    public string DeviceId { get; set; } = string.Empty;
    public int FirmwareMajor { get; set; }
    public List<string> Sensors { get; set; } = [];
}

#endregion

[Collection("DriverGcBenchmarks")]
public class UniversalDataTransferTests(ITestOutputHelper output)
{
    #region Named Constants (No Magic Numbers)

    private const int ZeroCount = 0;
    private const int FirstIndex = 0;
    private const int SingleCount = 1;
    private const int SecondIndex = 1;
    private const int EvenDivisor = 2;

    // 16x16 Compatibility Matrix expected counts
    private const int ExpectedValidDbCount = 16;
    private const int ExpectedTransferableDbCount = 14;
    private const int ExpectedSchemaDbCount = 9;
    private const int ExpectedSchemalessDbCount = 5;
    private const int ExpectedStreamOnlyDbCount = 2;
    private const int ExpectedDirectedPairCount = 240;
    private const int ExpectedCompatiblePairCount = 182;
    private const int ExpectedPureSupportedPairCount = 72;
    private const int ExpectedConditionalFlattenPairCount = 110;
    private const int ExpectedIncompatiblePairCount = 58;
    private const int ExpectedUnsupportedSourcePairCount = 30;
    private const int ExpectedUnsupportedTargetPairCount = 28;

    // Dialect test constants
    private const int SamplePageSize = 25;
    private const int SampleOffset = 50;
    private const int SampleCursorId = 42;
    private const int SampleFirmwareMajor = 3;
    private const int SampleRowIdOne = 1;
    private const int SampleRowIdTwo = 2;
    private const double SampleScoreOne = 98.5;
    private const double SampleScoreTwo = 87.25;

    // Live SQLite <-> DuckDB constants
    private const int LiveInitialRowCount = 10;
    private const int LiveTransferPageSize = 3;
    private const int LiveExpectedInitialBatches = 4;
    private const int LiveMutatedRowId = 5;
    private const int LiveInsertedRowId = 11;
    private const int LiveExpectedUpsertedRowCount = 11;
    private const int LiveExpectedUpsertedBatches = 4;
    private const int LiveNullOptCodeStartRow = 4;
    private const long BaseBigVal = 9_000_000_000L;
    private const double ScoreIncrement = 1.25;
    private const double MutatedScore = 999.75;
    private const int OptCodeMultiplier = 100;
    private const int MutatedOptCode = 777;
    private const int InsertedOptCode = 1111;
    private const int DoublePrecisionDigits = 6;
    private const int LivePoolSize = 4;
    private const int SqliteBusyTimeoutMs = 5000;
    private const int SqliteCacheSizeKb = 4096;
    private const int BaseYear = 2026;
    private const int BaseMonth = 6;
    private const int BaseDay = 15;
    private const int BaseHour = 10;
    private const int BaseMinute = 30;

    // Live 3-hop Postgres -> SQLite -> DuckDB constants
    private static string LocalPostgresAccountConnStr => LiveTestEndpoints.PostgresAccountConnStr;
    private const long PostgresMaxRows = 50L;
    private const int PostgresTransferPageSize = 25;
    private const double TimestampToleranceSeconds = 1.0;

    // 16x16 Matrix orchestration constants
    private const int MatrixRowsPerEndpoint = 4;
    private const int MatrixPageSize = 2;
    private const int MatrixExpectedBatches = 2;

    // 10,000-row GC Gen2 & Throughput benchmark constants
    private const int BenchmarkTotalRows = 10_000;
    private const int BenchmarkPageSize = 500;
    private const int BenchmarkExpectedBatches = 20;
    private const int BenchmarkWarmupRows = 500;
    private const double BenchmarkMinThroughputRowsPerSec = 10_000.0;
    private const int GcGenerationZero = 0;
    private const int GcGenerationOne = 1;
    private const int GcGenerationTwo = 2;

    private static readonly EDb[] All16ValidDbs =
    [
        EDb.Cassandra,
        EDb.ScyllaDb,
        EDb.Postgres,
        EDb.MongoDb,
        EDb.Mssql,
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
        EDb.Nats
    ];

    private static readonly EDb[] All14TransferableDbs =
    [
        EDb.Postgres,
        EDb.YugaBytePg,
        EDb.Mssql,
        EDb.MySql,
        EDb.ClickHouse,
        EDb.Sqlite,
        EDb.DuckDb,
        EDb.Cassandra,
        EDb.ScyllaDb,
        EDb.MongoDb,
        EDb.ElasticSearch,
        EDb.Redis,
        EDb.Neo4J,
        EDb.MinIo
    ];

    private static readonly EDb[] SchemaDbs =
    [
        EDb.Postgres,
        EDb.YugaBytePg,
        EDb.Mssql,
        EDb.MySql,
        EDb.ClickHouse,
        EDb.Sqlite,
        EDb.DuckDb,
        EDb.Cassandra,
        EDb.ScyllaDb
    ];

    private static readonly EDb[] SchemalessDbs =
    [
        EDb.MongoDb,
        EDb.ElasticSearch,
        EDb.Redis,
        EDb.Neo4J,
        EDb.MinIo
    ];

    private static readonly EDb[] StreamOnlyDbs =
    [
        EDb.Mqtt,
        EDb.Nats
    ];

    #endregion

    #region (a) Full 16x16 Compatibility Matrix

    [Fact]
    public void CompatibilityMatrix_All16ValidDbsPlusZeroMqAndUnknown_ShouldMatchExactCounts()
    {
        Assert.Equal(ExpectedValidDbCount, All16ValidDbs.Length);
        Assert.Equal(ExpectedTransferableDbCount, All14TransferableDbs.Length);
        Assert.Equal(ExpectedSchemaDbCount, SchemaDbs.Length);
        Assert.Equal(ExpectedSchemalessDbCount, SchemalessDbs.Length);
        Assert.Equal(ExpectedStreamOnlyDbCount, StreamOnlyDbs.Length);

        foreach (EDb db in All16ValidDbs)
            Assert.True(db.IsValid(), $"{db} must be a valid EDb.");

        Assert.False(EDb.ZeroMqRunAsDbFlow.IsValid());
        Assert.False(EDb.Unknown.IsValid());

        // Verify capability flags per engine class
        foreach (EDb db in SchemaDbs)
        {
            ETransferCapability cap = db.GetTransferCapability();
            Assert.True(cap.HasFlag(ETransferCapability.ReadTabular));
            Assert.True(cap.HasFlag(ETransferCapability.WriteTabular));
            Assert.True(cap.HasFlag(ETransferCapability.BatchWrite));
            Assert.True(cap.HasFlag(ETransferCapability.AutoSchemaDdl));
            Assert.False(cap.HasFlag(ETransferCapability.DocumentFlatten));
            Assert.False(cap.HasFlag(ETransferCapability.StreamOnly));

            if (db == EDb.ClickHouse)
                Assert.False(cap.HasFlag(ETransferCapability.MergeUpsert));
            else
                Assert.True(cap.HasFlag(ETransferCapability.MergeUpsert));
        }

        foreach (EDb db in SchemalessDbs)
        {
            ETransferCapability cap = db.GetTransferCapability();
            Assert.True(cap.HasFlag(ETransferCapability.ReadTabular));
            Assert.True(cap.HasFlag(ETransferCapability.WriteTabular));
            Assert.True(cap.HasFlag(ETransferCapability.BatchWrite));
            Assert.True(cap.HasFlag(ETransferCapability.DocumentFlatten));
            Assert.False(cap.HasFlag(ETransferCapability.AutoSchemaDdl));
            Assert.False(cap.HasFlag(ETransferCapability.StreamOnly));
        }

        foreach (EDb db in StreamOnlyDbs)
            Assert.Equal(ETransferCapability.StreamOnly, db.GetTransferCapability());

        Assert.Equal(ETransferCapability.None, EDb.ZeroMqRunAsDbFlow.GetTransferCapability());
        Assert.Equal(ETransferCapability.None, EDb.Unknown.GetTransferCapability());

        // Evaluate all 240 directed pairs (i != j) across 16 valid EDb types
        int totalDirected = ZeroCount;
        int supportedCount = ZeroCount;
        int conditionalCount = ZeroCount;
        int unsupportedSourceCount = ZeroCount;
        int unsupportedTargetCount = ZeroCount;

        for (int i = FirstIndex; i < All16ValidDbs.Length; i++)
        {
            for (int j = FirstIndex; j < All16ValidDbs.Length; j++)
            {
                if (i == j)
                    continue;

                EDb src = All16ValidDbs[i];
                EDb dst = All16ValidDbs[j];
                EDbTransferCompatibility compat = src.CheckTransferCompatibility(dst);
                totalDirected++;

                switch (compat)
                {
                    case EDbTransferCompatibility.Supported:
                        supportedCount++;
                        Assert.Contains(src, SchemaDbs);
                        Assert.Contains(dst, SchemaDbs);
                        break;
                    case EDbTransferCompatibility.ConditionalWithFlatten:
                        conditionalCount++;
                        Assert.True(SchemalessDbs.Contains(src) || SchemalessDbs.Contains(dst));
                        break;
                    case EDbTransferCompatibility.UnsupportedSource:
                        unsupportedSourceCount++;
                        Assert.Contains(src, StreamOnlyDbs);
                        break;
                    case EDbTransferCompatibility.UnsupportedTarget:
                        unsupportedTargetCount++;
                        Assert.Contains(src, All14TransferableDbs);
                        Assert.Contains(dst, StreamOnlyDbs);
                        break;
                    default:
                        Assert.Fail($"Unexpected compatibility value {compat} for {src} -> {dst}.");
                        break;
                }
            }
        }

        int compatibleTotal = supportedCount + conditionalCount;
        int incompatibleTotal = unsupportedSourceCount + unsupportedTargetCount;

        Assert.Equal(ExpectedDirectedPairCount, totalDirected);
        Assert.Equal(ExpectedCompatiblePairCount, compatibleTotal);
        Assert.Equal(ExpectedPureSupportedPairCount, supportedCount);
        Assert.Equal(ExpectedConditionalFlattenPairCount, conditionalCount);
        Assert.Equal(ExpectedIncompatiblePairCount, incompatibleTotal);
        Assert.Equal(ExpectedUnsupportedSourcePairCount, unsupportedSourceCount);
        Assert.Equal(ExpectedUnsupportedTargetPairCount, unsupportedTargetCount);

        // Verify ZeroMqRunAsDbFlow & Unknown compatibility behavior
        EDb[] unsupportedNonValid = [EDb.ZeroMqRunAsDbFlow, EDb.Unknown];
        foreach (EDb nonValid in unsupportedNonValid)
        {
            foreach (EDb target in All16ValidDbs)
                Assert.Equal(EDbTransferCompatibility.UnsupportedSource, nonValid.CheckTransferCompatibility(target));

            foreach (EDb transferable in All14TransferableDbs)
                Assert.Equal(EDbTransferCompatibility.UnsupportedTarget, transferable.CheckTransferCompatibility(nonValid));

            foreach (EDb streamOnly in StreamOnlyDbs)
                Assert.Equal(EDbTransferCompatibility.UnsupportedSource, streamOnly.CheckTransferCompatibility(nonValid));

            Assert.Equal(EDbTransferCompatibility.UnsupportedSource, nonValid.CheckTransferCompatibility(EDb.ZeroMqRunAsDbFlow));
            Assert.Equal(EDbTransferCompatibility.UnsupportedSource, nonValid.CheckTransferCompatibility(EDb.Unknown));
        }

        output.WriteLine(
            $"[PASS] 16x16 Compatibility Matrix: {totalDirected} directed pairs -> {compatibleTotal} compatible ({supportedCount} Supported + {conditionalCount} ConditionalWithFlatten), {incompatibleTotal} incompatible ({unsupportedSourceCount} UnsupportedSource + {unsupportedTargetCount} UnsupportedTarget).");
    }

    #endregion

    #region (b) All-14-Engine Dialect, DDL, Upsert, Flatten & Anti-Injection Tests

    [Fact]
    public async Task All14Engines_DialectReadDdlUpsertFlattenAndAntiInjection_ShouldBehaveAccurately()
    {
        var schema = new List<DataTransferColumnSchema>
        {
            new("id", typeof(int), IsNullable: false, IsPrimaryKey: true),
            new("user_name", typeof(string), IsNullable: false),
            new("score", typeof(double), IsNullable: false),
            new("is_active", typeof(bool), IsNullable: false),
            new("ext_guid", typeof(Guid), IsNullable: false),
            new("created_utc", typeof(DateTime), IsNullable: false),
            new("note", typeof(string), IsNullable: true)
        };

        var nestedDto = new TransferNestedPayloadDto
        {
            DeviceId = "ECG-UNIT-09",
            FirmwareMajor = SampleFirmwareMajor,
            Sensors = ["ecg", "spo2", "temp"]
        };

        var sampleRows = new List<INpOnRowWrapper>
        {
            CreateInMemoryRow(new Dictionary<string, object?>
            {
                ["id"] = SampleRowIdOne,
                ["user_name"] = "alice",
                ["score"] = SampleScoreOne,
                ["meta_payload"] = nestedDto
            }),
            CreateInMemoryRow(new Dictionary<string, object?>
            {
                ["id"] = SampleRowIdTwo,
                ["user_name"] = "bob",
                ["score"] = SampleScoreTwo,
                ["meta_payload"] = new Dictionary<string, object?> { ["region"] = "vn-hcm", ["tags"] = new[] { "vip", "icu" } }
            })
        };

        var mergeOptions = new DataTransferOptions
        {
            SourceTable = "src_metrics",
            TargetTable = "dst_metrics",
            SortColumn = "id",
            PrimaryKeyColumns = ["id"],
            Action = ERepositoryAction.Merge,
            FlattenNestedObjects = true
        };

        var addOptions = new DataTransferOptions
        {
            SourceTable = "src_metrics",
            TargetTable = "dst_metrics",
            SortColumn = "id",
            PrimaryKeyColumns = ["id"],
            Action = ERepositoryAction.Add,
            FlattenNestedObjects = true
        };

        foreach (EDb engine in All14TransferableDbs)
        {
            // 1. Read page commands (first page with sort, cursor page with sort, offset page without sort)
            var (firstPageSql, firstPageParams) = UniversalDataTransferDialect.BuildReadPageCommand(
                engine, "src_metrics", "id", lastCursor: null, SamplePageSize, ZeroCount);
            var (nextPageSql, nextPageParams) = UniversalDataTransferDialect.BuildReadPageCommand(
                engine, "src_metrics", "id", lastCursor: SampleCursorId, SamplePageSize, ZeroCount);
            var (offsetSql, _) = UniversalDataTransferDialect.BuildReadPageCommand(
                engine, "src_metrics", safeSortColumn: null, lastCursor: null, SamplePageSize, SampleOffset);

            Assert.False(string.IsNullOrWhiteSpace(firstPageSql));
            Assert.False(string.IsNullOrWhiteSpace(nextPageSql));
            Assert.False(string.IsNullOrWhiteSpace(offsetSql));

            switch (engine)
            {
                case EDb.Postgres:
                case EDb.YugaBytePg:
                case EDb.Sqlite:
                    Assert.Contains("LIMIT @pageSize", firstPageSql);
                    Assert.Contains("WHERE \"id\" > @lastId", nextPageSql);
                    Assert.Contains("OFFSET @offset", offsetSql);
                    Assert.Contains(nextPageParams, p => p.ParamName == "lastId");
                    break;
                case EDb.DuckDb:
                    Assert.Contains("LIMIT $pageSize", firstPageSql);
                    Assert.Contains("WHERE \"id\" > $lastId", nextPageSql);
                    Assert.Contains("OFFSET $offset", offsetSql);
                    break;
                case EDb.Mssql:
                    Assert.Contains("SELECT TOP (@pageSize)", firstPageSql);
                    Assert.Contains("WHERE [id] > @lastId", nextPageSql);
                    Assert.Contains("FETCH NEXT @pageSize ROWS ONLY", offsetSql);
                    break;
                case EDb.MySql:
                    Assert.Contains("ORDER BY `id` ASC LIMIT @pageSize", firstPageSql);
                    Assert.Contains("WHERE `id` > @lastId", nextPageSql);
                    break;
                case EDb.ClickHouse:
                    Assert.Contains($"LIMIT {SamplePageSize}", firstPageSql);
                    Assert.Contains("{lastId:Int32}", nextPageSql);
                    break;
                case EDb.Cassandra:
                case EDb.ScyllaDb:
                    Assert.Contains($"LIMIT {SamplePageSize}", firstPageSql);
                    Assert.Contains("WHERE token(id) > token(?)", nextPageSql);
                    Assert.Single(nextPageParams);
                    break;
                case EDb.MongoDb:
                    Assert.Contains("\"operation\":\"find\"", firstPageSql);
                    Assert.Contains("\"$gt\":42", nextPageSql);
                    break;
                case EDb.ElasticSearch:
                    Assert.Contains("\"operation\":\"search\"", firstPageSql);
                    Assert.Contains("\"range\"", nextPageSql);
                    break;
                case EDb.Redis:
                    Assert.Contains("\"operation\":\"SCAN_HASH\"", firstPageSql);
                    Assert.Contains("\"cursor\":42", nextPageSql);
                    break;
                case EDb.Neo4J:
                    Assert.Contains("MATCH (n:src_metrics)", firstPageSql);
                    Assert.Contains("WHERE n.id > $lastId", nextPageSql);
                    Assert.Contains("SKIP $offset LIMIT $pageSize", offsetSql);
                    break;
                case EDb.MinIo:
                    Assert.Contains("\"operation\":\"READ_NDJSON\"", firstPageSql);
                    Assert.Contains("\"cursor\":42", nextPageSql);
                    Assert.Contains($"\"offset\":{SampleOffset}", offsetSql);
                    break;
            }

            // 2. DDL generation
            string? ddl = UniversalDataTransferDialect.BuildCreateTableDdl(engine, "dst_metrics", schema);
            if (SchemalessDbs.Contains(engine))
            {
                Assert.Null(ddl);
            }
            else
            {
                Assert.NotNull(ddl);
                Assert.Contains("CREATE TABLE", ddl);
                Assert.Contains("dst_metrics", ddl);
                if (engine == EDb.ClickHouse)
                    Assert.Contains("ORDER BY (id)", ddl);
                else
                    Assert.Contains("PRIMARY KEY", ddl);
            }

            // 3. Write batch commands (Merge + Add)
            var mergeCmds = UniversalDataTransferDialect.BuildWriteBatchCommands(engine, "dst_metrics", sampleRows, mergeOptions);
            var addCmds = UniversalDataTransferDialect.BuildWriteBatchCommands(engine, "dst_metrics", sampleRows, addOptions);
            Assert.NotEmpty(mergeCmds);
            Assert.NotEmpty(addCmds);

            string mergeCmdText = mergeCmds[FirstIndex].CommandText;
            string addCmdText = addCmds[FirstIndex].CommandText;

            switch (engine)
            {
                case EDb.Postgres:
                case EDb.YugaBytePg:
                case EDb.Sqlite:
                    Assert.Contains("ON CONFLICT (\"id\") DO UPDATE SET", mergeCmdText);
                    Assert.DoesNotContain("ON CONFLICT", addCmdText);
                    break;
                case EDb.DuckDb:
                    Assert.StartsWith("INSERT OR REPLACE INTO", mergeCmdText);
                    Assert.Contains("$p0", mergeCmdText);
                    Assert.StartsWith("INSERT INTO", addCmdText);
                    break;
                case EDb.Mssql:
                    Assert.Contains("MERGE INTO [dst_metrics]", mergeCmdText);
                    Assert.Contains("WHEN MATCHED THEN UPDATE SET", mergeCmdText);
                    Assert.StartsWith("INSERT INTO [dst_metrics]", addCmdText);
                    break;
                case EDb.MySql:
                    Assert.Contains("ON DUPLICATE KEY UPDATE", mergeCmdText);
                    Assert.DoesNotContain("ON DUPLICATE KEY UPDATE", addCmdText);
                    break;
                case EDb.ClickHouse:
                    Assert.Contains("INSERT INTO dst_metrics", mergeCmdText);
                    Assert.Contains("{p0:Int32}", mergeCmdText);
                    break;
                case EDb.Cassandra:
                case EDb.ScyllaDb:
                    Assert.Equal(sampleRows.Count, mergeCmds.Count);
                    Assert.Contains("VALUES (?, ?, ?, ?)", mergeCmdText);
                    break;
                case EDb.MongoDb:
                    Assert.Contains("\"operation\":\"bulkUpsert\"", mergeCmdText);
                    Assert.Contains("\"operation\":\"insertMany\"", addCmdText);
                    break;
                case EDb.ElasticSearch:
                    Assert.Contains("\"_index\":\"dst_metrics\"", mergeCmdText);
                    Assert.Contains("\"_id\":\"1\"", mergeCmdText);
                    break;
                case EDb.Redis:
                    Assert.Contains("\"operation\":\"HSET_BATCH\"", mergeCmdText);
                    Assert.Contains("HSET dst_metrics:1", mergeCmdText);
                    break;
                case EDb.Neo4J:
                    Assert.Contains("UNWIND $rows AS row MERGE (n:dst_metrics", mergeCmdText);
                    Assert.Contains("UNWIND $rows AS row CREATE (n:dst_metrics)", addCmdText);
                    break;
                case EDb.MinIo:
                    string[] ndjsonLines = mergeCmdText.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                    Assert.Equal(sampleRows.Count, ndjsonLines.Length);
                    break;
            }
        }

        // Stream-only engines must reject tabular read/write dialect commands
        foreach (EDb streamDb in StreamOnlyDbs)
        {
            Assert.Throws<NotSupportedException>(() =>
                UniversalDataTransferDialect.BuildReadPageCommand(streamDb, "topic_a", "id", null, SamplePageSize, ZeroCount));
            Assert.Throws<NotSupportedException>(() =>
                UniversalDataTransferDialect.BuildWriteBatchCommands(streamDb, "topic_a", sampleRows, mergeOptions));
        }

        // 4. ColumnMappings & FlattenNestedObjects = true
        var mappedOptions = new DataTransferOptions
        {
            SourceTable = "src_metrics",
            TargetTable = "dst_metrics_mapped",
            PrimaryKeyColumns = ["id"],
            ColumnMappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["user_name"] = "account_name",
                ["meta_payload"] = "meta_json"
            },
            Action = ERepositoryAction.Merge,
            FlattenNestedObjects = true
        };

        var pgMappedCmds = UniversalDataTransferDialect.BuildWriteBatchCommands(
            EDb.Postgres, "dst_metrics_mapped", sampleRows, mappedOptions);
        Assert.Single(pgMappedCmds);
        string mappedSql = pgMappedCmds[FirstIndex].CommandText;
        var mappedParams = pgMappedCmds[FirstIndex].Parameters;

        Assert.Contains("\"account_name\"", mappedSql);
        Assert.Contains("\"meta_json\"", mappedSql);
        Assert.DoesNotContain("\"user_name\"", mappedSql);
        Assert.DoesNotContain("\"meta_payload\"", mappedSql);

        // Verify nested DTO and nested dictionary were flattened to valid compact JSON strings
        var flattenedStrings = mappedParams
            .Select(p => p.ParamValue as string)
            .Where(s => !string.IsNullOrEmpty(s) && s.StartsWith('{'))
            .ToList();
        Assert.Equal(sampleRows.Count, flattenedStrings.Count);

        using (JsonDocument doc1 = JsonDocument.Parse(flattenedStrings[FirstIndex]!))
        {
            Assert.Equal("ECG-UNIT-09", doc1.RootElement.GetProperty("DeviceId").GetString());
            Assert.Equal(SampleFirmwareMajor, doc1.RootElement.GetProperty("FirmwareMajor").GetInt32());
        }

        using (JsonDocument doc2 = JsonDocument.Parse(flattenedStrings[SecondIndex]!))
        {
            Assert.Equal("vn-hcm", doc2.RootElement.GetProperty("region").GetString());
        }

        // 5. Anti-Injection validation across all dialect & orchestrator entry points
        string[] maliciousIdentifiers =
        [
            "users; DROP TABLE users; --",
            "id' OR '1'='1",
            "bad table name",
            "tbl$(rm -rf /)",
            ""
        ];

        var orchestrator = new UniversalDataTransferOrchestrator();
        var dummySrc = new InMemoryTransferEndpointWrapper(EDb.Postgres, sampleRows);
        var dummyDst = new InMemoryTransferEndpointWrapper(EDb.Sqlite, []);

        foreach (string badId in maliciousIdentifiers)
        {
            Assert.Throws<ArgumentException>(() =>
                UniversalDataTransferDialect.BuildReadPageCommand(EDb.Postgres, badId, "id", null, SamplePageSize, ZeroCount));

            if (!string.IsNullOrWhiteSpace(badId))
            {
                Assert.Throws<ArgumentException>(() =>
                    UniversalDataTransferDialect.BuildReadPageCommand(EDb.Postgres, "safe_table", badId, null, SamplePageSize, ZeroCount));
            }

            Assert.Throws<ArgumentException>(() =>
                UniversalDataTransferDialect.BuildCreateTableDdl(EDb.Postgres, badId, schema));

            Assert.Throws<ArgumentException>(() =>
                UniversalDataTransferDialect.BuildCreateTableDdl(
                    EDb.Postgres,
                    "safe_table",
                    [new DataTransferColumnSchema(badId, typeof(string))]));

            Assert.Throws<ArgumentException>(() =>
                UniversalDataTransferDialect.BuildWriteBatchCommands(EDb.Postgres, badId, sampleRows, mergeOptions));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                orchestrator.TransferAsync(dummySrc, dummyDst, new DataTransferOptions
                {
                    SourceTable = badId,
                    TargetTable = "safe_target"
                }));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                orchestrator.TransferAsync(dummySrc, dummyDst, new DataTransferOptions
                {
                    SourceTable = "safe_source",
                    TargetTable = badId
                }));
        }

        output.WriteLine(
            $"[PASS] All {All14TransferableDbs.Length} transferable engines verified for ReadPage, DDL ({SchemaDbs.Length} schema + {SchemalessDbs.Length} schemaless), Merge/Add WriteBatch, ColumnMappings, FlattenNestedObjects, and Anti-Injection.");
    }

    #endregion

    #region (c) REAL Live Cross-Engine Data Transfer #1: SQLite (WAL) -> DuckDB

    [Fact]
    [Trait("Category", "IntegrationInProc")]
    public async Task LiveTransfer_SqliteWalToDuckDb_MultiTypePaginationAndIdempotentMerge_ShouldMatchEveryRow()
    {
        string tempSqlitePath = Path.Combine(Path.GetTempPath(), $"npon_xfer_src_{Guid.CreateVersion7():N}.db");
        string tempDuckDbPath = Path.Combine(Path.GetTempPath(), $"npon_xfer_dst_{Guid.CreateVersion7():N}.duckdb");

        try
        {
            var sqliteOpt = new SqliteConnectOptions()
                .SetJournalMode(ESqliteJournalMode.Wal)
                .SetSynchronousMode(ESqliteSynchronousMode.Normal)
                .SetBusyTimeoutMs(SqliteBusyTimeoutMs)
                .SetForeignKeys(true)
                .SetCacheSizeKb(SqliteCacheSizeKb);
            sqliteOpt.SetConnectionString($"Data Source={tempSqlitePath};Pooling=False;");

            var duckOpt = new DuckDbConnectOptions();
            duckOpt.SetConnectionString($"DataSource={tempDuckDbPath}");

            var sqlitePool = new ObjectPoolStore();
            var duckPool = new ObjectPoolStore();
            var sqliteFactory = new RealSqliteDriverFactory(sqliteOpt, LivePoolSize, sqlitePool);
            var duckFactory = new RealDuckDbDriverFactory(duckOpt, LivePoolSize, duckPool);
            var sqliteWrapper = new TestFactoryWrapper(sqliteFactory);
            var duckWrapper = new TestFactoryWrapper(duckFactory);

            // Create and seed 10 multi-type rows in SQLite WAL
            const string createSqliteSql = """
                CREATE TABLE transfer_records (
                    id INTEGER PRIMARY KEY,
                    big_val INTEGER NOT NULL,
                    score REAL NOT NULL,
                    is_active INTEGER NOT NULL,
                    label TEXT NOT NULL,
                    ext_guid TEXT NOT NULL,
                    created_utc TEXT NOT NULL,
                    note TEXT NULL,
                    opt_code INTEGER NULL
                );
                """;
            var createRes = await sqliteWrapper.ExecuteAsync(createSqliteSql, []);
            Assert.NotNull(createRes);
            Assert.True(createRes!.Status);

            var expectedRows = BuildExpectedMultiTypeRows(LiveInitialRowCount);
            foreach (var row in expectedRows)
                await InsertSqliteMultiTypeRowAsync(sqliteWrapper, "transfer_records", row);

            // Transfer SQLite WAL -> DuckDB (PageSize = 3 => 4 batches: 3 + 3 + 3 + 1)
            var orchestrator = new UniversalDataTransferOrchestrator();
            var transferOptions = new DataTransferOptions
            {
                SourceTable = "transfer_records",
                TargetTable = "transfer_records_duck",
                SortColumn = "id",
                PrimaryKeyColumns = ["id"],
                PageSize = LiveTransferPageSize,
                Action = ERepositoryAction.Merge,
                AutoCreateTargetSchema = true
            };

            DataTransferReport report = await orchestrator.TransferAsync(sqliteWrapper, duckWrapper, transferOptions);
            Assert.True(report.IsSuccess, $"SQLite -> DuckDB transfer failed: {report.ErrorMessage}");
            Assert.False(report.IsSkipped);
            Assert.Equal(EDbTransferCompatibility.Supported, report.Compatibility);
            Assert.Equal(LiveInitialRowCount, report.TotalRowsRead);
            Assert.Equal(LiveInitialRowCount, report.TotalRowsWritten);
            Assert.Equal(LiveExpectedInitialBatches, report.TotalBatches);

            // Query DuckDB back via Dynamic IL Emit QueryAsync<T> and verify EVERY row
            var duckRows = await duckWrapper.QueryAsync<TransferMultiTypeRModel>(
                "SELECT id, big_val, score, is_active, label, ext_guid, created_utc, note, opt_code FROM \"transfer_records_duck\" ORDER BY id ASC;");
            Assert.Equal(LiveInitialRowCount, duckRows.Count);
            AssertMultiTypeRowsEqual(expectedRows, duckRows);

            // Mutate row 5 and insert row 11 in SQLite, then re-run idempotent Merge
            var mutatedRow = expectedRows.Single(r => r.Id == LiveMutatedRowId);
            mutatedRow.Score = MutatedScore;
            mutatedRow.IsActive = !mutatedRow.IsActive;
            mutatedRow.Label = "Mutated-Device-05";
            mutatedRow.Note = "Updated-Note-05";
            mutatedRow.OptCode = MutatedOptCode;

            var updateRes = await sqliteWrapper.ExecuteAsync(
                "UPDATE transfer_records SET score = @score, is_active = @active, label = @label, note = @note, opt_code = @optCode WHERE id = @id;",
                [
                    new NpOnDbCommandParam("score", mutatedRow.Score),
                    new NpOnDbCommandParam("active", mutatedRow.IsActive ? SingleCount : ZeroCount),
                    new NpOnDbCommandParam("label", mutatedRow.Label),
                    new NpOnDbCommandParam("note", mutatedRow.Note),
                    new NpOnDbCommandParam("optCode", mutatedRow.OptCode),
                    new NpOnDbCommandParam("id", mutatedRow.Id)
                ]);
            Assert.NotNull(updateRes);
            Assert.True(updateRes!.Status);

            var insertedRow = new TransferMultiTypeRModel
            {
                Id = LiveInsertedRowId,
                BigVal = BaseBigVal + LiveInsertedRowId,
                Score = ScoreIncrement * LiveInsertedRowId,
                IsActive = true,
                Label = "Inserted-Device-11",
                ExtGuid = Guid.CreateVersion7(),
                CreatedUtc = new DateTime(BaseYear, BaseMonth, BaseDay, BaseHour, BaseMinute, LiveInsertedRowId, DateTimeKind.Utc),
                Note = "Newly-Added-Row",
                OptCode = InsertedOptCode
            };
            await InsertSqliteMultiTypeRowAsync(sqliteWrapper, "transfer_records", insertedRow);
            expectedRows.Add(insertedRow);

            DataTransferReport mergeReport = await orchestrator.TransferAsync(sqliteWrapper, duckWrapper, transferOptions);
            Assert.True(mergeReport.IsSuccess, $"SQLite -> DuckDB Merge re-run failed: {mergeReport.ErrorMessage}");
            Assert.Equal(LiveExpectedUpsertedRowCount, mergeReport.TotalRowsRead);
            Assert.Equal(LiveExpectedUpsertedRowCount, mergeReport.TotalRowsWritten);
            Assert.Equal(LiveExpectedUpsertedBatches, mergeReport.TotalBatches);

            var mergedDuckRows = await duckWrapper.QueryAsync<TransferMultiTypeRModel>(
                "SELECT id, big_val, score, is_active, label, ext_guid, created_utc, note, opt_code FROM \"transfer_records_duck\" ORDER BY id ASC;");
            Assert.Equal(LiveExpectedUpsertedRowCount, mergedDuckRows.Count);
            AssertMultiTypeRowsEqual(expectedRows, mergedDuckRows);

            output.WriteLine(
                $"[PASS] Live SQLite WAL -> DuckDB: initial {report.TotalRowsWritten} rows/{report.TotalBatches} batches ({report.Elapsed.TotalMilliseconds:F1}ms), idempotent Merge -> {mergedDuckRows.Count} rows (0 duplicates, {mergeReport.Elapsed.TotalMilliseconds:F1}ms).");

            await sqliteFactory.Reset();
            await duckFactory.Reset();
        }
        finally
        {
            TryDeleteFile(tempSqlitePath);
            TryDeleteFile($"{tempSqlitePath}-wal");
            TryDeleteFile($"{tempSqlitePath}-shm");
            TryDeleteFile(tempDuckDbPath);
            TryDeleteFile($"{tempDuckDbPath}.wal");
        }
    }

    #endregion

    #region (d) REAL Live Cross-Engine Data Transfer #2: DuckDB -> SQLite (WAL)

    [Fact]
    [Trait("Category", "IntegrationInProc")]
    public async Task LiveTransfer_DuckDbToSqliteWal_ReverseRoundTrip_ShouldPreserveAllRowsAndValues()
    {
        string tempDuckDbPath = Path.Combine(Path.GetTempPath(), $"npon_xfer_rev_src_{Guid.CreateVersion7():N}.duckdb");
        string tempSqlitePath = Path.Combine(Path.GetTempPath(), $"npon_xfer_rev_dst_{Guid.CreateVersion7():N}.db");

        try
        {
            var duckOpt = new DuckDbConnectOptions();
            duckOpt.SetConnectionString($"DataSource={tempDuckDbPath}");

            var sqliteOpt = new SqliteConnectOptions()
                .SetJournalMode(ESqliteJournalMode.Wal)
                .SetSynchronousMode(ESqliteSynchronousMode.Normal)
                .SetBusyTimeoutMs(SqliteBusyTimeoutMs)
                .SetForeignKeys(true)
                .SetCacheSizeKb(SqliteCacheSizeKb);
            sqliteOpt.SetConnectionString($"Data Source={tempSqlitePath};Pooling=False;");

            var duckPool = new ObjectPoolStore();
            var sqlitePool = new ObjectPoolStore();
            var duckFactory = new RealDuckDbDriverFactory(duckOpt, LivePoolSize, duckPool);
            var sqliteFactory = new RealSqliteDriverFactory(sqliteOpt, LivePoolSize, sqlitePool);
            var duckWrapper = new TestFactoryWrapper(duckFactory);
            var sqliteWrapper = new TestFactoryWrapper(sqliteFactory);

            // Create and populate native DuckDB table with 10 multi-type rows
            const string createDuckSql = """
                CREATE TABLE olap_source (
                    id INTEGER PRIMARY KEY,
                    big_val BIGINT NOT NULL,
                    score DOUBLE NOT NULL,
                    is_active BOOLEAN NOT NULL,
                    label VARCHAR NOT NULL,
                    ext_guid UUID NOT NULL,
                    created_utc TIMESTAMP NOT NULL,
                    note VARCHAR,
                    opt_code INTEGER
                );
                """;
            var createRes = await duckWrapper.ExecuteAsync(createDuckSql, []);
            Assert.NotNull(createRes);
            Assert.True(createRes!.Status);

            var expectedRows = BuildExpectedMultiTypeRows(LiveInitialRowCount);
            foreach (var row in expectedRows)
            {
                var insRes = await duckWrapper.ExecuteAsync(
                    "INSERT INTO olap_source (id, big_val, score, is_active, label, ext_guid, created_utc, note, opt_code) VALUES ($id, $big, $score, $active, $label, $guid, $ts, $note, $opt);",
                    [
                        new NpOnDbCommandParam("id", row.Id),
                        new NpOnDbCommandParam("big", row.BigVal),
                        new NpOnDbCommandParam("score", row.Score),
                        new NpOnDbCommandParam("active", row.IsActive),
                        new NpOnDbCommandParam("label", row.Label),
                        new NpOnDbCommandParam("guid", row.ExtGuid),
                        new NpOnDbCommandParam("ts", row.CreatedUtc),
                        new NpOnDbCommandParam("note", row.Note),
                        new NpOnDbCommandParam("opt", row.OptCode)
                    ]);
                Assert.NotNull(insRes);
                Assert.True(insRes!.Status);
            }

            // Reverse transfer DuckDB -> SQLite WAL with AutoCreateTargetSchema = true
            var orchestrator = new UniversalDataTransferOrchestrator();
            var options = new DataTransferOptions
            {
                SourceTable = "olap_source",
                TargetTable = "edge_target_sqlite",
                SortColumn = "id",
                PrimaryKeyColumns = ["id"],
                PageSize = LiveTransferPageSize,
                Action = ERepositoryAction.Merge,
                AutoCreateTargetSchema = true
            };

            DataTransferReport report = await orchestrator.TransferAsync(duckWrapper, sqliteWrapper, options);
            Assert.True(report.IsSuccess, $"DuckDB -> SQLite WAL transfer failed: {report.ErrorMessage}");
            Assert.False(report.IsSkipped);
            Assert.Equal(EDbTransferCompatibility.Supported, report.Compatibility);
            Assert.Equal(LiveInitialRowCount, report.TotalRowsRead);
            Assert.Equal(LiveInitialRowCount, report.TotalRowsWritten);
            Assert.Equal(LiveExpectedInitialBatches, report.TotalBatches);

            // Query SQLite back via Dynamic IL Emit QueryAsync<T>
            var sqliteRows = await sqliteWrapper.QueryAsync<TransferMultiTypeRModel>(
                "SELECT id, big_val, score, is_active, label, ext_guid, created_utc, note, opt_code FROM \"edge_target_sqlite\" ORDER BY id ASC;");
            Assert.Equal(LiveInitialRowCount, sqliteRows.Count);
            AssertMultiTypeRowsEqual(expectedRows, sqliteRows);

            // Re-run Merge to verify idempotency on SQLite ON CONFLICT DO UPDATE
            DataTransferReport rerunReport = await orchestrator.TransferAsync(duckWrapper, sqliteWrapper, options);
            Assert.True(rerunReport.IsSuccess, $"DuckDB -> SQLite WAL Merge re-run failed: {rerunReport.ErrorMessage}");
            var rerunRows = await sqliteWrapper.QueryAsync<TransferMultiTypeRModel>(
                "SELECT id, big_val, score, is_active, label, ext_guid, created_utc, note, opt_code FROM \"edge_target_sqlite\" ORDER BY id ASC;");
            Assert.Equal(LiveInitialRowCount, rerunRows.Count);
            AssertMultiTypeRowsEqual(expectedRows, rerunRows);

            output.WriteLine(
                $"[PASS] Live DuckDB -> SQLite WAL reverse round-trip: {report.TotalRowsWritten} rows/{report.TotalBatches} batches ({report.Elapsed.TotalMilliseconds:F1}ms), idempotent re-run verified.");

            await duckFactory.Reset();
            await sqliteFactory.Reset();
        }
        finally
        {
            TryDeleteFile(tempDuckDbPath);
            TryDeleteFile($"{tempDuckDbPath}.wal");
            TryDeleteFile(tempSqlitePath);
            TryDeleteFile($"{tempSqlitePath}-wal");
            TryDeleteFile($"{tempSqlitePath}-shm");
        }
    }

    #endregion

    #region (e) REAL Live 3-Hop Cross-Engine Transfer #3: PostgreSQL -> SQLite (WAL) -> DuckDB

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationPostgres")]
    public async Task LiveTransfer_ThreeHop_PostgresToSqliteWalToDuckDb_AccSrvAccount_ShouldMatchAllHops()
    {
        string tempSqlitePath = Path.Combine(Path.GetTempPath(), $"npon_3hop_mid_{Guid.CreateVersion7():N}.db");
        string tempDuckDbPath = Path.Combine(Path.GetTempPath(), $"npon_3hop_dst_{Guid.CreateVersion7():N}.duckdb");

        try
        {
            var pgPool = new ObjectPoolStore();
            var pgWrapper = new PostgresFactoryWrapper(
                LocalPostgresAccountConnStr,
                poolStore: pgPool,
                connectionNumber: LivePoolSize,
                isUseCaching: false);

            var sqliteOpt = new SqliteConnectOptions()
                .SetJournalMode(ESqliteJournalMode.Wal)
                .SetSynchronousMode(ESqliteSynchronousMode.Normal)
                .SetBusyTimeoutMs(SqliteBusyTimeoutMs)
                .SetForeignKeys(true)
                .SetCacheSizeKb(SqliteCacheSizeKb);
            sqliteOpt.SetConnectionString($"Data Source={tempSqlitePath};Pooling=False;");
            var sqlitePool = new ObjectPoolStore();
            var sqliteFactory = new RealSqliteDriverFactory(sqliteOpt, LivePoolSize, sqlitePool);
            var sqliteWrapper = new TestFactoryWrapper(sqliteFactory);

            var duckOpt = new DuckDbConnectOptions();
            duckOpt.SetConnectionString($"DataSource={tempDuckDbPath}");
            var duckPool = new ObjectPoolStore();
            var duckFactory = new RealDuckDbDriverFactory(duckOpt, LivePoolSize, duckPool);
            var duckWrapper = new TestFactoryWrapper(duckFactory);

            // Ground truth directly from live PostgreSQL
            var pgRows = await pgWrapper.QueryAsync<AccSrvAccountTransferRModel>(
                $"SELECT id, username, password, full_name, phone_number, created_at, updated_at, avatar_url, permission, email, status FROM \"acc_srv_account\" ORDER BY \"id\" ASC LIMIT {PostgresMaxRows};");
            Assert.NotEmpty(pgRows);

            var orchestrator = new UniversalDataTransferOrchestrator();

            // Hop 1: Live PostgreSQL -> Temp SQLite WAL
            DataTransferReport hop1 = await orchestrator.TransferAsync(
                pgWrapper,
                sqliteWrapper,
                new DataTransferOptions
                {
                    SourceTable = "acc_srv_account",
                    TargetTable = "acc_srv_account_sqlite",
                    SortColumn = "id",
                    PrimaryKeyColumns = ["id"],
                    PageSize = PostgresTransferPageSize,
                    MaxRows = PostgresMaxRows,
                    Action = ERepositoryAction.Merge,
                    AutoCreateTargetSchema = true
                });

            Assert.True(hop1.IsSuccess, $"Hop 1 (Postgres -> SQLite) failed: {hop1.ErrorMessage}");
            Assert.False(hop1.IsSkipped);
            Assert.Equal(EDbTransferCompatibility.Supported, hop1.Compatibility);
            Assert.True(hop1.TotalRowsWritten > ZeroCount);
            Assert.Equal(pgRows.Count, hop1.TotalRowsWritten);

            // Hop 2: Temp SQLite WAL -> Temp DuckDB
            DataTransferReport hop2 = await orchestrator.TransferAsync(
                sqliteWrapper,
                duckWrapper,
                new DataTransferOptions
                {
                    SourceTable = "acc_srv_account_sqlite",
                    TargetTable = "acc_srv_account_duck",
                    SortColumn = "id",
                    PrimaryKeyColumns = ["id"],
                    PageSize = PostgresTransferPageSize,
                    Action = ERepositoryAction.Merge,
                    AutoCreateTargetSchema = true
                });

            Assert.True(hop2.IsSuccess, $"Hop 2 (SQLite -> DuckDB) failed: {hop2.ErrorMessage}");
            Assert.False(hop2.IsSkipped);
            Assert.Equal(EDbTransferCompatibility.Supported, hop2.Compatibility);
            Assert.Equal(hop1.TotalRowsWritten, hop2.TotalRowsWritten);

            // Verify identical row counts & values across Postgres, SQLite, and DuckDB via Dynamic IL Emit
            var sqliteRows = await sqliteWrapper.QueryAsync<AccSrvAccountTransferRModel>(
                "SELECT id, username, password, full_name, phone_number, created_at, updated_at, avatar_url, permission, email, status FROM \"acc_srv_account_sqlite\" ORDER BY \"id\" ASC;");
            var duckRows = await duckWrapper.QueryAsync<AccSrvAccountTransferRModel>(
                "SELECT id, username, password, full_name, phone_number, created_at, updated_at, avatar_url, permission, email, status FROM \"acc_srv_account_duck\" ORDER BY \"id\" ASC;");

            Assert.Equal(pgRows.Count, sqliteRows.Count);
            Assert.Equal(pgRows.Count, duckRows.Count);

            var pgById = pgRows.ToDictionary(r => r.Id);
            var sqliteById = sqliteRows.ToDictionary(r => r.Id);
            var duckById = duckRows.ToDictionary(r => r.Id);

            foreach (var (id, pgRow) in pgById)
            {
                Assert.True(sqliteById.TryGetValue(id, out var sqRow), $"Missing row {id} in SQLite.");
                Assert.True(duckById.TryGetValue(id, out var dkRow), $"Missing row {id} in DuckDB.");

                AssertAccountRowMatches(pgRow, sqRow!);
                AssertAccountRowMatches(pgRow, dkRow!);
            }

            output.WriteLine(
                $"[PASS] Live 3-Hop Postgres -> SQLite WAL -> DuckDB (`acc_srv_account`): {pgRows.Count} row(s) identical across all 3 engines | Hop1={hop1.Elapsed.TotalMilliseconds:F1}ms, Hop2={hop2.Elapsed.TotalMilliseconds:F1}ms.");

            await sqliteFactory.Reset();
            await duckFactory.Reset();
        }
        finally
        {
            TryDeleteFile(tempSqlitePath);
            TryDeleteFile($"{tempSqlitePath}-wal");
            TryDeleteFile($"{tempSqlitePath}-shm");
            TryDeleteFile(tempDuckDbPath);
            TryDeleteFile($"{tempDuckDbPath}.wal");
        }
    }

    #endregion

    #region (f) Full 16x16 Matrix Orchestration (TransferMatrixAsync)

    [Fact]
    public async Task MatrixOrchestration_All16ValidDbEndpoints_240DirectedPairs_ShouldSucceed182AndSkip58()
    {
        var sourceRows = Enumerable.Range(SingleCount, MatrixRowsPerEndpoint)
            .Select(i => CreateInMemoryRow(new Dictionary<string, object?>
            {
                ["id"] = i,
                ["name"] = $"item-{i}",
                ["score"] = i * ScoreIncrement
            }))
            .ToList();

        var endpoints = All16ValidDbs
            .Select(db => (IDbFactoryWrapper)new InMemoryTransferEndpointWrapper(db, sourceRows))
            .ToList();

        var orchestrator = new UniversalDataTransferOrchestrator();
        var sw = Stopwatch.StartNew();

        IReadOnlyList<DataTransferReport> reports = await orchestrator.TransferMatrixAsync(
            endpoints,
            (src, dst) => new DataTransferOptions
            {
                SourceTable = $"src_{src.ToString().ToLowerInvariant()}",
                TargetTable = $"dst_{dst.ToString().ToLowerInvariant()}",
                SortColumn = "id",
                PrimaryKeyColumns = ["id"],
                PageSize = MatrixPageSize,
                Action = ERepositoryAction.Merge,
                AutoCreateTargetSchema = true,
                FlattenNestedObjects = true
            });
        sw.Stop();

        Assert.Equal(ExpectedDirectedPairCount, reports.Count);

        var executedReports = reports.Where(r => !r.IsSkipped).ToList();
        var skippedReports = reports.Where(r => r.IsSkipped).ToList();

        Assert.Equal(ExpectedCompatiblePairCount, executedReports.Count);
        Assert.Equal(ExpectedIncompatiblePairCount, skippedReports.Count);

        foreach (DataTransferReport report in executedReports)
        {
            Assert.True(report.IsSuccess, $"Pair {report.SourceDb} -> {report.TargetDb} failed: {report.ErrorMessage}");
            Assert.Equal(MatrixRowsPerEndpoint, report.TotalRowsRead);
            Assert.Equal(report.TotalRowsRead, report.TotalRowsWritten);
            Assert.Equal(MatrixExpectedBatches, report.TotalBatches);
            Assert.True(
                report.Compatibility is EDbTransferCompatibility.Supported or EDbTransferCompatibility.ConditionalWithFlatten,
                $"Unexpected compatibility {report.Compatibility} for executed pair {report.SourceDb} -> {report.TargetDb}.");
        }

        foreach (DataTransferReport report in skippedReports)
        {
            Assert.True(report.IsSuccess);
            Assert.Null(report.ErrorMessage);
            Assert.False(string.IsNullOrWhiteSpace(report.SkipReason));
            Assert.Equal(ZeroCount, report.TotalRowsRead);
            Assert.Equal(ZeroCount, report.TotalRowsWritten);
            Assert.True(
                StreamOnlyDbs.Contains(report.SourceDb) || StreamOnlyDbs.Contains(report.TargetDb),
                $"Non-stream pair {report.SourceDb} -> {report.TargetDb} should not have been skipped.");
        }

        output.WriteLine(
            $"[PASS] Full 16x16 TransferMatrixAsync: {reports.Count} directed pairs -> {executedReports.Count} succeeded ({MatrixRowsPerEndpoint} rows each), {skippedReports.Count} Mqtt/Nats pairs gracefully skipped in {sw.Elapsed.TotalMilliseconds:F1}ms.");
    }

    #endregion

    #region (g) 10,000-Row Paginated Hub-and-Spoke Throughput & Zero GC Gen2 Benchmark

    [Fact]
    public async Task Benchmark_10000Rows_PaginatedHubAndSpoke_ShouldExceed10kRowsPerSecWithZeroGcGen2()
    {
        var allRows = new List<INpOnRowWrapper>(BenchmarkTotalRows);
        DateTime baseTimestamp = new(BaseYear, BaseMonth, BaseDay, BaseHour, BaseMinute, ZeroCount, DateTimeKind.Utc);
        for (int i = SingleCount; i <= BenchmarkTotalRows; i++)
        {
            allRows.Add(CreateInMemoryRow(new Dictionary<string, object?>
            {
                ["id"] = i,
                ["name"] = $"sensor_{i}",
                ["score"] = i * ScoreIncrement,
                ["active"] = (i % EvenDivisor) == ZeroCount,
                ["created_utc"] = baseTimestamp.AddSeconds(i)
            }));
        }

        var warmupSource = new InMemoryTransferEndpointWrapper(EDb.Postgres, allRows.Take(BenchmarkWarmupRows).ToList(), retainWriteCommands: false);
        var warmupTarget = new InMemoryTransferEndpointWrapper(EDb.DuckDb, [], retainWriteCommands: false);
        var orchestrator = new UniversalDataTransferOrchestrator();

        var warmupOptions = new DataTransferOptions
        {
            SourceTable = "bench_src",
            TargetTable = "bench_dst",
            SortColumn = "id",
            PrimaryKeyColumns = ["id"],
            PageSize = BenchmarkPageSize,
            Action = ERepositoryAction.Merge,
            AutoCreateTargetSchema = true
        };

        // Warmup JIT, Regex/Validator, and static caches before GC measurement
        DataTransferReport warmupReport = await orchestrator.TransferAsync(warmupSource, warmupTarget, warmupOptions);
        Assert.True(warmupReport.IsSuccess, $"Warmup failed: {warmupReport.ErrorMessage}");
        Assert.Equal(BenchmarkWarmupRows, warmupReport.TotalRowsWritten);

        var benchSource = new InMemoryTransferEndpointWrapper(EDb.Postgres, allRows, retainWriteCommands: false);
        var benchTarget = new InMemoryTransferEndpointWrapper(EDb.DuckDb, [], retainWriteCommands: false);

        var benchOptions = new DataTransferOptions
        {
            SourceTable = "bench_src",
            TargetTable = "bench_dst",
            SortColumn = "id",
            PrimaryKeyColumns = ["id"],
            PageSize = BenchmarkPageSize,
            Action = ERepositoryAction.Merge,
            AutoCreateTargetSchema = true
        };

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Before = GC.CollectionCount(GcGenerationZero);
        int gen1Before = GC.CollectionCount(GcGenerationOne);
        int gen2Before = GC.CollectionCount(GcGenerationTwo);

        var sw = Stopwatch.StartNew();
        DataTransferReport report = await orchestrator.TransferAsync(benchSource, benchTarget, benchOptions);
        sw.Stop();

        int gen0Delta = GC.CollectionCount(GcGenerationZero) - gen0Before;
        int gen1Delta = GC.CollectionCount(GcGenerationOne) - gen1Before;
        int gen2Delta = GC.CollectionCount(GcGenerationTwo) - gen2Before;

        Assert.True(report.IsSuccess, $"10k-row benchmark failed: {report.ErrorMessage}");
        Assert.Equal(BenchmarkTotalRows, report.TotalRowsRead);
        Assert.Equal(BenchmarkTotalRows, report.TotalRowsWritten);
        Assert.Equal(BenchmarkExpectedBatches, report.TotalBatches);

        double throughputRowsPerSec = BenchmarkTotalRows / Math.Max(sw.Elapsed.TotalSeconds, double.Epsilon);
        Assert.True(
            throughputRowsPerSec > BenchmarkMinThroughputRowsPerSec,
            $"Expected throughput > {BenchmarkMinThroughputRowsPerSec:N0} rows/s, got {throughputRowsPerSec:N0} rows/s ({sw.Elapsed.TotalMilliseconds:F2}ms).");
        Assert.Equal(ZeroCount, gen2Delta);

        output.WriteLine(
            $"[PASS] 10,000-Row Paginated Hub-and-Spoke Benchmark ({BenchmarkExpectedBatches} batches x {BenchmarkPageSize}): {throughputRowsPerSec:N0} rows/s in {sw.Elapsed.TotalMilliseconds:F2}ms | GC Gen0={gen0Delta}, Gen1={gen1Delta}, Gen2={gen2Delta}.");
    }

    #endregion

    #region Helpers & Lightweight In-Memory Transfer Test Doubles

    private static List<TransferMultiTypeRModel> BuildExpectedMultiTypeRows(int count)
    {
        var list = new List<TransferMultiTypeRModel>(count);
        for (int i = SingleCount; i <= count; i++)
        {
            list.Add(new TransferMultiTypeRModel
            {
                Id = i,
                BigVal = BaseBigVal + i,
                Score = i * ScoreIncrement,
                IsActive = (i % EvenDivisor) == SingleCount,
                Label = $"Device-{i:D2}",
                ExtGuid = Guid.CreateVersion7(),
                CreatedUtc = new DateTime(BaseYear, BaseMonth, BaseDay, BaseHour, BaseMinute, i, DateTimeKind.Utc),
                Note = (i % EvenDivisor) == ZeroCount ? null : $"Note-{i:D2}",
                // Keep batch 1 (rows 1..3) non-null and introduce NULL in batch 2 (row 4+) to verify cross-batch nullability safety
                OptCode = i >= LiveNullOptCodeStartRow && (i % EvenDivisor) == ZeroCount
                    ? null
                    : i * OptCodeMultiplier
            });
        }

        return list;
    }

    private static async Task InsertSqliteMultiTypeRowAsync(
        IDbFactoryWrapper sqliteWrapper,
        string tableName,
        TransferMultiTypeRModel row)
    {
        var res = await sqliteWrapper.ExecuteAsync(
            $"INSERT INTO \"{tableName}\" (id, big_val, score, is_active, label, ext_guid, created_utc, note, opt_code) VALUES (@id, @big, @score, @active, @label, @guid, @ts, @note, @opt);",
            [
                new NpOnDbCommandParam("id", row.Id),
                new NpOnDbCommandParam("big", row.BigVal),
                new NpOnDbCommandParam("score", row.Score),
                new NpOnDbCommandParam("active", row.IsActive ? SingleCount : ZeroCount),
                new NpOnDbCommandParam("label", row.Label),
                new NpOnDbCommandParam("guid", row.ExtGuid.ToString("D")),
                new NpOnDbCommandParam("ts", row.CreatedUtc.ToString("O", CultureInfo.InvariantCulture)),
                new NpOnDbCommandParam("note", row.Note),
                new NpOnDbCommandParam("opt", row.OptCode)
            ]);
        Assert.NotNull(res);
        Assert.True(res!.Status);
    }

    private static void AssertMultiTypeRowsEqual(
        IReadOnlyList<TransferMultiTypeRModel> expected,
        IReadOnlyList<TransferMultiTypeRModel> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = FirstIndex; i < expected.Count; i++)
        {
            TransferMultiTypeRModel exp = expected[i];
            TransferMultiTypeRModel act = actual[i];
            Assert.Equal(exp.Id, act.Id);
            Assert.Equal(exp.BigVal, act.BigVal);
            Assert.Equal(exp.Score, act.Score, DoublePrecisionDigits);
            Assert.Equal(exp.IsActive, act.IsActive);
            Assert.Equal(exp.Label, act.Label);
            Assert.Equal(exp.ExtGuid, act.ExtGuid);
            Assert.True(
                Math.Abs((exp.CreatedUtc.ToUniversalTime() - act.CreatedUtc.ToUniversalTime()).TotalSeconds) < TimestampToleranceSeconds,
                $"Row {exp.Id} CreatedUtc mismatch: expected {exp.CreatedUtc:O}, actual {act.CreatedUtc:O}.");
            Assert.Equal(exp.Note, act.Note);
            Assert.Equal(exp.OptCode, act.OptCode);
        }
    }

    private static void AssertAccountRowMatches(AccSrvAccountTransferRModel expected, AccSrvAccountTransferRModel actual)
    {
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.Username, actual.Username);
        Assert.Equal(expected.Password, actual.Password);
        Assert.Equal(expected.FullName, actual.FullName);
        Assert.Equal(expected.PhoneNumber, actual.PhoneNumber);
        Assert.Equal(expected.AvatarUrl, actual.AvatarUrl);
        Assert.Equal(expected.Permission, actual.Permission);
        Assert.Equal(expected.Email, actual.Email);
        Assert.Equal(expected.Status, actual.Status);
        Assert.True(
            Math.Abs((expected.CreatedAt.ToUniversalTime() - actual.CreatedAt.ToUniversalTime()).TotalSeconds) < TimestampToleranceSeconds,
            $"Account {expected.Id} CreatedAt mismatch: expected {expected.CreatedAt:O}, actual {actual.CreatedAt:O}.");

        if (expected.UpdatedAt.HasValue)
        {
            Assert.True(actual.UpdatedAt.HasValue, $"Account {expected.Id} expected non-null UpdatedAt.");
            Assert.True(
                Math.Abs((expected.UpdatedAt.Value.ToUniversalTime() - actual.UpdatedAt.Value.ToUniversalTime()).TotalSeconds) < TimestampToleranceSeconds,
                $"Account {expected.Id} UpdatedAt mismatch.");
        }
        else
        {
            Assert.Null(actual.UpdatedAt);
        }
    }

    private static INpOnRowWrapper CreateInMemoryRow(Dictionary<string, object?> values)
    {
        var cells = new Dictionary<string, INpOnCell>(values.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, val) in values)
            cells[key] = new InMemoryCell(val, val?.GetType() ?? typeof(object));
        return new InMemoryRowWrapper(cells);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Ignore cleanup lock contention on temp files
        }
    }

    private sealed class TestFactoryWrapper(IDbDriverFactory factory)
        : BaseDbFactoryWrapper(factory, isUseCaching: false);

    private sealed class RealSqliteDriverFactory(
        INpOnConnectOption option,
        int connectionNumber,
        IObjectPoolStore objectPoolStore)
        : BaseDbDriverFactory(EDb.Sqlite, option, connectionNumber)
    {
        protected override NpOnDbConnection InitConnection()
        {
            var driver = new SqliteDriver(Option!, objectPoolStore);
            return new NpOnDbConnection<SqliteDriver>(driver);
        }
    }

    private sealed class RealDuckDbDriverFactory(
        INpOnConnectOption option,
        int connectionNumber,
        IObjectPoolStore objectPoolStore)
        : BaseDbDriverFactory(EDb.DuckDb, option, connectionNumber)
    {
        protected override NpOnDbConnection InitConnection()
        {
            var driver = new DuckDbDriver(Option!, objectPoolStore);
            return new NpOnDbConnection<DuckDbDriver>(driver);
        }
    }

    private sealed class InMemoryCell(object? value, Type valueType) : INpOnCell
    {
        public object? ValueAsObject { get; } = value;
        public Type ValueType { get; } = valueType;
        public DbType DbType => DbType.Object;
        public string SourceTypeName => ValueType.Name;
        public bool IsPrimaryKey => false;
    }

    private sealed class InMemoryRowWrapper(IReadOnlyDictionary<string, INpOnCell> cells) : INpOnRowWrapper
    {
        public IReadOnlyDictionary<string, INpOnCell> GetRowWrapper() => cells;
    }

    private sealed class EmptyCollectionWrapper : INpOnCollectionWrapper
    {
        public static readonly EmptyCollectionWrapper Instance = new();
        private static readonly IReadOnlyDictionary<int, INpOnColumnWrapper?> EmptyByIndex =
            new Dictionary<int, INpOnColumnWrapper?>();
        private static readonly IReadOnlyDictionary<string, INpOnColumnWrapper?> EmptyByName =
            new Dictionary<string, INpOnColumnWrapper?>();

        public IReadOnlyDictionary<int, INpOnColumnWrapper?> GetColumnWrapperByIndexes(int[] indexes) => EmptyByIndex;
        public IReadOnlyDictionary<string, INpOnColumnWrapper?> GetColumnWrapperByColumnNames(string[]? columnNames = null) => EmptyByName;
        public IEnumerable<string> Keys => [];
    }

    private sealed class InMemoryTableResult : INpOnSuperTableWrapper
    {
        private readonly IReadOnlyDictionary<int, INpOnRowWrapper?> _rows;

        public InMemoryTableResult(IReadOnlyList<INpOnRowWrapper> rows)
        {
            var dict = new Dictionary<int, INpOnRowWrapper?>(rows.Count);
            for (int i = FirstIndex; i < rows.Count; i++)
                dict[i] = rows[i];
            _rows = dict;
            RowCount = rows.Count;
        }

        public bool Status => true;
        public long QueryTimeMilliseconds => ZeroCount;
        public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers => _rows;
        public INpOnCollectionWrapper CollectionWrappers => EmptyCollectionWrapper.Instance;
        public IReadOnlyDictionary<string, int>? NameToIndexMap => null;
        public IReadOnlyList<object[]>? RawData => null;
        public object?[]? FlatData => null;
        public int RowCount { get; }
        public int ColCount => ZeroCount;

        public void SetSuccess() { }
        public INpOnWrapperResult SetFail(EDbError error) => this;
        public INpOnWrapperResult SetFail(string errorString) => this;
        public INpOnWrapperResult SetFail(Exception ex) => this;
        public void Dispose() { }
    }

    private sealed class InMemoryAckResult : INpOnWrapperResult
    {
        public static readonly InMemoryAckResult Success = new();
        public bool Status => true;
        public long QueryTimeMilliseconds => ZeroCount;
        public void SetSuccess() { }
        public INpOnWrapperResult SetFail(EDbError error) => this;
        public INpOnWrapperResult SetFail(string errorString) => this;
        public INpOnWrapperResult SetFail(Exception ex) => this;
        public void Dispose() { }
    }

    private sealed class InMemoryTransferEndpointWrapper(
        EDb dbType,
        IReadOnlyList<INpOnRowWrapper> sourceRows,
        bool retainWriteCommands = true) : IDbFactoryWrapper
    {
        private readonly ConcurrentQueue<string> _executedWriteCommands = new();

        public int ExecutedWriteCount { get; private set; }
        public IReadOnlyCollection<string> ExecutedWriteCommands => _executedWriteCommands;

        public EDb GetDbType() => dbType;
        public string? FactoryOptionCode => $"inmem:{dbType}";

        public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand) =>
            ExecuteAsync(new NpOnDbCommand(dbType, npOnExecuteCommand.CommandText, npOnExecuteCommand.Parameters?.ToList() ?? []));

        public Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand)
        {
            if (dbCommand is not INpOnDbCommand cmd || string.IsNullOrWhiteSpace(cmd.CommandText))
                return Task.FromResult<INpOnWrapperResult?>(InMemoryAckResult.Success);

            string text = cmd.CommandText.TrimStart();
            if (IsReadCommand(text))
            {
                IReadOnlyList<INpOnRowWrapper> page = SlicePage(text, cmd.Parameters);
                return Task.FromResult<INpOnWrapperResult?>(new InMemoryTableResult(page));
            }

            ExecutedWriteCount++;
            if (retainWriteCommands)
                _executedWriteCommands.Enqueue(text);
            return Task.FromResult<INpOnWrapperResult?>(InMemoryAckResult.Success);
        }

        public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters) =>
            ExecuteAsync(new NpOnDbCommand(dbType, queryString, parameters));

        public Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters) =>
            Task.FromResult<INpOnWrapperResult?>(InMemoryAckResult.Success);

        public Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(
            IEnumerable<IBaseNpOnDbCommand> commands) =>
            Task.FromResult<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?>(new());

        public Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class =>
            Task.FromResult(new List<T>(ZeroCount));

        public Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class =>
            Task.FromResult(new List<T>(ZeroCount));

        private bool IsReadCommand(string text)
        {
            if (text.StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("MATCH ", StringComparison.OrdinalIgnoreCase))
                return true;

            if (text.StartsWith('{'))
            {
                return text.Contains("\"operation\":\"find\"", StringComparison.Ordinal)
                       || text.Contains("\"operation\":\"search\"", StringComparison.Ordinal)
                       || text.Contains("\"operation\":\"SCAN_HASH\"", StringComparison.Ordinal)
                       || text.Contains("\"operation\":\"READ_NDJSON\"", StringComparison.Ordinal);
            }

            return false;
        }

        private IReadOnlyList<INpOnRowWrapper> SlicePage(string text, List<INpOnDbCommandParam>? parameters)
        {
            int pageSize = sourceRows.Count;
            int? lastId = null;
            int offset = ZeroCount;

            if (parameters != null)
            {
                foreach (var p in parameters)
                {
                    if (string.Equals(p.ParamName, "pageSize", StringComparison.OrdinalIgnoreCase) && p.ParamValue != null)
                        pageSize = Convert.ToInt32(p.ParamValue, CultureInfo.InvariantCulture);
                    else if (string.Equals(p.ParamName, "lastId", StringComparison.OrdinalIgnoreCase) && p.ParamValue != null)
                        lastId = Convert.ToInt32(p.ParamValue, CultureInfo.InvariantCulture);
                    else if (string.Equals(p.ParamName, "offset", StringComparison.OrdinalIgnoreCase) && p.ParamValue != null)
                        offset = Convert.ToInt32(p.ParamValue, CultureInfo.InvariantCulture);
                }
            }

            if (text.StartsWith('{'))
            {
                using JsonDocument doc = JsonDocument.Parse(text);
                JsonElement root = doc.RootElement;
                if (root.TryGetProperty("limit", out var limEl) && limEl.TryGetInt32(out int lim))
                    pageSize = lim;
                else if (root.TryGetProperty("size", out var szEl) && szEl.TryGetInt32(out int sz))
                    pageSize = sz;
                else if (root.TryGetProperty("count", out var cntEl) && cntEl.TryGetInt32(out int cnt))
                    pageSize = cnt;

                if (root.TryGetProperty("offset", out var offEl) && offEl.TryGetInt32(out int off))
                    offset = off;
                else if (root.TryGetProperty("skip", out var skEl) && skEl.TryGetInt32(out int sk))
                    offset = sk;
                else if (root.TryGetProperty("from", out var frEl) && frEl.TryGetInt32(out int fr))
                    offset = fr;

                if (root.TryGetProperty("cursor", out var curEl) && curEl.TryGetInt32(out int cur) && cur > ZeroCount)
                    lastId = cur;

                if (root.TryGetProperty("filter", out var filterEl)
                    && filterEl.TryGetProperty("id", out var idEl)
                    && idEl.TryGetProperty("$gt", out var gtEl)
                    && gtEl.TryGetInt32(out int mongoGt))
                {
                    lastId = mongoGt;
                }

                if (root.TryGetProperty("query", out var queryEl)
                    && queryEl.TryGetProperty("range", out var rangeEl)
                    && rangeEl.TryGetProperty("id", out var esIdEl)
                    && esIdEl.TryGetProperty("gt", out var esGtEl)
                    && esGtEl.TryGetInt32(out int esGt))
                {
                    lastId = esGt;
                }
            }
            else if (dbType is EDb.ClickHouse or EDb.Cassandra or EDb.ScyllaDb)
            {
                int limitIdx = text.LastIndexOf("LIMIT ", StringComparison.OrdinalIgnoreCase);
                if (limitIdx >= ZeroCount)
                {
                    string tail = text[(limitIdx + "LIMIT ".Length)..].Trim();
                    string firstToken = tail.Split(' ', ';', '\r', '\n')[FirstIndex];
                    if (int.TryParse(firstToken, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedLim))
                        pageSize = parsedLim;
                }
            }

            if (lastId.HasValue)
            {
                var slice = new List<INpOnRowWrapper>(Math.Min(pageSize, sourceRows.Count));
                for (int i = FirstIndex; i < sourceRows.Count && slice.Count < pageSize; i++)
                {
                    var row = sourceRows[i];
                    if (row.GetRowWrapper().TryGetValue("id", out var idCell)
                        && idCell.ValueAsObject != null
                        && Convert.ToInt32(idCell.ValueAsObject, CultureInfo.InvariantCulture) > lastId.Value)
                    {
                        slice.Add(row);
                    }
                }
                return slice;
            }

            if (offset >= sourceRows.Count)
                return [];

            int take = Math.Min(pageSize, sourceRows.Count - offset);
            var result = new List<INpOnRowWrapper>(take);
            for (int i = offset; i < offset + take; i++)
                result.Add(sourceRows[i]);
            return result;
        }
    }

    #endregion
}
