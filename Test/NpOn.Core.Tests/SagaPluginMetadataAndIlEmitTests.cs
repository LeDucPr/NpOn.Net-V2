using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.HandleFlow.Attributes;
using Common.Extensions.NpOn.Saga;
using Xunit;
using Xunit.Abstractions;

namespace NpOn.Core.Tests;

[CollectionDefinition("ZeroGcBenchmarks", DisableParallelization = true)]
public sealed class ZeroGcBenchmarksCollection;

[Collection("DriverGcBenchmarks")]
public sealed class SagaPluginMetadataAndIlEmitTests
{
    public enum ESampleStatus : int
    {
        Inactive = 0,
        Active = 1,
        Suspended = 2
    }

    [TableLoader("saga_test_sample")]
    [Saga(AutoOcc = true, EmitOutboxByDefault = true, EmitAuditByDefault = true)]
    [SagaOutbox("sample.evt")]
    public sealed record SampleSagaDomain : BaseDomain
    {
        [Field("id")]
        [Pk("id")]
        public Guid Id { get; set; }

        [Field("version_id")]
        [SagaVersion("version_id")]
        public long VersionId { get; set; }

        [Field("phone_number")]
        [SagaMask(ESagaMaskMode.KeepLast4)]
        public string? PhoneNumber { get; set; }

        [Field("secret_token")]
        [SagaIgnore]
        public string? SecretToken { get; set; }

        [Field("api_key")]
        [SagaMask(ESagaMaskMode.RedactAll)]
        public string? ApiKey { get; set; }

        [Field("balance")]
        [SagaMergeRule(ESagaMergeRule.IncrementOnUpdate)]
        public long Balance { get; set; }

        [Field("nickname")]
        [SagaMergeRule(ESagaMergeRule.PreserveExistingWhenNull)]
        public string? Nickname { get; set; }

        [Field("status")]
        public ESampleStatus Status { get; set; }

        [Field("nullable_status")]
        public ESampleStatus? NullableStatus { get; set; }

        [Field("payload_bytes")]
        public byte[]? PayloadBytes { get; set; }

        [Field("mem_bytes")]
        public ReadOnlyMemory<byte> MemBytes { get; set; }

        [Field("tags")]
        public int[]? Tags { get; set; }

        // Public instance field (tested via OpCodes.Ldfld)
        [Field("public_note")]
        public string? PublicNote;

        // Public instance field with [SagaIgnore]
        [Field("ignored_public_secret")]
        [SagaIgnore]
        public string? IgnoredPublicSecret;
    }

    [TableLoader("saga_test_short_ver")]
    [Saga(AutoOcc = true)]
    public sealed record ShortNullableVersionDomain : BaseDomain
    {
        [Field("id")]
        [Pk("id")]
        public Guid Id { get; set; }

        [Field("ver")]
        [SagaVersion("ver")]
        public short? Ver { get; set; }
    }

    [TableLoader("saga_test_uuid_ver")]
    public sealed record UuidVersionedDomain : BaseDomain, ISagaUuidVersionedDomain
    {
        [Field("id")]
        [Pk("id")]
        public Guid Id { get; set; }

        [Field("version_id")]
        [SagaVersion("version_id")]
        public Guid VersionId { get; set; }
    }

    [TableLoader("saga_test_invalid_ver")]
    [Saga]
    public sealed record InvalidStringVersionDomain : BaseDomain
    {
        [Field("id")]
        [Pk("id")]
        public Guid Id { get; set; }

        [Field("version_id")]
        [SagaVersion("version_id")]
        public string VersionId { get; set; } = "1";
    }

    [TableLoader("saga_test_field_pk")]
    [Saga(AutoOcc = false)]
    public sealed record PublicFieldPkDomain : BaseDomain
    {
        [Field("id")]
        [Pk("id")]
        public Guid PublicId;

        [Field("label")]
        public string? Label;
    }

    private sealed class UppercaseNicknamePlugin : ISagaFieldPlugin
    {
        public string PluginName => "UppercaseNickname";
        public bool CanHandle(SagaColumnDescriptor column) =>
            string.Equals(column.ColumnName, "nickname", StringComparison.Ordinal);

        public object? Transform(SagaColumnDescriptor column, object? rawValue) =>
            rawValue is string s ? s.ToUpperInvariant() : rawValue;
    }

    [Fact]
    public void CompiledSagaMetadata_ShouldInspectPropertiesPublicFieldsAndAttributes()
    {
        var meta = CompiledSagaMetadata.Resolve<SampleSagaDomain>();

        Assert.Equal("saga_test_sample", meta.TableName);
        Assert.Equal("public.saga_test_sample", meta.QualifiedTableName);
        Assert.Equal("id", meta.PrimaryKeyColumn);
        Assert.True(meta.IsSagaEnabled);
        Assert.True(meta.AutoOcc);
        Assert.True(meta.HasVersionMember);
        Assert.True(meta.HasUnboxedNumericVersion);
        Assert.Equal("version_id", meta.VersionColumn);
        Assert.Equal("sample.evt", meta.OutboxEventPrefix);

        Assert.True(meta.ColumnsByName["secret_token"].IsIgnored);
        Assert.True(meta.ColumnsByName["ignored_public_secret"].IsIgnored);
        Assert.Equal(ESagaMaskMode.KeepLast4, meta.ColumnsByName["phone_number"].MaskMode);
        Assert.Equal(ESagaMaskMode.RedactAll, meta.ColumnsByName["api_key"].MaskMode);
        Assert.Equal(ESagaMergeRule.IncrementOnUpdate, meta.ColumnsByName["balance"].MergeRule);
        Assert.Equal(ESagaMergeRule.PreserveExistingWhenNull, meta.ColumnsByName["nickname"].MergeRule);
        Assert.True(meta.ColumnsByName["public_note"].IsField);
        Assert.False(meta.ColumnsByName["phone_number"].IsField);

        var fieldPkMeta = CompiledSagaMetadata.Resolve<PublicFieldPkDomain>();
        var pkEntity = new PublicFieldPkDomain { PublicId = Guid.CreateVersion7(), Label = "field-pk" };
        Assert.Equal(pkEntity.PublicId, fieldPkMeta.GetPrimaryKeyValue(pkEntity));
    }

    [Fact]
    public void CompiledSagaMetadata_VersionTokenProbes_ShouldValidateTypesAndThrowOnStringVersion()
    {
        var uuidMeta = CompiledSagaMetadata.Resolve<UuidVersionedDomain>();
        var expectedGuid = Guid.CreateVersion7();
        var uuidEntity = new UuidVersionedDomain { Id = Guid.NewGuid(), VersionId = expectedGuid };
        Assert.True(uuidMeta.IsUuidVersion);
        Assert.Equal(expectedGuid, uuidMeta.GetVersionToken(uuidEntity));

        var shortMeta = CompiledSagaMetadata.Resolve<ShortNullableVersionDomain>();
        var shortNullEntity = new ShortNullableVersionDomain { Id = Guid.NewGuid(), Ver = null };
        var shortValEntity = new ShortNullableVersionDomain { Id = Guid.NewGuid(), Ver = 42 };
        Assert.Null(shortMeta.GetVersionToken(shortNullEntity));
        Assert.Equal(42L, shortMeta.GetVersionToken(shortValEntity));
        Assert.False(shortMeta.HasUnboxedNumericVersion);
        Assert.Throws<NotSupportedException>(() => shortMeta.GetUnboxedNumericVersion(shortValEntity));

        Assert.Throws<NotSupportedException>(() => CompiledSagaMetadata.Resolve<InvalidStringVersionDomain>());
    }

    [Fact]
    public void CompiledSagaMetadata_IlDelegates_ShouldHandleEnumsSequenceEqualMaskingAndPlugins()
    {
        var meta = CompiledSagaMetadata.Resolve<SampleSagaDomain>();
        var id = Guid.CreateVersion7();

        var oldObj = new SampleSagaDomain
        {
            Id = id,
            VersionId = 1,
            PhoneNumber = "0901232222",
            SecretToken = "old-secret",
            ApiKey = "ak_123456",
            Balance = 500,
            Nickname = "alice",
            Status = ESampleStatus.Active,
            NullableStatus = ESampleStatus.Inactive,
            PayloadBytes = [1, 2, 3, 4],
            MemBytes = new byte[] { 9, 8, 7 },
            Tags = [10, 20],
            PublicNote = "note-1",
            IgnoredPublicSecret = "field-secret-1"
        };

        var newObj = new SampleSagaDomain
        {
            Id = id,
            VersionId = 1,
            PhoneNumber = "0901235678",
            SecretToken = "new-secret-ignored",
            ApiKey = "ak_999999",
            Balance = 750,
            Nickname = "alice",
            Status = ESampleStatus.Suspended,
            NullableStatus = null,
            PayloadBytes = [1, 2, 3, 4], // distinct array, identical bytes -> MUST NOT produce delta
            MemBytes = new byte[] { 9, 8, 7 }, // identical content -> MUST NOT produce delta
            Tags = [10, 20], // identical int[] -> MUST NOT produce delta
            PublicNote = "note-2",
            IgnoredPublicSecret = "field-secret-2-ignored"
        };

        // 1. Pooled row extraction + Enum underlying Int32 boxing + Ldfld
        object?[] buffer = ArrayPool<object?>.Shared.Rent(meta.Columns.Count);
        try
        {
            meta.ExtractPooledRow(oldObj, buffer);
            int statusIdx = meta.Columns.Select((c, idx) => (c, idx)).First(x => x.c.ColumnName == "status").idx;
            int nullStatusIdx = meta.Columns.Select((c, idx) => (c, idx)).First(x => x.c.ColumnName == "nullable_status").idx;
            int noteIdx = meta.Columns.Select((c, idx) => (c, idx)).First(x => x.c.ColumnName == "public_note").idx;

            Assert.IsType<int>(buffer[statusIdx]);
            Assert.Equal((int)ESampleStatus.Active, buffer[statusIdx]);
            Assert.IsType<int>(buffer[nullStatusIdx]);
            Assert.Equal((int)ESampleStatus.Inactive, buffer[nullStatusIdx]);
            Assert.Equal("note-1", buffer[noteIdx]);
        }
        finally
        {
            ArrayPool<object?>.Shared.Return(buffer, clearArray: true);
        }

        // 2. Delta extraction (SequenceEqual, Ignore, Mask, Ldfld)
        var deltas = new List<SagaFieldDelta>();
        meta.ExtractDeltas(oldObj, newObj, deltas);

        Assert.DoesNotContain(deltas, d => d.ColumnName == "secret_token");
        Assert.DoesNotContain(deltas, d => d.ColumnName == "ignored_public_secret");
        Assert.DoesNotContain(deltas, d => d.ColumnName == "payload_bytes");
        Assert.DoesNotContain(deltas, d => d.ColumnName == "mem_bytes");
        Assert.DoesNotContain(deltas, d => d.ColumnName == "tags");

        var phoneDelta = Assert.Single(deltas, d => d.ColumnName == "phone_number");
        Assert.Equal("******2222", phoneDelta.OldValue);
        Assert.Equal("******5678", phoneDelta.NewValue);

        var apiKeyDelta = Assert.Single(deltas, d => d.ColumnName == "api_key");
        Assert.Equal(SagaMaskingHelper.RedactedLiteral, apiKeyDelta.OldValue);
        Assert.Equal(SagaMaskingHelper.RedactedLiteral, apiKeyDelta.NewValue);

        var noteDelta = Assert.Single(deltas, d => d.ColumnName == "public_note");
        Assert.Equal("note-1", noteDelta.OldValue);
        Assert.Equal("note-2", noteDelta.NewValue);

        // Byte array content change triggers delta
        newObj.PayloadBytes = [1, 2, 3, 99];
        deltas.Clear();
        meta.ExtractDeltas(oldObj, newObj, deltas);
        Assert.Contains(deltas, d => d.ColumnName == "payload_bytes");

        // 3. Masked snapshot + Field Plugin
        var snap = meta.ExtractSnapshot(oldObj, [new UppercaseNicknamePlugin()]);
        Assert.False(snap.ContainsKey("secret_token"));
        Assert.False(snap.ContainsKey("ignored_public_secret"));
        Assert.Equal("******2222", snap["phone_number"]);
        Assert.Equal(SagaMaskingHelper.RedactedLiteral, snap["api_key"]);
        Assert.Equal("ALICE", snap["nickname"]);
        Assert.IsType<int>(snap["status"]);
    }
}

[Collection("DriverGcBenchmarks")]
[Trait("Category", "Benchmark")]
public sealed class SagaIlEmitZeroGcBenchmarkTests(ITestOutputHelper output)
{
    [Fact]
    public void CompiledSagaMetadata_10kIterations_ShouldAchieveZeroGcGen2AndZeroAllocUnboxedPath()
    {
        var meta = CompiledSagaMetadata.Resolve<SagaPluginMetadataAndIlEmitTests.SampleSagaDomain>();
        var entityA = new SagaPluginMetadataAndIlEmitTests.SampleSagaDomain
        {
            Id = Guid.CreateVersion7(),
            VersionId = 7,
            PhoneNumber = "0901234567",
            Balance = 1000,
            Nickname = "bench",
            Status = SagaPluginMetadataAndIlEmitTests.ESampleStatus.Active,
            PayloadBytes = [1, 2, 3],
            MemBytes = new byte[] { 4, 5, 6 },
            Tags = [1, 2],
            PublicNote = "note"
        };
        var entityB = entityA with { };
        entityB.PublicNote = "note";

        var deltas = new List<SagaFieldDelta>(16);
        int colCount = meta.Columns.Count;

        // Warm-up (JIT + DynamicMethod)
        for (int i = 0; i < 100; i++)
        {
            var buf = ArrayPool<object?>.Shared.Rent(colCount);
            meta.ExtractPooledRow(entityA, buf);
            ArrayPool<object?>.Shared.Return(buf, clearArray: true);
            deltas.Clear();
            meta.ExtractDeltas(entityA, entityB, deltas);
            _ = meta.GetUnboxedNumericVersion(entityA);
        }

        // 1. Pooled driver boundary benchmark (10,000 iterations)
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        int gen0BeforePooled = GC.CollectionCount(0);
        int gen1BeforePooled = GC.CollectionCount(1);
        int gen2BeforePooled = GC.CollectionCount(2);
        long allocBeforePooled = GC.GetAllocatedBytesForCurrentThread();

        var swPooled = Stopwatch.StartNew();
        for (int i = 0; i < 10_000; i++)
        {
            var buf = ArrayPool<object?>.Shared.Rent(colCount);
            meta.ExtractPooledRow(entityA, buf);
            ArrayPool<object?>.Shared.Return(buf, clearArray: false);
        }
        swPooled.Stop();

        long allocPooled = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - allocBeforePooled);
        int gen0DeltaPooled = GC.CollectionCount(0) - gen0BeforePooled;
        int gen1DeltaPooled = GC.CollectionCount(1) - gen1BeforePooled;
        int gen2DeltaPooled = GC.CollectionCount(2) - gen2BeforePooled;
        double pooledOpsSec = 10_000.0 / Math.Max(0.0001, swPooled.Elapsed.TotalSeconds);
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"[BENCH] Suite=CompiledSagaMetadata_PooledRow Iterations=10000 OpsPerSec={pooledOpsSec:F0} Gen0={gen0DeltaPooled} Gen1={gen1DeltaPooled} Gen2={gen2DeltaPooled} ExactAllocBytes={allocPooled}"));

        Assert.Equal(0, gen2DeltaPooled);
        Assert.True(pooledOpsSec > 10_000, $"Pooled throughput {pooledOpsSec:N0} ops/sec was below 10,000 ops/sec.");

        // 2. Pure Zero-Alloc unboxed IL path benchmark (10,000 iterations)
        long sink = 0;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        int gen0BeforeZero = GC.CollectionCount(0);
        int gen1BeforeZero = GC.CollectionCount(1);
        int gen2BeforeZero = GC.CollectionCount(2);
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();

        var swZero = Stopwatch.StartNew();
        for (int i = 0; i < 10_000; i++)
        {
            deltas.Clear();
            meta.ExtractDeltas(entityA, entityB, deltas);
            sink += meta.GetUnboxedNumericVersion(entityA);
        }
        swZero.Stop();

        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        int gen0DeltaZero = GC.CollectionCount(0) - gen0BeforeZero;
        int gen1DeltaZero = GC.CollectionCount(1) - gen1BeforeZero;
        int gen2DeltaZero = GC.CollectionCount(2) - gen2BeforeZero;
        long exactAlloc = allocAfter - allocBefore;
        double zeroOpsSec = 10_000.0 / Math.Max(0.0001, swZero.Elapsed.TotalSeconds);

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"[BENCH] Suite=CompiledSagaMetadata_UnboxedZeroAlloc Iterations=10000 OpsPerSec={zeroOpsSec:F0} Gen0={gen0DeltaZero} Gen1={gen1DeltaZero} Gen2={gen2DeltaZero} ExactAllocBytes={exactAlloc} Sink={sink}"));

        Assert.Equal(0, gen2DeltaZero);
        Assert.Equal(0L, exactAlloc);
        Assert.True(zeroOpsSec > 10_000, $"Zero-alloc throughput {zeroOpsSec:N0} ops/sec was below 10,000 ops/sec.");
    }
}
