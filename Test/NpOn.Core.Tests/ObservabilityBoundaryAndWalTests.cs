using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.RegularExpressions;
using Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.Saga;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.HeaderConfig;
using Common.Infrastructures.NpOn.KafkaExtCm.Events;
using Common.Infrastructures.NpOn.KafkaExtCm.Senders;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NpOn.CommonGrpcCall;
using NpgsqlTypes;
using NpOn.Core.Tests.Infrastructure;

namespace NpOn.Core.Tests;

public sealed class ObservabilityBoundaryAndWalTests
{
    private static readonly string[] DisallowedControllerDbTokens =
    [
        "Npgsql", "SqlConnection", "MySqlConnector", "MySqlConnection",
        "ClickHouse", "Cassandra", "MongoDB.Driver", "DuckDB",
        "Sqlite", "YugaByte", "Elastic", "Neo4j",
        "PostgresFactory", "MssqlFactory", "CassandraFactory", "MySqlFactory",
        "ClickHouseFactory", "MongoDbFactory", "DuckDbFactory", "YugaByteFactory"
    ];

    [Fact]
    public void TraceContext_TraceparentParseFormat_And_CorrelationId_ShouldFollowW3cAndNpFormat()
    {
        const string validTraceId = "4bf92f3577b34da6a3ce929d0e0e4736";
        const string validSpanId = "00f067aa0ba902b7";
        string traceparent = $"00-{validTraceId}-{validSpanId}-01";

        Assert.True(TraceContext.TryParseTraceparent(traceparent, out string parsedTrace, out string parsedSpan));
        Assert.Equal(validTraceId, parsedTrace);
        Assert.Equal(validSpanId, parsedSpan);

        string formatted = TraceContext.FormatTraceparent(parsedTrace, parsedSpan);
        Assert.Equal(traceparent, formatted);

        // Invalid / all-zero traceparent rejection
        Assert.False(TraceContext.TryParseTraceparent(null, out _, out _));
        Assert.False(TraceContext.TryParseTraceparent("not-a-traceparent", out _, out _));
        Assert.False(TraceContext.TryParseTraceparent("00-00000000000000000000000000000000-00f067aa0ba902b7-01", out _, out _));
        Assert.False(TraceContext.TryParseTraceparent($"00-{validTraceId}-0000000000000000-01", out _, out _));
        Assert.False(TraceContext.TryParseTraceparent($"00-zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz-{validSpanId}-01", out _, out _));

        // CorrelationId NP-yyyyMMdd-HHmmss-XXXXXX format
        string corrId = TraceContext.GenerateCorrelationId();
        Assert.Matches(@"^NP-\d{8}-\d{6}-[A-HJ-NP-Z2-9]{6}$", corrId);

        string customCorrId = TraceContext.GenerateCorrelationId("SSO");
        Assert.Matches(@"^SSO-\d{8}-\d{6}-[A-HJ-NP-Z2-9]{6}$", customCorrId);
    }

    [Fact]
    public async Task TraceContext_AsyncLocalIsolation_And_MarkSystemError_ShouldNotLeakAcrossParallelFlows()
    {
        const int parallelCount = 32;

        var tasks = Enumerable.Range(0, parallelCount).Select(async idx =>
        {
            string expectedTraceId = TraceContext.GenerateTraceId();
            string expectedCorrId = $"NP-20261211-000000-T{idx:D5}";
            string expectedAccountId = $"acc-{idx}";

            using (TraceContext.BeginScope(
                       explicitTraceId: expectedTraceId,
                       explicitCorrelationId: expectedCorrId,
                       accountId: expectedAccountId,
                       clientIp: $"10.0.0.{idx}",
                       processUid: $"proc-{idx}"))
            {
                Assert.False(TraceContext.HasSystemError);
                await Task.Delay(Random.Shared.Next(5, 25));

                if (idx % 2 == 0)
                {
                    TraceContext.MarkSystemError($"ERR_{idx}", $"Failure in flow {idx}");
                }

                await Task.Yield();

                Assert.Equal(expectedTraceId, TraceContext.CurrentTraceId);
                Assert.Equal(expectedCorrId, TraceContext.CurrentCorrelationId);
                Assert.Equal(expectedAccountId, TraceContext.CurrentAccountId);
                Assert.Equal($"10.0.0.{idx}", TraceContext.CurrentClientIp);
                Assert.Equal($"proc-{idx}", TraceContext.CurrentProcessUid);

                if (idx % 2 == 0)
                {
                    Assert.True(TraceContext.HasSystemError);
                    Assert.Equal($"ERR_{idx}", TraceContext.LastSystemErrorCode);
                    Assert.Equal($"Failure in flow {idx}", TraceContext.LastSystemErrorMessage);
                }
                else
                {
                    Assert.False(TraceContext.HasSystemError);
                    Assert.Equal(string.Empty, TraceContext.LastSystemErrorCode);
                    Assert.Equal(string.Empty, TraceContext.LastSystemErrorMessage);
                }
            }

            Assert.Null(TraceContext.Current);
            Assert.False(TraceContext.HasSystemError);
        });

        await Task.WhenAll(tasks);
    }

    [Fact]
    public async Task NdjsonWalFallbackSink_SpoolsOnOutage_AndReplaysWithZeroLogLossAfterRecovery()
    {
        string tempWalDir = Path.Combine(Path.GetTempPath(), $"npon-wal-test-{Guid.NewGuid():N}");
        try
        {
            var options = new TrackerPipelineOptions
            {
                Enabled = true,
                ServiceName = "AccountService",
                EnableWalFallback = true,
                WalDirectory = tempWalDir,
                MaxWalFiles = 50
            };

            var sink = new NdjsonWalFallbackSink(options, NullLogger<NdjsonWalFallbackSink>.Instance);

            var errorBatch = Enumerable.Range(0, 15).Select(i => new TrackerTelemetryRecord
            {
                TraceId = $"trace-err-{i:D3}",
                CorrelationId = $"NP-20261211-000001-E{i:D5}",
                ServiceName = "AccountService",
                ActionName = "POST /api/login",
                SeverityBucket = ETrackerPipelineSeverity.Error,
                Level = ETrackerPipelineLogLevel.Error,
                StatusCode = StatusCodes.Status500InternalServerError,
                IsSuccess = false,
                Message = $"Outage error #{i}",
                Attributes = new Dictionary<string, string> { ["idx"] = i.ToString() }
            }).ToList();

            var warningBatch = Enumerable.Range(0, 10).Select(i => new TrackerTelemetryRecord
            {
                TraceId = $"trace-warn-{i:D3}",
                CorrelationId = $"NP-20261211-000002-W{i:D5}",
                ServiceName = "AccountService",
                ActionName = "POST /api/token/refresh",
                SeverityBucket = ETrackerPipelineSeverity.Warning,
                Level = ETrackerPipelineLogLevel.Warning,
                StatusCode = StatusCodes.Status401Unauthorized,
                IsSuccess = false,
                HasWarning = true,
                Message = $"Outage warning #{i}"
            }).ToList();

            Assert.True(await sink.WriteFallbackBatchAsync(ETrackerPipelineSeverity.Error, errorBatch));
            Assert.True(await sink.WriteFallbackBatchAsync(ETrackerPipelineSeverity.Warning, warningBatch));

            string[] spooledFiles = Directory.GetFiles(tempWalDir, "wal_*.ndjson");
            Assert.Equal(2, spooledFiles.Length);

            // Phase 1: Tracker still down -> replay fails and MUST retain WAL files on disk
            int replayedWhileDown = await sink.ReplayPendingAsync(
                (_, _, _) => Task.FromResult(false),
                maxFilesPerCycle: 10);

            Assert.Equal(0, replayedWhileDown);
            Assert.Equal(2, Directory.GetFiles(tempWalDir, "wal_*.ndjson").Length);

            // Phase 2: Tracker recovers -> replay ships all 25 records with 0% loss and deletes WAL segments
            var replayedRecords = new List<(ETrackerPipelineSeverity Severity, TrackerTelemetryRecord Record)>();
            int replayedAfterRecovery = await sink.ReplayPendingAsync(
                (sev, batch, _) =>
                {
                    foreach (var rec in batch)
                        replayedRecords.Add((sev, rec));
                    return Task.FromResult(true);
                },
                maxFilesPerCycle: 10);

            Assert.Equal(25, replayedAfterRecovery);
            Assert.Equal(25, replayedRecords.Count);
            Assert.Empty(Directory.GetFiles(tempWalDir, "wal_*.ndjson"));

            var replayedTraceIds = replayedRecords.Select(x => x.Record.TraceId).ToHashSet(StringComparer.Ordinal);
            foreach (var original in errorBatch.Concat(warningBatch))
            {
                Assert.Contains(original.TraceId, replayedTraceIds);
            }

            var firstError = replayedRecords.First(x => x.Record.TraceId == "trace-err-000");
            Assert.Equal(ETrackerPipelineSeverity.Error, firstError.Severity);
            Assert.Equal("NP-20261211-000001-E00000", firstError.Record.CorrelationId);
            Assert.Equal("0", firstError.Record.Attributes?["idx"]);
        }
        finally
        {
            if (Directory.Exists(tempWalDir))
                Directory.Delete(tempWalDir, recursive: true);
        }
    }

    [Fact]
    public void TrackerClientMetrics_ExposesPrometheusFormat_LatencyBuckets_WalAndSagaCounters()
    {
        var metrics = new TrackerClientMetrics(new TrackerPipelineOptions
        {
            Enabled = true,
            ServiceName = "SSO"
        });

        metrics.TrackRequest(isGrpc: false, ETrackerPipelineSeverity.Normal, 12.5);
        metrics.TrackRequest(isGrpc: false, ETrackerPipelineSeverity.Warning, 350.0);
        metrics.TrackRequest(isGrpc: false, ETrackerPipelineSeverity.Error, 2500.0);
        metrics.TrackRequest(isGrpc: true, ETrackerPipelineSeverity.Normal, 4.2);

        metrics.TrackAppLog(ETrackerPipelineSeverity.Warning);
        metrics.TrackAppLog(ETrackerPipelineSeverity.Error);
        metrics.TrackEnqueued(10);
        metrics.TrackDropped(2);
        metrics.TrackFlushed(8);
        metrics.TrackFlushError();
        metrics.TrackFallbackSpool(5);
        metrics.TrackWalReplayed(5);
        metrics.TrackSagaEvent(nameof(ESagaTelemetryStage.CommitSucceeded));
        metrics.TrackSagaEvent(nameof(ESagaTelemetryStage.CommitSucceeded));
        metrics.TrackSagaEvent(nameof(ESagaTelemetryStage.OccConflict));

        string prom = metrics.Collect();

        Assert.Contains("# TYPE npon_service_up gauge", prom);
        Assert.Contains("npon_service_up{service=\"SSO\"} 1", prom);
        Assert.Contains("npon_service_tracker_enabled{service=\"SSO\"} 1", prom);

        Assert.Contains("npon_service_requests_total{service=\"SSO\",protocol=\"http\",severity_bucket=\"normal\"} 1", prom);
        Assert.Contains("npon_service_requests_total{service=\"SSO\",protocol=\"http\",severity_bucket=\"warning\"} 1", prom);
        Assert.Contains("npon_service_requests_total{service=\"SSO\",protocol=\"http\",severity_bucket=\"error\"} 1", prom);
        Assert.Contains("npon_service_requests_total{service=\"SSO\",protocol=\"grpc\",severity_bucket=\"normal\"} 1", prom);

        // Histogram cumulative buckets for HTTP (12.5ms, 350ms, 2500ms)
        Assert.Contains("# TYPE npon_service_request_duration_ms histogram", prom);
        Assert.Contains("npon_service_request_duration_ms_bucket{service=\"SSO\",protocol=\"http\",le=\"5\"} 0", prom);
        Assert.Contains("npon_service_request_duration_ms_bucket{service=\"SSO\",protocol=\"http\",le=\"25\"} 1", prom);
        Assert.Contains("npon_service_request_duration_ms_bucket{service=\"SSO\",protocol=\"http\",le=\"500\"} 2", prom);
        Assert.Contains("npon_service_request_duration_ms_bucket{service=\"SSO\",protocol=\"http\",le=\"5000\"} 3", prom);
        Assert.Contains("npon_service_request_duration_ms_bucket{service=\"SSO\",protocol=\"http\",le=\"+Inf\"} 3", prom);
        Assert.Contains("npon_service_request_duration_ms_count{service=\"SSO\",protocol=\"http\"} 3", prom);
        Assert.Contains("npon_service_request_duration_ms_bucket{service=\"SSO\",protocol=\"grpc\",le=\"5\"} 1", prom);

        // App logs, channel, WAL fallback/replay, and Saga counters
        Assert.Contains("npon_service_app_logs_total{service=\"SSO\",severity_bucket=\"warning\"} 1", prom);
        Assert.Contains("npon_service_app_logs_total{service=\"SSO\",severity_bucket=\"error\"} 1", prom);
        Assert.Contains("npon_service_tracker_enqueued_total{service=\"SSO\"} 10", prom);
        Assert.Contains("npon_service_tracker_dropped_total{service=\"SSO\"} 2", prom);
        Assert.Contains("npon_service_tracker_flushed_total{service=\"SSO\"} 8", prom);
        Assert.Contains("npon_service_tracker_flush_errors_total{service=\"SSO\"} 1", prom);
        Assert.Contains("npon_service_tracker_fallback_total{service=\"SSO\",sink=\"ndjson_wal\"} 5", prom);
        Assert.Contains("npon_service_tracker_wal_replayed_total{service=\"SSO\"} 5", prom);
        Assert.Contains("npon_service_saga_events_total{service=\"SSO\",stage=\"CommitSucceeded\"} 2", prom);
        Assert.Contains("npon_service_saga_events_total{service=\"SSO\",stage=\"OccConflict\"} 1", prom);
    }

    [Fact]
    public async Task TrackerSagaTelemetryObserver_CorrelatesCommitOccOutboxInboxAndAuditUnderExactTraceId()
    {
        var spyPublisher = new SpyTrackerLogPublisher();
        var options = new TrackerPipelineOptions { Enabled = true, ServiceName = "AccountService" };
        var metrics = new TrackerClientMetrics(options);
        var observer = new TrackerSagaTelemetryObserver(spyPublisher, options, metrics);

        string expectedTraceId = TraceContext.GenerateTraceId();
        string expectedCorrId = TraceContext.GenerateCorrelationId("ACC");
        Guid sagaId = Guid.CreateVersion7();

        using (TraceContext.BeginScope(
                   explicitTraceId: expectedTraceId,
                   explicitCorrelationId: expectedCorrId,
                   accountId: "acc-saga-42",
                   clientIp: "10.10.0.5"))
        {
            Assert.Equal(expectedTraceId, observer.CurrentTraceId);
            Assert.Equal(expectedCorrId, observer.CurrentCorrelationId);

            // 1. CommitSucceeded
            observer.Observe(new SagaTelemetryEvent(
                ESagaTelemetryStage.CommitSucceeded, "account_info", "acc-42", "SagaMerge",
                sagaId, null, null, IsSuccess: true, IsWarning: false, DurationMs: 8.5, AffectedRows: 1));

            // 2. OccConflict
            observer.Observe(new SagaTelemetryEvent(
                ESagaTelemetryStage.OccConflict, "account_info", "acc-42", "SagaMerge",
                sagaId, null, null, IsSuccess: false, IsWarning: true, DurationMs: 4.1,
                ErrorCode: EErrorCode.ConcurrencyConflict.ToString(), ErrorMessage: "Version mismatch"));

            // 3. Outbox stages (Enqueued, TransientFailure, DeadLetter)
            observer.Observe(new SagaTelemetryEvent(
                ESagaTelemetryStage.OutboxEnqueued, "account_info", "acc-42", "AccountUpdated",
                sagaId, null, null, IsSuccess: true, IsWarning: false, DurationMs: 1.2, AffectedRows: 1));
            observer.Observe(new SagaTelemetryEvent(
                ESagaTelemetryStage.OutboxTransientFailure, "account_info", "acc-42", "AccountUpdated",
                sagaId, null, null, IsSuccess: false, IsWarning: true, DurationMs: 3.3,
                ErrorCode: EErrorCode.OutboxRelayTransientFailure.ToString(), ErrorMessage: "Broker nack"));
            observer.Observe(new SagaTelemetryEvent(
                ESagaTelemetryStage.OutboxDeadLetter, "account_info", "acc-42", "AccountUpdated",
                sagaId, null, null, IsSuccess: false, IsWarning: false, DurationMs: 6.4,
                ErrorCode: EErrorCode.OutboxRelayMaxRetriesExceeded.ToString(), ErrorMessage: "Max retries"));

            // 4. Inbox stage
            observer.Observe(new SagaTelemetryEvent(
                ESagaTelemetryStage.InboxApplied, "account_info", "acc-42", "AccountUpdated",
                sagaId, null, null, IsSuccess: true, IsWarning: false, DurationMs: 2.0, AffectedRows: 1));

            // 5. Real SagaAuditFlushWorker outage -> recovery emitting AuditSinkOutage & MergeDeltaAudited
            using var auditChannel = new SagaAuditChannel(16);
            var pgStub = new TogglePostgresAuditStub { ShouldFail = true };
            var flushOptions = new SagaAuditFlushOptions { MaxBatchSize = 10, SkipNoOpAudits = false };
            using var flushWorker = new SagaAuditFlushWorker(
                auditChannel,
                [new PostgresSagaAuditSink(pgStub, flushOptions)],
                options: flushOptions,
                telemetryObserver: observer);

            auditChannel.TryWrite(new SagaAuditBatch([
                new SagaEntityAudit
                {
                    SagaId = sagaId,
                    EntityTypeName = "account_info",
                    CompositeKey = "acc-42",
                    OperationType = EMergeClassification.Updated,
                    FromVersion = 1,
                    ToVersion = 2,
                    ChangedFieldsJson = "{\"status\":\"ACTIVE\"}"
                }
            ]));

            var failFlush = await flushWorker.FlushOnceWithResultAsync();
            Assert.False(failFlush.Status);
            Assert.Equal(EErrorCode.AuditSinkPartialFailure, failFlush.ErrorCode);

            pgStub.ShouldFail = false;
            var okFlush = await flushWorker.FlushOnceWithResultAsync();
            Assert.True(okFlush.Status);
            Assert.Equal(1, okFlush.FlushedCount);
        }

        Assert.Equal(8, spyPublisher.Records.Count);
        Assert.All(spyPublisher.Records, rec =>
        {
            Assert.Equal(expectedTraceId, rec.TraceId);
            Assert.Equal(expectedCorrId, rec.CorrelationId);
            Assert.Equal("NpOn.Saga", rec.Source);
            Assert.Equal(sagaId.ToString(), rec.ProcessUid);
        });

        var occRec = spyPublisher.Records.Single(r => r.Attributes?["saga.stage"] == nameof(ESagaTelemetryStage.OccConflict));
        Assert.Equal(ETrackerPipelineSeverity.Warning, occRec.SeverityBucket);
        Assert.Equal(StatusCodes.Status409Conflict, occRec.StatusCode);

        var dlqRec = spyPublisher.Records.Single(r => r.Attributes?["saga.stage"] == nameof(ESagaTelemetryStage.OutboxDeadLetter));
        Assert.Equal(ETrackerPipelineSeverity.Error, dlqRec.SeverityBucket);
        Assert.Equal(StatusCodes.Status500InternalServerError, dlqRec.StatusCode);

        var auditOutageRec = spyPublisher.Records.Single(r => r.Attributes?["saga.stage"] == nameof(ESagaTelemetryStage.AuditSinkOutage));
        Assert.Equal(ETrackerPipelineSeverity.Warning, auditOutageRec.SeverityBucket);

        var auditOkRec = spyPublisher.Records.Single(r => r.Attributes?["saga.stage"] == nameof(ESagaTelemetryStage.MergeDeltaAudited));
        Assert.Equal(ETrackerPipelineSeverity.Normal, auditOkRec.SeverityBucket);
        Assert.Equal(ETrackerPipelineCategory.DbCommand, auditOkRec.Category);
        Assert.Equal("1", auditOkRec.Attributes?["saga.affected_rows"]);

        string prom = metrics.Collect();
        Assert.Contains("npon_service_saga_events_total{service=\"AccountService\",stage=\"CommitSucceeded\"} 1", prom);
        Assert.Contains("npon_service_saga_events_total{service=\"AccountService\",stage=\"OccConflict\"} 1", prom);
        Assert.Contains("npon_service_saga_events_total{service=\"AccountService\",stage=\"OutboxDeadLetter\"} 1", prom);
        Assert.Contains("npon_service_saga_events_total{service=\"AccountService\",stage=\"AuditSinkOutage\"} 1", prom);
        Assert.Contains("npon_service_saga_events_total{service=\"AccountService\",stage=\"MergeDeltaAudited\"} 1", prom);
    }

    [Fact]
    public void SensitiveDataMasker_MasksBearerJwtTokens_InPayloadsAndHeaders()
    {
        const string fakeJwt = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c";
        string rawError = $"Upstream rejected header Bearer {fakeJwt} during auth check";

        string maskedText = SensitiveDataMasker.MaskPayload(rawError);
        Assert.Contains("Bearer ***", maskedText);
        Assert.DoesNotContain(fakeJwt, maskedText);

        var headers = new Dictionary<string, string>
        {
            ["Authorization"] = $"Bearer {fakeJwt}",
            ["X-Api-Key"] = "sk-live-99999",
            ["X-Trace-Id"] = "4bf92f3577b34da6a3ce929d0e0e4736"
        };
        var maskedHeaders = SensitiveDataMasker.MaskHeaders(headers);
        Assert.Equal("***", maskedHeaders["Authorization"]);
        Assert.Equal("***", maskedHeaders["X-Api-Key"]);
        Assert.Equal("4bf92f3577b34da6a3ce929d0e0e4736", maskedHeaders["X-Trace-Id"]);
    }

    [Fact]
    public void ArchitectureAndDiBoundary_MiddlewareMustBeSingletonSafe_AndSsoMustHaveZeroDbDrivers()
    {
        // 1. Verify TrackerGatewayLoggingMiddleware constructor takes ONLY Singleton-safe parameters (no Captive Dependencies)
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTrackerLogPipeline(opts => opts.ServiceName = "BoundaryTest");

        var descriptorByType = services
            .GroupBy(d => d.ServiceType)
            .ToDictionary(g => g.Key, g => g.Last().Lifetime);

        var middlewareCtors = typeof(TrackerGatewayLoggingMiddleware).GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        Assert.Single(middlewareCtors);

        foreach (ParameterInfo param in middlewareCtors[0].GetParameters())
        {
            Type pType = param.ParameterType;
            if (pType == typeof(RequestDelegate))
                continue;

            bool isOpenGenericSingleton = pType.IsGenericType &&
                                          descriptorByType.TryGetValue(pType.GetGenericTypeDefinition(), out var openLifetime) &&
                                          openLifetime == ServiceLifetime.Singleton;

            bool isExactSingleton = descriptorByType.TryGetValue(pType, out var exactLifetime) &&
                                    exactLifetime == ServiceLifetime.Singleton;

            Assert.True(
                isExactSingleton || isOpenGenericSingleton,
                $"Captive Dependency violation: TrackerGatewayLoggingMiddleware constructor parameter '{param.Name}' of type '{pType.Name}' is NOT registered as Singleton.");
        }

        // Also verify TrackerGrpcLoggingInterceptor constructor parameters are strictly Singleton-safe
        var interceptorCtors = typeof(TrackerGrpcLoggingInterceptor).GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        Assert.Single(interceptorCtors);
        foreach (ParameterInfo param in interceptorCtors[0].GetParameters())
        {
            Type pType = param.ParameterType;
            if (pType == typeof(IHttpContextAccessor))
                continue; // IHttpContextAccessor is always Singleton when registered via AddHttpContextAccessor

            bool isOpenGenericSingleton = pType.IsGenericType &&
                                          descriptorByType.TryGetValue(pType.GetGenericTypeDefinition(), out var openLifetime) &&
                                          openLifetime == ServiceLifetime.Singleton;
            bool isExactSingleton = descriptorByType.TryGetValue(pType, out var exactLifetime) &&
                                    exactLifetime == ServiceLifetime.Singleton;

            Assert.True(
                isExactSingleton || isOpenGenericSingleton,
                $"Captive Dependency violation: TrackerGrpcLoggingInterceptor constructor parameter '{param.Name}' of type '{pType.Name}' is NOT registered as Singleton.");
        }

        // 2. Verify Controllers/NpOn.SSO has zero DB driver references across .cs and .csproj files
        string repoRoot = LiveTestEndpoints.FindRepoRoot();
        string ssoDir = Path.Combine(repoRoot, "Controllers", "NpOn.SSO");
        Assert.True(Directory.Exists(ssoDir), $"SSO directory not found at {ssoDir}");

        var ssoFiles = Directory.GetFiles(ssoDir, "*.*", SearchOption.AllDirectories)
            .Where(p => (p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.NotEmpty(ssoFiles);
        foreach (string file in ssoFiles)
        {
            string content = File.ReadAllText(file);
            foreach (string token in DisallowedControllerDbTokens)
            {
                Assert.False(
                    Regex.IsMatch(content, $@"\b{Regex.Escape(token)}\b"),
                    $"Gateway boundary violation in '{file}': forbidden DB driver reference '{token}'.");
            }
        }

        // 3. Verify Common/** projects never reference MicroServices/**
        string commonDir = Path.Combine(repoRoot, "Common");
        var commonCsprojs = Directory.GetFiles(commonDir, "*.csproj", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (string csproj in commonCsprojs)
        {
            string xml = File.ReadAllText(csproj);
            Assert.False(
                xml.Contains("MicroServices", StringComparison.OrdinalIgnoreCase),
                $"Inward dependency violation in '{csproj}': Common layer must never reference MicroServices.");
        }

        // 4. Verify new observability & Saga telemetry enums have ASCII English [Display(Name = "...")]
        Type[] observabilityEnums =
        [
            typeof(ESagaTelemetryStage),
            typeof(ETrackerPipelineSeverity),
            typeof(ETrackerPipelineCategory),
            typeof(ETrackerPipelineLogLevel),
            typeof(ETrackerPipelineLogType)
        ];

        foreach (Type enumType in observabilityEnums)
        {
            foreach (FieldInfo field in enumType.GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                var display = field.GetCustomAttribute<DisplayAttribute>();
                Assert.NotNull(display);
                Assert.False(string.IsNullOrWhiteSpace(display!.Name), $"{enumType.Name}.{field.Name} requires [Display(Name=...)].");
                Assert.True(display.Name!.All(ch => ch <= 127), $"{enumType.Name}.{field.Name} Display.Name must be ASCII English.");
            }
        }
    }

    [Fact]
    public void SensitiveDataMasker_MasksOtpPinPasswdPasscodePrivateKey_AndEscapedJson()
    {
        string rawJson = """
            {"otp":"123456","pin":9876,"passwd":"p1","passcode":"pc2","private_key":"-----BEGIN KEY-----","username":"alice"}
            """;
        string maskedJson = SensitiveDataMasker.MaskPayload(rawJson, "application/json");
        Assert.DoesNotContain("123456", maskedJson);
        Assert.DoesNotContain("9876", maskedJson);
        Assert.DoesNotContain("\"p1\"", maskedJson);
        Assert.DoesNotContain("\"pc2\"", maskedJson);
        Assert.DoesNotContain("BEGIN KEY", maskedJson);
        Assert.Contains("alice", maskedJson);

        string escapedJson = "{\"payload\":\"{\\\"otp\\\":\\\"654321\\\",\\\"pin\\\":\\\"4321\\\",\\\"private_key\\\":\\\"secret-pem\\\"}\"}";
        string maskedEscaped = SensitiveDataMasker.MaskPayload(escapedJson);
        Assert.DoesNotContain("654321", maskedEscaped);
        Assert.DoesNotContain("4321", maskedEscaped);
        Assert.DoesNotContain("secret-pem", maskedEscaped);

        string queryStr = "user=alice&otp=111222&pin=3334&passwd=pw9&passcode=pc9&private_key=k9";
        string maskedQuery = SensitiveDataMasker.MaskQueryString(queryStr);
        Assert.DoesNotContain("111222", maskedQuery);
        Assert.DoesNotContain("3334", maskedQuery);
        Assert.DoesNotContain("pw9", maskedQuery);
        Assert.DoesNotContain("pc9", maskedQuery);
        Assert.DoesNotContain("k9", maskedQuery);
        Assert.Contains("user=alice", maskedQuery);
    }

    [Fact]
    public void GrpcInterceptorBase_AddCallerMetadata_MergesCallerHeadersInsteadOfOverwriting()
    {
        var headerConfig = new GrpcHeaderConfig(
            EGrpcEndUseType.ExternalServer,
            new Dictionary<string, string>
            {
                ["x-service-origin"] = "sso-gateway",
                ["x-caller-host"] = "default-host"
            });

        var interceptor = new TestHeaderCaptureInterceptor(headerConfig);
        var callerHeaders = new Metadata
        {
            { "x-custom-trace", "trace-xyz" },
            { "x-caller-host", "override-host" }
        };

        var method = new Method<string, string>(
            MethodType.Unary,
            "TestService",
            "Ping",
            Marshallers.StringMarshaller,
            Marshallers.StringMarshaller);

        var ctx = new ClientInterceptorContext<string, string>(
            method,
            "localhost",
            new CallOptions(headers: callerHeaders));

        Metadata? capturedHeaders = null;
        interceptor.AsyncUnaryCall("req", ctx, (req, c) =>
        {
            capturedHeaders = c.Options.Headers;
            return new AsyncUnaryCall<string>(
                Task.FromResult("ok"),
                Task.FromResult(new Metadata()),
                () => Status.DefaultSuccess,
                () => [],
                () => { });
        });

        Assert.NotNull(capturedHeaders);
        Assert.Equal("sso-gateway", capturedHeaders!.GetValue("x-service-origin"));
        Assert.Equal("trace-xyz", capturedHeaders.GetValue("x-custom-trace"));
        Assert.Equal("override-host", capturedHeaders.GetValue("x-caller-host"));
    }

    [Fact]
    public void KafkaProducer_ResolveTopicName_RoutesByKafkaTopicHeaderAndSeverityEventType()
    {
        var headerEvent = new KafkaEvent<TestKafkaPayload>
        {
            EventType = "anything",
            Headers = new Dictionary<string, string> { ["kafka_topic"] = "npon.logs.warning" }
        };
        Assert.Equal("npon.logs.warning", KafkaProducer.ResolveTopicName(headerEvent, "npon.logs.normal", "fallback"));

        var errorEvent = new KafkaEvent<TestKafkaPayload> { EventType = "GatewayErrorEvent" };
        Assert.Equal("npon.logs.error", KafkaProducer.ResolveTopicName(errorEvent, "npon.logs.normal", "fallback"));

        var warnEvent = new KafkaEvent<TestKafkaPayload> { EventType = "WarningAuditEvent" };
        Assert.Equal("npon.logs.warning", KafkaProducer.ResolveTopicName(warnEvent, "npon.logs.error", "fallback"));

        var normalEvent = new KafkaEvent<TestKafkaPayload> { EventType = "npon.logs.normal" };
        Assert.Equal("npon.logs.normal", KafkaProducer.ResolveTopicName(normalEvent, "npon.logs.error", "fallback"));
    }

    [Fact]
    public void TrackerLogChannelPublisher_DropOldestEviction_IncrementsMetricsAndDroppedCount()
    {
        var metrics = new TrackerClientMetrics(new TrackerPipelineOptions { ServiceName = "DropTest", Enabled = true });
        var publisher = new TrackerLogChannelPublisher(errorCapacity: 2, warningCapacity: 2, normalCapacity: 2, metrics: metrics);

        for (int i = 0; i < 5; i++)
        {
            publisher.TryPublish(new TrackerTelemetryRecord
            {
                TraceId = $"err-{i}",
                SeverityBucket = ETrackerPipelineSeverity.Error,
                Level = ETrackerPipelineLogLevel.Error,
                Message = $"e{i}"
            });
            publisher.TryPublish(new TrackerTelemetryRecord
            {
                TraceId = $"warn-{i}",
                SeverityBucket = ETrackerPipelineSeverity.Warning,
                Level = ETrackerPipelineLogLevel.Warning,
                Message = $"w{i}"
            });
        }

        Assert.Equal(3, publisher.GetDroppedCount(ETrackerPipelineSeverity.Error));
        Assert.Equal(3, publisher.GetDroppedCount(ETrackerPipelineSeverity.Warning));

        string promText = metrics.Collect();
        Assert.Contains("npon_service_tracker_dropped_total{service=\"DropTest\"} 6", promText);
    }

    private sealed record TestKafkaPayload : CommonMessageContent;

    private sealed class TestHeaderCaptureInterceptor(GrpcHeaderConfig headerConfig)
        : GrpcInterceptorBase(NullLogger<GrpcInterceptorBase>.Instance, headerConfig, isUseLogUnaryCall: false)
    {
    }

    private sealed class SpyTrackerLogPublisher : ITrackerLogPublisher
    {
        public List<TrackerTelemetryRecord> Records { get; } = [];

        public bool TryPublish(TrackerTelemetryRecord record)
        {
            lock (Records)
            {
                Records.Add(record);
            }
            return true;
        }

        public long GetDroppedCount(ETrackerPipelineSeverity severity) => 0;
    }

    private sealed class TogglePostgresAuditStub : IPostgresFactoryWrapper
    {
        public bool ShouldFail { get; set; }
        public string? FactoryOptionCode => "toggle-pg";
        public EDb GetDbType() => EDb.Postgres;

        public Task<INpOnWrapperResult?> BinaryCopy(
            string tableName,
            IReadOnlyList<string> columns,
            IReadOnlyList<object?[]> rows,
            IReadOnlyList<NpgsqlDbType>? columnTypes = null,
            CancellationToken cancellationToken = default)
        {
            var res = new NpOnWrapperResult();
            if (ShouldFail)
                res.SetFail("Simulated PG audit sink outage");
            else
                res.SetSuccess();
            return Task.FromResult<INpOnWrapperResult?>(res);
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
}
