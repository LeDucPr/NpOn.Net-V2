using Common.Extensions.NpOn.BaseDbFactory.CommandBuilders;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.Saga;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using NpgsqlTypes;
using Xunit;

namespace NpOn.Core.Tests;

public sealed class SagaAuditFlushWorkerUnitTests
{
    private sealed class StubPostgresFactory : IPostgresFactoryWrapper
    {
        public bool ShouldFail { get; set; }
        public List<(string Table, IReadOnlyList<string> Columns, IReadOnlyList<object?[]> Rows, IReadOnlyList<NpgsqlDbType>? Types)> FlushedBatches { get; } = [];

        public string? FactoryOptionCode => "stub-pg";
        public EDb GetDbType() => EDb.Postgres;

        public Task<INpOnWrapperResult?> BinaryCopy(
            string tableName,
            IReadOnlyList<string> columns,
            IReadOnlyList<object?[]> rows,
            IReadOnlyList<NpgsqlDbType>? columnTypes = null,
            CancellationToken cancellationToken = default)
        {
            if (ShouldFail)
            {
                var fail = new NpOnWrapperResult();
                fail.SetFail("Simulated PG outage");
                return Task.FromResult<INpOnWrapperResult?>(fail);
            }

            FlushedBatches.Add((tableName, columns, rows, columnTypes));
            var ok = new NpOnWrapperResult();
            ok.SetSuccess();
            return Task.FromResult<INpOnWrapperResult?>(ok);
        }

        public Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters) => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters) => throw new NotImplementedException();
        public Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(IEnumerable<IBaseNpOnDbCommand> commands) => throw new NotImplementedException();
        public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public IBaseNpOnDbCommand TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName) => throw new NotImplementedException();
    }

    public enum SpyClickHouseFailureMode
    {
        Succeed,
        Throw,
        ReturnFailResult
    }

    private sealed class SpyClickHouseFactory : IClickHouseFactoryWrapper
    {
        private int _callCount;

        public SpyClickHouseFailureMode FailureMode { get; set; } = SpyClickHouseFailureMode.Throw;
        public string FailResultMessage { get; set; } = "Simulated CH 503";
        public int CallCount => Volatile.Read(ref _callCount);
        public List<(string TableName, IReadOnlyList<string> Columns, IReadOnlyList<object[]> Rows)> CapturedTables { get; } = [];

        public string? FactoryOptionCode => "spy-ch";
        public EDb GetDbType() => EDb.ClickHouse;

        public Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
            where T : BaseDomain => throw new InvalidOperationException("CH down");

        public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName)
            => BulkCopy(table, tableName, CancellationToken.None);

        public Task<INpOnWrapperResult?> BulkCopy(
            INpOnTableWrapper table,
            string tableName,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _callCount);

            var columns = table.NameToIndexMap?
                .OrderBy(kv => kv.Value)
                .Select(kv => kv.Key)
                .ToArray() ?? [];
            var rows = table.RawData?
                .Select(r => (object[])r.Clone())
                .ToArray() ?? [];
            CapturedTables.Add((tableName, columns, rows));

            switch (FailureMode)
            {
                case SpyClickHouseFailureMode.Throw:
                    throw new InvalidOperationException("CH down");
                case SpyClickHouseFailureMode.ReturnFailResult:
                    var fail = new NpOnWrapperResult();
                    fail.SetFail(FailResultMessage);
                    return Task.FromResult<INpOnWrapperResult?>(fail);
                default:
                    var ok = new NpOnWrapperResult();
                    ok.SetSuccess();
                    return Task.FromResult<INpOnWrapperResult?>(ok);
            }
        }

        public Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters) => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters) => throw new NotImplementedException();
        public Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(IEnumerable<IBaseNpOnDbCommand> commands) => throw new NotImplementedException();
        public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public IBaseNpOnDbCommand TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName) => throw new NotImplementedException();
    }

    [Fact]
    public async Task FlushWorker_PartialSinkFailure_ShouldFrontRequeueInChronologicalOrderAndEmit534()
    {
        using var channel = new SagaAuditChannel(100);
        var pgStub = new StubPostgresFactory { ShouldFail = true };
        var chStub = new SpyClickHouseFactory { FailureMode = SpyClickHouseFailureMode.Throw };

        var flushOptions = new SagaAuditFlushOptions
        {
            MaxBatchSize = 10,
            EnableClickHouseArchival = true,
            ClickHouseFailOpen = true
        };
        using var worker = new SagaAuditFlushWorker(
            channel,
            [new PostgresSagaAuditSink(pgStub, flushOptions), new ClickHouseSagaAuditSink(chStub, flushOptions)],
            flushOptions);

        var a1 = new SagaEntityAudit { EntityTypeName = "orders", CompositeKey = "K1", OperationType = EMergeClassification.Inserted, FromVersion = 0, ToVersion = 1, ChangedFieldsJson = "{\"v\":1}" };
        var a2 = new SagaEntityAudit { EntityTypeName = "orders", CompositeKey = "K2", OperationType = EMergeClassification.Updated, FromVersion = 1, ToVersion = 2, ChangedFieldsJson = "{\"v\":2}" };
        var a3 = new SagaEntityAudit { EntityTypeName = "orders", CompositeKey = "K3", OperationType = EMergeClassification.Updated, FromVersion = 2, ToVersion = 3, ChangedFieldsJson = "{\"v\":3}" };

        Assert.True(channel.TryWrite(new SagaAuditBatch([a1, a2])));

        // First flush fails -> front-requeues a1, a2 with AuditSinkPartialFailure (534)
        var failResult = await worker.FlushOnceWithResultAsync();
        Assert.False(failResult.Status);
        Assert.Equal(EErrorCode.AuditSinkPartialFailure, failResult.ErrorCode);
        Assert.Equal(2, failResult.BufferedCount);
        Assert.Equal(2, worker.RetryBufferCount);
        Assert.Equal(0, chStub.CallCount);

        // New batch a3 arrives while retry buffer holds a1, a2
        Assert.True(channel.TryWrite(new SagaAuditBatch([a3])));

        // Recover PG sink -> a1, a2 MUST flush before a3; ClickHouse archival is invoked fail-open
        pgStub.ShouldFail = false;
        var okResult = await worker.FlushPendingWithResultAsync();
        Assert.True(okResult.Status);
        Assert.Equal(3, okResult.FlushedCount);
        Assert.Equal(0, worker.RetryBufferCount);

        var flushed = Assert.Single(pgStub.FlushedBatches);
        Assert.Equal("K1", flushed.Rows[0][3]);
        Assert.Equal("K2", flushed.Rows[1][3]);
        Assert.Equal("K3", flushed.Rows[2][3]);

        // Verify JSONB NpgsqlDbType is explicitly passed for changed_fields_json
        int jsonColIdx = flushed.Columns.ToList().IndexOf("changed_fields_json");
        Assert.True(jsonColIdx >= 0);
        Assert.Equal(NpgsqlDbType.Jsonb, flushed.Types![jsonColIdx]);

        // Verify ClickHouse archival was genuinely invoked in fail-open mode
        Assert.Equal(1, chStub.CallCount);
        var chCapture = Assert.Single(chStub.CapturedTables);
        Assert.Equal("saga_entity_audit", chCapture.TableName);
        Assert.Equal(3, chCapture.Rows.Count);
    }

    [Fact]
    public async Task FlushWorker_ClickHouseArchival_ShouldUseCustomTableNameAnd10ColumnsWithCoalescedJson()
    {
        using var channel = new SagaAuditChannel(100);
        var pgStub = new StubPostgresFactory();
        var chStub = new SpyClickHouseFactory { FailureMode = SpyClickHouseFailureMode.Succeed };

        var flushOptions = new SagaAuditFlushOptions
        {
            MaxBatchSize = 10,
            EnableClickHouseArchival = true,
            ClickHouseFailOpen = false,
            ClickHouseAuditTableName = "custom_olap_audit"
        };
        using var worker = new SagaAuditFlushWorker(
            channel,
            [new PostgresSagaAuditSink(pgStub, flushOptions), new ClickHouseSagaAuditSink(chStub, flushOptions)],
            flushOptions);

        var a1 = new SagaEntityAudit
        {
            EntityTypeName = "orders",
            CompositeKey = "K-NULL-JSON",
            OperationType = EMergeClassification.Inserted,
            FromVersion = 0,
            ToVersion = 1,
            ChangedFieldsJson = null,
            ActorId = string.Empty
        };
        var a2 = new SagaEntityAudit
        {
            EntityTypeName = "orders",
            CompositeKey = "K-WITH-JSON",
            OperationType = EMergeClassification.Updated,
            FromVersion = 1,
            ToVersion = 2,
            ChangedFieldsJson = "{\"amount\":42}",
            ActorId = "tester-1"
        };

        Assert.True(channel.TryWrite(new SagaAuditBatch([a1, a2])));

        var res = await worker.FlushOnceWithResultAsync();
        Assert.True(res.Status);
        Assert.Equal(2, res.FlushedCount);
        Assert.Equal(1, chStub.CallCount);

        var captured = Assert.Single(chStub.CapturedTables);
        Assert.Equal("custom_olap_audit", captured.TableName);
        Assert.Equal(
            ["saga_id", "entity_type", "key_hash", "composite_key", "operation", "from_version", "to_version", "changed_fields_json", "actor_id", "created_at"],
            captured.Columns);
        Assert.Equal(2, captured.Rows.Count);

        Assert.Equal("K-NULL-JSON", captured.Rows[0][3]);
        Assert.Equal("INSERTED", captured.Rows[0][4]);
        Assert.Equal(string.Empty, captured.Rows[0][7]);
        Assert.Equal("system", captured.Rows[0][8]);
        Assert.Equal(DateTimeKind.Utc, ((DateTime)captured.Rows[0][9]).Kind);

        Assert.Equal("K-WITH-JSON", captured.Rows[1][3]);
        Assert.Equal("UPDATED", captured.Rows[1][4]);
        Assert.Equal("{\"amount\":42}", captured.Rows[1][7]);
        Assert.Equal("tester-1", captured.Rows[1][8]);
    }

    [Fact]
    public async Task FlushWorker_ClickHouseFailOpenFalse_WhenBulkCopyThrows_ShouldPropagateWithoutPgRequeue()
    {
        using var channel = new SagaAuditChannel(100);
        var pgStub = new StubPostgresFactory();
        var chStub = new SpyClickHouseFactory { FailureMode = SpyClickHouseFailureMode.Throw };

        var flushOptions = new SagaAuditFlushOptions
        {
            MaxBatchSize = 10,
            EnableClickHouseArchival = true,
            ClickHouseFailOpen = false
        };
        using var worker = new SagaAuditFlushWorker(
            channel,
            [new PostgresSagaAuditSink(pgStub, flushOptions), new ClickHouseSagaAuditSink(chStub, flushOptions)],
            flushOptions);

        Assert.True(channel.TryWrite(new SagaAuditBatch([
            new SagaEntityAudit { EntityTypeName = "orders", CompositeKey = "K-ERR", OperationType = EMergeClassification.Inserted, FromVersion = 0, ToVersion = 1 }
        ])));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => worker.FlushOnceWithResultAsync());
        Assert.Equal("CH down", ex.Message);
        Assert.Equal(1, chStub.CallCount);
        Assert.Single(pgStub.FlushedBatches);
        Assert.Equal(0, worker.RetryBufferCount);
    }

    [Fact]
    public async Task FlushWorker_ClickHouseFailOpenFalse_WhenBulkCopyReturnsFailResult_ShouldThrow()
    {
        using var channel = new SagaAuditChannel(100);
        var pgStub = new StubPostgresFactory();
        var chStub = new SpyClickHouseFactory
        {
            FailureMode = SpyClickHouseFailureMode.ReturnFailResult,
            FailResultMessage = "Simulated CH 503"
        };

        var flushOptions = new SagaAuditFlushOptions
        {
            MaxBatchSize = 10,
            EnableClickHouseArchival = true,
            ClickHouseFailOpen = false,
            ClickHouseAuditTableName = "strict_audit"
        };
        using var worker = new SagaAuditFlushWorker(
            channel,
            [new PostgresSagaAuditSink(pgStub, flushOptions), new ClickHouseSagaAuditSink(chStub, flushOptions)],
            flushOptions);

        Assert.True(channel.TryWrite(new SagaAuditBatch([
            new SagaEntityAudit { EntityTypeName = "orders", CompositeKey = "K-FAILRES", OperationType = EMergeClassification.Inserted, FromVersion = 0, ToVersion = 1 }
        ])));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => worker.FlushOnceWithResultAsync());
        Assert.Contains("Simulated CH 503", ex.Message, StringComparison.Ordinal);
        Assert.Contains("strict_audit", ex.Message, StringComparison.Ordinal);
        Assert.Equal(1, chStub.CallCount);
        Assert.Equal(0, worker.RetryBufferCount);
    }

    [Fact]
    public async Task FlushWorker_ClickHouseFailOpenTrue_WhenBulkCopyReturnsFailResult_ShouldSucceedWithoutRequeue()
    {
        using var channel = new SagaAuditChannel(100);
        var pgStub = new StubPostgresFactory();
        var chStub = new SpyClickHouseFactory
        {
            FailureMode = SpyClickHouseFailureMode.ReturnFailResult,
            FailResultMessage = "Simulated CH 503"
        };

        var flushOptions = new SagaAuditFlushOptions
        {
            MaxBatchSize = 10,
            EnableClickHouseArchival = true,
            ClickHouseFailOpen = true
        };
        using var worker = new SagaAuditFlushWorker(
            channel,
            [new PostgresSagaAuditSink(pgStub, flushOptions), new ClickHouseSagaAuditSink(chStub, flushOptions)],
            flushOptions);

        Assert.True(channel.TryWrite(new SagaAuditBatch([
            new SagaEntityAudit { EntityTypeName = "orders", CompositeKey = "K-OPEN", OperationType = EMergeClassification.Inserted, FromVersion = 0, ToVersion = 1 }
        ])));

        var res = await worker.FlushOnceWithResultAsync();
        Assert.True(res.Status);
        Assert.Equal(1, res.FlushedCount);
        Assert.Equal(0, worker.RetryBufferCount);
        Assert.Equal(1, chStub.CallCount);
    }

    [Fact]
    public async Task FlushWorker_ClickHouseArchival_CancelledToken_ShouldThrowOperationCanceledException()
    {
        using var channel = new SagaAuditChannel(100);
        var pgStub = new StubPostgresFactory();
        var chStub = new SpyClickHouseFactory { FailureMode = SpyClickHouseFailureMode.Succeed };

        var flushOptions = new SagaAuditFlushOptions
        {
            MaxBatchSize = 10,
            EnableClickHouseArchival = true,
            ClickHouseFailOpen = true
        };
        using var worker = new SagaAuditFlushWorker(
            channel,
            [new PostgresSagaAuditSink(pgStub, flushOptions), new ClickHouseSagaAuditSink(chStub, flushOptions)],
            flushOptions);

        Assert.True(channel.TryWrite(new SagaAuditBatch([
            new SagaEntityAudit { EntityTypeName = "orders", CompositeKey = "K-CANCEL", OperationType = EMergeClassification.Inserted, FromVersion = 0, ToVersion = 1 }
        ])));

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => worker.FlushOnceWithResultAsync(cts.Token));
        Assert.Equal(0, chStub.CallCount);
    }

    [Theory]
    [InlineData("", "saga_entity_audit")]
    [InlineData("public.saga_entity_audit; DROP TABLE users--", "saga_entity_audit")]
    [InlineData("public.saga_entity_audit", "")]
    [InlineData("public.saga_entity_audit", "saga_entity_audit; DROP TABLE users--")]
    [InlineData("public.saga_entity_audit", "a.b.c")]
    public void FlushWorker_InvalidTableIdentifiers_ShouldThrowArgumentException(
        string pgTableName,
        string chTableName)
    {
        using var channel = new SagaAuditChannel(10);
        Assert.Throws<ArgumentException>(() => new SagaAuditFlushWorker(
            channel,
            [],
            options: new SagaAuditFlushOptions
            {
                AuditTableName = pgTableName,
                ClickHouseAuditTableName = chTableName
            }));
    }
}
