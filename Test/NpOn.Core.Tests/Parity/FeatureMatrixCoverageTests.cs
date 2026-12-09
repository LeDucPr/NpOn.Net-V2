using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonInternalCache.ObjectCachings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HandleFlow.Attributes;
using Common.Extensions.NpOn.HeaderConfig;
using Common.Extensions.NpOn.Saga;
using Common.Extensions.NpOn.Saga.Reconciliation;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using Common.Infrastructures.DbFactories.NpOn.DuckDbFactory;
using Common.Infrastructures.DbFactories.NpOn.MssqlFactory;
using Common.Infrastructures.NpOn.ClickHouseExtCm.Connections;
using Common.Infrastructures.NpOn.MssqlExtCm.Connections;
using Common.Infrastructures.NpOn.MySqlExtCm.Connections;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Events;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Receivers;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Senders;
using Common.Infrastructures.NpOn.YugaByteExtCm.Connections;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NpOn.CommonGrpcCall;
using NpOn.Core.Tests.Infrastructure;
using ProtoBuf;
using Xunit;

namespace NpOn.Core.Tests.Parity;

public sealed class FeatureMatrixCoverageTests
{
    private const string TestS2SSecret = "NpOn-FeatureMatrix-Test-Secret-Key-Exceeds-32Bytes-2026!";

    #region F1 & F2 — RabbitMQ Connection Helpers, Delivery Context & Producer Properties

    [Theory]
    [InlineData("ex1", "q1", null, "ex1_q1_ex1.q1")]
    [InlineData("ex1", "q1", "custom.rk", "ex1_q1_custom.rk")]
    [InlineData("NpOn.Account", "Login", "", "NpOn.Account_Login")]
    [InlineData("", "q1", "rk", "q1_rk")]
    [InlineData("ex1", "", "rk", "ex1_rk")]
    public void F1_RabbitMqConnection_BuildQueueCacheKey_ShouldBeDeterministic(
        string exchange, string queue, string? routingKey, string expected)
    {
        string actualRk = routingKey ?? $"{exchange}.{queue}";
        string key = RabbitMqConnection.BuildQueueCacheKey(exchange, queue, actualRk);
        Assert.Equal(expected, key);
    }

    [Fact]
    public void F1_RabbitMqConnection_BuildDefaultQueueProperty_ShouldAttachDlxAndDlkArguments()
    {
        var prop = RabbitMqConnection.BuildDefaultQueueProperty("NpOn.Saga", "Orders");
        Assert.Equal("NpOn.Saga", prop.ExchangeName);
        Assert.Equal("Orders", prop.QueueName);
        Assert.NotNull(prop.Argument);
        Assert.Contains(prop.Argument!, a => a.Property == ERabbitMqQueuePropertyArgument.DeadLetterExchange && Equals(a.Value, "NpOn.Saga.dlx"));
        Assert.Contains(prop.Argument!, a => a.Property == ERabbitMqQueuePropertyArgument.DeadLetterRoutingKey && Equals(a.Value, "NpOn.Saga.Orders.dlq"));
    }

    [Fact]
    public void F1_RabbitMqDeliveryContext_NestedScopesAndHeaderParsing_ShouldRestoreProperly()
    {
        var outerMeta = new RabbitMqDeliveryMetadata(
            MessageId: "msg-outer",
            EventType: "OuterEvt",
            BrokerHeaders: new Dictionary<string, object?>
            {
                ["x-entity-type"] = Encoding.UTF8.GetBytes("acc_srv_account"),
                ["x-pre-version"] = 5L
            },
            EventHeaders: new Dictionary<string, string>
            {
                ["x-entity-key"] = "key-outer"
            });

        var innerMeta = new RabbitMqDeliveryMetadata(
            MessageId: "msg-inner",
            EventType: "InnerEvt",
            BrokerHeaders: new Dictionary<string, object?>
            {
                ["x-post-version"] = "9"
            },
            EventHeaders: null);

        Assert.Null(RabbitMqDeliveryContext.Current);
        using (RabbitMqDeliveryContext.BeginScope(outerMeta))
        {
            Assert.Same(outerMeta, RabbitMqDeliveryContext.Current);
            Assert.Equal("acc_srv_account", outerMeta.TryGetHeaderString("x-entity-type"));
            Assert.Equal("key-outer", outerMeta.TryGetHeaderString("x-entity-key"));
            Assert.Equal(5L, outerMeta.TryGetHeaderInt64("x-pre-version"));
            Assert.Null(outerMeta.TryGetHeaderInt64("x-missing"));

            using (RabbitMqDeliveryContext.BeginScope(innerMeta))
            {
                Assert.Same(innerMeta, RabbitMqDeliveryContext.Current);
                Assert.Equal(9L, innerMeta.TryGetHeaderInt64("x-post-version"));
            }

            Assert.Same(outerMeta, RabbitMqDeliveryContext.Current);
        }
        Assert.Null(RabbitMqDeliveryContext.Current);
    }

    [Fact]
    public void F2_RabbitMqProducer_CreatePublishProperties_ShouldAssignUuidV7WhenEmpty()
    {
        var evt = new RabbitMqEvent<SampleProducerPayload>
        {
            MessageId = Guid.Empty,
            MessageContent = new SampleProducerPayload { Tag = "test" }
        };
        Assert.Equal(Guid.Empty, evt.MessageId);

        var props = RabbitMqProducer.CreatePublishProperties(evt);
        Assert.NotEqual(Guid.Empty, evt.MessageId);
        Assert.Equal(7, evt.MessageId.Version);
        Assert.True(props.Persistent);
        Assert.Equal(evt.MessageId.ToString("N"), props.MessageId);
    }

    [ProtoContract]
    private sealed class SampleProducerPayload : CommonMessageContent
    {
        [ProtoMember(1)] public string Tag { get; set; } = string.Empty;
    }

    #endregion

    #region F3 & F14 — Driver Error Surfacing, CommonApiResponse UTC & WrapperCacheStore

    [Theory]
    [InlineData(EDb.ClickHouse)]
    [InlineData(EDb.Mssql)]
    [InlineData(EDb.MySql)]
    [InlineData(EDb.YugaBytePg)]
    public async Task F3_Drivers_ClosedPortExecute_ShouldNotMaskWithObjectDisposedException(EDb engine)
    {
        switch (engine)
        {
            case EDb.ClickHouse:
                await using (var ch = new ClickHouseDriver(new ClickHouseConnectOption().SetConnectionString("Host=127.0.0.1;Port=59991;User=default;Password=p;Database=d;")))
                {
                    var res = await ch.Execute(new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommand(EDb.ClickHouse, "SELECT 1"));
                    Assert.False(res.Status);
                }
                break;
            case EDb.Mssql:
                await using (var ms = new MssqlDriver(new MssqlConnectOption().SetConnectionString("Server=127.0.0.1,59992;Database=master;User Id=sa;Password=p;Connect Timeout=1;Encrypt=False;")))
                {
                    var res = await ms.Execute(new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommand(EDb.Mssql, "SELECT 1"));
                    Assert.False(res.Status);
                }
                break;
            case EDb.MySql:
                await using (var my = new MySqlDriver(new MySqlConnectOption().SetConnectionString("Server=127.0.0.1;Port=59993;Database=np_on_db;Uid=root;Pwd=root;ConnectionTimeout=1;")))
                {
                    var res = await my.Execute(new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommand(EDb.MySql, "SELECT 1"));
                    Assert.False(res.Status);
                }
                break;
            case EDb.YugaBytePg:
                await using (var yb = new YugaByteDriver(new YugaByteConnectOption().SetConnectionString("Host=127.0.0.1;Port=59994;Database=yb;Username=yb;Password=yb;Timeout=1;")))
                {
                    var res = await yb.Execute(new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommand(EDb.YugaBytePg, "SELECT 1"));
                    Assert.False(res.Status);
                }
                break;
        }
    }

    [Fact]
    public void F14_CommonApiResponse_UsesUtcServerTimeAndProtobufRoundTrip()
    {
        var resp = new CommonApiResponse<string> { Data = "ok" };
        resp.SetSuccess();
        Assert.True(DateTime.TryParse(resp.ServerTimeUtc, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out _));

        using var ms = new MemoryStream();
        Serializer.Serialize(ms, resp);
        ms.Position = 0;
        var clone = Serializer.Deserialize<CommonApiResponse<string>>(ms);
        Assert.True(clone.Status);
        Assert.Equal("ok", clone.Data);
    }

    [Fact]
    public async Task F14_WrapperCacheStore_GetOrAddAsync_ShouldDeduplicateConcurrentFactoryCalls()
    {
        var store = new WrapperCacheStore<string, int>();
        int invocations = 0;

        var tasks = Enumerable.Range(0, 8).Select(_ =>
            store.GetOrAddAsync("shared-key", async _ =>
            {
                await Task.Delay(10);
                Interlocked.Increment(ref invocations);
                return 42;
            }));

        int[] results = await Task.WhenAll(tasks);
        Assert.All(results, r => Assert.Equal(42, r));
        Assert.Equal(1, invocations);
    }

    #endregion

    #region F4 — InterServiceTokenService Security Validation

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-jwt")]
    [InlineData("a.b.c")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJmYWtlIn0.bad_sig")]
    public void F4_InterServiceTokenService_InvalidTokens_MustFailValidation(string malformedToken)
    {
        var svc = new InterServiceTokenService(TestS2SSecret);
        bool valid = svc.ValidateToken(malformedToken, out var principal);
        Assert.False(valid);
        Assert.Null(principal);
    }

    [Fact]
    public void F4_InterServiceTokenService_ValidServiceToken_RoundTripsClaims()
    {
        var svc = new InterServiceTokenService(TestS2SSecret);
        string token = svc.GenerateToken("NpOn.AccountService", "tx-42");
        Assert.True(svc.ValidateToken(token, out var principal));
        Assert.NotNull(principal);
        Assert.Contains(principal!.Claims, c => c.Value == "NpOn.AccountService");
    }

    #endregion

    #region F5 — Canonical DDL V001__saga_core.sql Contract

    [Theory]
    [InlineData("CREATE TABLE IF NOT EXISTS public.saga_outbox")]
    [InlineData("entity_type VARCHAR(128) NOT NULL")]
    [InlineData("key_hash BIGINT NOT NULL DEFAULT 0")]
    [InlineData("'PENDING_DLQ'")]
    [InlineData("CREATE TABLE IF NOT EXISTS public.saga_inbox_entity_state")]
    [InlineData("CREATE INDEX IF NOT EXISTS idx_outbox_causal ON public.saga_outbox (entity_type, key_hash, outbox_id)")]
    public void F5_V001SagaCoreSql_MustContainCanonicalSchemaContracts(string requiredSqlFragment)
    {
        string repoRoot = LiveTestEndpoints.FindRepoRoot();
        string path = Path.Combine(repoRoot, "Common", "Extensions", "NpOn.Saga", "Migrations", "V001__saga_core.sql");
        Assert.True(File.Exists(path), $"Missing canonical migration {path}");
        string sql = File.ReadAllText(path);
        Assert.Contains(requiredSqlFragment, sql, StringComparison.Ordinal);
    }

    #endregion

    #region F6 & F7 — Declarative Saga Attributes, Masking & CompiledSagaMetadata BVA

    [Theory]
    [InlineData(ESagaMaskMode.None, "0901234567", "0901234567")]
    [InlineData(ESagaMaskMode.KeepLast4, "0901234567", "******4567")]
    [InlineData(ESagaMaskMode.KeepLast4, "1234", "****")]
    [InlineData(ESagaMaskMode.KeepLast4, "12", "**")]
    [InlineData(ESagaMaskMode.KeepLast4, "", "")]
    [InlineData(ESagaMaskMode.KeepLast4, null, null)]
    [InlineData(ESagaMaskMode.RedactAll, "secret-api-key", "***REDACTED***")]
    [InlineData(ESagaMaskMode.RedactAll, null, null)]
    public void F6_SagaMaskingHelper_BoundaryInputs_ShouldMaskDeterministically(
        ESagaMaskMode mode, string? input, string? expected)
    {
        string? actual = SagaMaskingHelper.ApplyMask(input, mode)?.ToString();
        Assert.Equal(expected, actual);
    }

    [TableLoader("f7_int_ver")] [Saga]
    private sealed record IntVerEntity : BaseDomain
    {
        [Field("id")] [Pk("id")] public Guid Id { get; set; }
        [Field("ver")] [SagaVersion("ver")] public int Ver { get; set; }
    }

    [TableLoader("f7_nullable_long_ver")] [Saga]
    private sealed record NullableLongVerEntity : BaseDomain
    {
        [Field("id")] [Pk("id")] public Guid Id { get; set; }
        [Field("ver")] [SagaVersion("ver")] public long? Ver { get; set; }
    }

    [TableLoader("f7_bad_decimal_ver")] [Saga]
    private sealed record BadDecimalVerEntity : BaseDomain
    {
        [Field("id")] [Pk("id")] public Guid Id { get; set; }
        [Field("ver")] [SagaVersion("ver")] public decimal Ver { get; set; }
    }

    [TableLoader("f7_bad_dt_ver")] [Saga]
    private sealed record BadDateTimeVerEntity : BaseDomain
    {
        [Field("id")] [Pk("id")] public Guid Id { get; set; }
        [Field("ver")] [SagaVersion("ver")] public DateTime Ver { get; set; }
    }

    [TableLoader("f7_bad_bool_ver")] [Saga]
    private sealed record BadBoolVerEntity : BaseDomain
    {
        [Field("id")] [Pk("id")] public Guid Id { get; set; }
        [Field("ver")] [SagaVersion("ver")] public bool Ver { get; set; }
    }

    [Theory]
    [InlineData(typeof(IntVerEntity), true)]
    [InlineData(typeof(NullableLongVerEntity), true)]
    [InlineData(typeof(BadDecimalVerEntity), false)]
    [InlineData(typeof(BadDateTimeVerEntity), false)]
    [InlineData(typeof(BadBoolVerEntity), false)]
    public void F7_CompiledSagaMetadata_VersionTypeGuard_ShouldAllowNumericGuidAndRejectUnsupported(
        Type domainType, bool expectedSupported)
    {
        if (expectedSupported)
        {
            var meta = CompiledSagaMetadata.Resolve(domainType);
            Assert.True(meta.HasVersionMember);
        }
        else
        {
            Assert.Throws<NotSupportedException>(() => CompiledSagaMetadata.Resolve(domainType));
        }
    }

    #endregion

    #region F8 — Fluent Builder DI & AsyncLocal ISagaRuntimeAccessor

    [Fact]
    public async Task F8_SagaRuntimeAccessor_ConcurrentAsyncLocalScopes_ShouldNotLeakAcrossTasks()
    {
        var defaultCtx = new SagaRuntimeContext();
        var accessor = new SagaRuntimeAccessor(defaultCtx);

        var t1 = Task.Run(async () =>
        {
            var ctx1 = new SagaRuntimeContext();
            using (accessor.BeginScope(ctx1))
            {
                await Task.Delay(20);
                Assert.Same(ctx1, accessor.Current);
            }
            Assert.Same(defaultCtx, accessor.Current);
        });

        var t2 = Task.Run(async () =>
        {
            var ctx2 = new SagaRuntimeContext();
            using (accessor.BeginScope(ctx2))
            {
                await Task.Delay(20);
                Assert.Same(ctx2, accessor.Current);
            }
            Assert.Same(defaultCtx, accessor.Current);
        });

        await Task.WhenAll(t1, t2);
        Assert.Same(defaultCtx, accessor.Current);
    }

    [Fact]
    public void F8_AddNpOnSaga_FullFluentComposition_PassesDiValidation()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddNpOnSaga(o => o.DefaultMaxOccRetries = 4)
            .WithPostgreSqlOutbox()
            .WithPostgreSqlInbox()
            .WithSagaOutboxRelay(o => o.Enabled = false)
            .WithDeltaAudit(o => o.Enabled = false)
            .WithFieldPlugin<DummyFieldPlugin>();

        using var sp = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        Assert.NotNull(sp.GetRequiredService<ISagaRuntimeAccessor>());
        Assert.NotNull(sp.GetRequiredService<SagaAuditChannel>());
        Assert.NotNull(sp.GetRequiredService<IPostgresSagaInboxStore>());
    }

    private sealed class DummyFieldPlugin : ISagaFieldPlugin
    {
        public string PluginName => "Dummy";
        public bool CanHandle(SagaColumnDescriptor column) => false;
        public object? Transform(SagaColumnDescriptor column, object? rawValue) => rawValue;
    }

    #endregion

    #region F9, F10, F11 — KeyHasher, Inbox State Machine, Outbox & Error Enum Contracts

    [Theory]
    [InlineData("", "")]
    [InlineData("acc_srv_account:123", "acc_srv_account:123")]
    [InlineData("Key-A", "Key-A")]
    [InlineData("TiengViet_Unicode_Key_1", "TiengViet_Unicode_Key_1")]
    public void F9_SagaKeyHasher_SameInputDeterministic_DifferentInputDistinct(string a, string b)
    {
        long h1 = SagaKeyHasher.Hash64(a.AsSpan());
        long h2 = SagaKeyHasher.Hash64(b.AsSpan());
        Assert.Equal(h1, h2);
        Assert.NotEqual(SagaKeyHasher.Hash64("Key-A".AsSpan()), SagaKeyHasher.Hash64("Key-B".AsSpan()));
    }

    [Theory]
    [InlineData(0L, false, 0L, 1L, 0, ESagaInboxProcessingResult.Applied)]
    [InlineData(1L, false, 0L, 1L, 0, ESagaInboxProcessingResult.DuplicateDropped)]
    [InlineData(2L, false, 0L, 2L, 0, ESagaInboxProcessingResult.DuplicateDropped)]
    [InlineData(1L, false, 0L, 2L, 0, ESagaInboxProcessingResult.ConflictRejected)]
    [InlineData(1L, false, 3L, 4L, 1, ESagaInboxProcessingResult.DeferredOutOfOrder)]
    [InlineData(1L, false, 3L, 4L, 2, ESagaInboxProcessingResult.DeferredOutOfOrder)]
    [InlineData(1L, false, 3L, 4L, 3, ESagaInboxProcessingResult.DeadLetter)]
    [InlineData(1L, true, 1L, 2L, 0, ESagaInboxProcessingResult.DeadLetter)]
    public void F9_SagaInboxEntityState_EvaluateTransitionWithRetry_Matrix(
        long lastApplied,
        bool isQuarantined,
        long preVersion,
        long postVersion,
        int retryCount,
        ESagaInboxProcessingResult expected)
    {
        var state = new SagaInboxEntityState
        {
            EntityType = ESagaEntityType.Account,
            KeyHash = 12345,
            CompositeKey = "k",
            LastAppliedVersion = lastApplied,
            IsQuarantined = isQuarantined
        };

        var actual = state.EvaluateTransitionWithRetry(preVersion, postVersion, retryCount, maxRetries: 3);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(ESagaOutboxStatus.New, "NEW")]
    [InlineData(ESagaOutboxStatus.Processing, "PROCESSING")]
    [InlineData(ESagaOutboxStatus.Published, "PUBLISHED")]
    [InlineData(ESagaOutboxStatus.Failed, "FAILED")]
    [InlineData(ESagaOutboxStatus.PendingDlq, "PENDING_DLQ")]
    [InlineData(ESagaOutboxStatus.DeadLetter, "DEAD_LETTER")]
    public void F9_ESagaOutboxStatus_ToDbStatus_MatchesSqlCheckConstraint(ESagaOutboxStatus status, string expectedDb)
    {
        Assert.Equal(expectedDb, status.ToDbStatus());
    }

    [Theory]
    [InlineData(EErrorCode.ConcurrencyConflict, 409, true)]
    [InlineData(EErrorCode.NotExistExceptions, 503, true)]
    [InlineData(EErrorCode.BrokerUnavailable, 516, true)]
    [InlineData(EErrorCode.OutboxStaleClaimRecovered, 531, true)]
    [InlineData(EErrorCode.OutboxRelayMaxRetriesExceeded, 532, true)]
    [InlineData(EErrorCode.ReconciliationDivergence, 533, true)]
    [InlineData(EErrorCode.AuditSinkPartialFailure, 534, true)]
    [InlineData(EErrorCode.InboxCausalityGapDeadLetter, 535, true)]
    [InlineData(EErrorCode.OutboxRelayTransientFailure, 536, true)]
    public void F11_EErrorCode_ExactNumericCodes_No503Collision(EErrorCode code, int expectedValue, bool expectDisplay)
    {
        Assert.Equal(expectedValue, (int)code);
        if (!expectDisplay) return;
        string fieldName = code == EErrorCode.BrokerUnavailable ? nameof(EErrorCode.BrokerUnavailable) : code.ToString();
        var display = typeof(EErrorCode).GetField(fieldName)?.GetCustomAttribute<DisplayAttribute>();
        Assert.NotNull(display);
        Assert.False(string.IsNullOrWhiteSpace(display!.Name));
    }

    [Theory]
    [InlineData(EMergeClassification.NoOp, "No-Op")]
    [InlineData(EMergeClassification.Inserted, "Inserted")]
    [InlineData(EMergeClassification.Updated, "Updated")]
    [InlineData(EMergeClassification.Deleted, "Deleted")]
    [InlineData(EMergeClassification.Conflict, "Concurrency Conflict")]
    public void F10_EMergeClassification_DisplayNames_AreEnglish(EMergeClassification c, string expectedDisplay)
    {
        var display = typeof(EMergeClassification).GetField(c.ToString())!.GetCustomAttribute<DisplayAttribute>()!;
        Assert.Equal(expectedDisplay, display.Name);
    }

    #endregion

    #region F12 & F15 — SQL Identifier Guard, IndexerMode UUID v7, ClickHouse/MSSQL SQL Builders

    [Theory]
    [InlineData("public.saga_outbox", true)]
    [InlineData("acc_srv_account", true)]
    [InlineData("np_on_db.audit_log", true)]
    [InlineData("users; DROP TABLE users;--", false)]
    [InlineData("tbl name with space", false)]
    [InlineData("", false)]
    public void F12_SqlIdentifierValidator_AntiInjectionBoundary(string identifier, bool shouldPass)
    {
        if (shouldPass)
            Assert.Equal(identifier, SqlIdentifierValidator.EnsureValidQualifiedIdentifier(identifier, "tbl"));
        else
            Assert.Throws<ArgumentException>(() => SqlIdentifierValidator.EnsureValidQualifiedIdentifier(identifier, "tbl"));
    }

    [Fact]
    public void F15_IndexerMode_GuidVersions_And_ShortGuidFormat()
    {
        Assert.Equal(7, IndexerMode.CreateGuid().Version);
        Assert.Equal(7, IndexerMode.CreateGuidV7().Version);
        Assert.Equal(7, IndexerMode.CreateSagaId().Version);
        Assert.Equal(7, IndexerMode.CreateAuditId().Version);
        Assert.Equal(4, IndexerMode.CreateGuidV4().Version);

        string slug = IndexerMode.CreateShortGuid();
        Assert.Equal(22, slug.Length);
        Assert.DoesNotContain('+', slug);
        Assert.DoesNotContain('/', slug);
    }

    [Theory]
    [InlineData(false, "is_deleted", "FINAL", "is_deleted = 0")]
    [InlineData(true, "is_deleted", "argMax(", "HAVING argMax(is_deleted, version_id) = 0")]
    [InlineData(false, null, "SELECT id, version_id FROM np_on_db.saga_m3_reconcile_live FINAL", "FINAL")]
    public void F12_ClickHouseFactoryWrapper_BuildReplacingMergeTreeFinalQuery_EnforcesDeduplication(
        bool useArgMax, string? isDeletedCol, string expectedToken1, string expectedToken2)
    {
        string sql = ClickHouseFactoryWrapper.BuildReplacingMergeTreeFinalQuery(
            "np_on_db.saga_m3_reconcile_live",
            ["id", "version_id"],
            versionColumn: "version_id",
            isDeletedColumn: isDeletedCol,
            useArgMax: useArgMax,
            primaryKeyColumn: "id");

        Assert.Contains(expectedToken1, sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(expectedToken2, sql, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(ESagaMergeRule.Overwrite, "T.[val] = S.[val]")]
    [InlineData(ESagaMergeRule.PreserveExistingWhenNull, "COALESCE(S.[val], T.[val])")]
    [InlineData(ESagaMergeRule.IncrementOnUpdate, "COALESCE(T.[val], 0) + COALESCE(S.[val], 0)")]
    public void F12_MssqlFactoryWrapper_BuildSagaMergeOutputSql_EmitsMergeRuleTransform(
        ESagaMergeRule rule, string expectedFragment)
    {
        var req = new SagaMergeExecutionRequest
        {
            TableName = "test_tbl",
            QualifiedTableName = "dbo.test_tbl",
            PrimaryKeyColumn = "id",
            VersionColumn = "version_id",
            HasNumericVersion = true,
            UseOcc = true,
            Columns =
            [
                new SagaMergeColumnSpec("id", typeof(Guid), true, false, false, ESagaMaskMode.None, ESagaMergeRule.Overwrite),
                new SagaMergeColumnSpec("val", typeof(long), false, false, false, ESagaMaskMode.None, rule),
                new SagaMergeColumnSpec("version_id", typeof(long), false, true, false, ESagaMaskMode.None, ESagaMergeRule.Overwrite)
            ],
            Entities =
            [
                new SagaMergeEntityRequest("e1", 1L, Guid.CreateVersion7(), Guid.Empty, 1L, [Guid.Empty, 5L, 1L])
            ]
        };

        string sql = MssqlFactoryWrapper.BuildSagaMergeOutputSql(req, "#stg_tbl", out _, out _);

        Assert.Contains("OUTPUT $action", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(expectedFragment, sql, StringComparison.OrdinalIgnoreCase);
    }

    #endregion

    #region F16 & F17 — Reconciliation CompareSnapshots BVA & In-Proc DuckDB Saga Lifecycle

    [Theory]
    [InlineData(10, 30, 10, 30, true, EErrorCode.NoErrorCode)]
    [InlineData(10, 30, 11, 30, false, EErrorCode.ReconciliationDivergence)]
    [InlineData(10, 30, 10, 31, false, EErrorCode.ReconciliationDivergence)]
    [InlineData(0, 0, 0, 0, true, EErrorCode.NoErrorCode)]
    public void F12_MultiEngineReconciler_CompareSnapshots_DetectsDivergence(
        long sotRows, long sotVerSum, long tgtRows, long tgtVerSum, bool expectedConsistent, EErrorCode expectedErr)
    {
        var sotList = Enumerable.Range(0, (int)sotRows).Select(i => ($"k{i}", i == 0 ? sotVerSum - (sotRows - 1) : 1L)).ToList();
        var tgtList = Enumerable.Range(0, (int)tgtRows).Select(i => ($"k{i}", i == 0 ? tgtVerSum - (tgtRows - 1) : 1L)).ToList();

        var sot = new EngineSnapshotStats(EDb.Postgres, "tbl", sotRows, sotVerSum, MultiEngineReconciler.ComputeChecksum(sotList), false, sotList);
        var tgt = new EngineSnapshotStats(EDb.ClickHouse, "tbl", tgtRows, tgtVerSum, MultiEngineReconciler.ComputeChecksum(tgtList), true, tgtList);

        var report = MultiEngineReconciler.CompareSnapshots(sot, [tgt]);
        Assert.Equal(expectedConsistent, report.IsConsistent);
        Assert.Equal(expectedErr, report.ErrorCode);
    }

    [TableLoader("f16_duck_lifecycle")]
    [Saga(AutoOcc = true, EmitOutboxByDefault = false, EmitAuditByDefault = false)]
    private sealed record DuckLifecycleEntity : BaseDomain
    {
        [Field("id")] [Pk("id")] public Guid Id { get; set; }
        [Field("version_id")] [SagaVersion("version_id")] public long VersionId { get; set; }
        [Field("balance")] [SagaMergeRule(ESagaMergeRule.IncrementOnUpdate)] public long Balance { get; set; }
        [Field("note")] [SagaIgnore] public string? Note { get; set; }
    }

    [Fact]
    [Trait("Category", "IntegrationInProc")]
    public async Task F16_DuckDbFactoryWrapper_WithSaga_FullOccInsertUpdateNoOpAndConflict_InProc()
    {
        var duck = new DuckDbFactoryWrapper("DataSource=:memory:", isUseCaching: false);
        await duck.ExecuteAsync("CREATE TABLE f16_duck_lifecycle (id UUID PRIMARY KEY, version_id BIGINT NOT NULL, balance BIGINT NOT NULL, note VARCHAR);", []);

        var id = IndexerMode.CreateGuid();
        var ins = await duck.WithSaga()
            .MergeWithDeltaAudit([new DuckLifecycleEntity { Id = id, VersionId = 1, Balance = 100, Note = "init" }])
            .CommitOrThrowAsync();
        Assert.Equal(1, ins.InsertedCount);

        var upd = await duck.WithSaga()
            .TrackVersion<DuckLifecycleEntity>(id, 1)
            .MergeWithDeltaAudit([new DuckLifecycleEntity { Id = id, VersionId = 1, Balance = 50, Note = "upd" }])
            .CommitOrThrowAsync();
        Assert.Equal(1, upd.UpdatedCount);
        Assert.Equal(2L, await duck.ReadVersionAsync("f16_duck_lifecycle", "id", id, "version_id"));

        // Stale OCC attempt (expected=1 vs actual=2) -> must throw SagaConcurrencyConflictException
        await Assert.ThrowsAsync<SagaConcurrencyConflictException>(() =>
            duck.WithSaga()
                .TrackVersion<DuckLifecycleEntity>(id, 1)
                .MergeWithDeltaAudit([new DuckLifecycleEntity { Id = id, VersionId = 1, Balance = 25, Note = "stale" }])
                .CommitOrThrowAsync());
    }

    #endregion
}
