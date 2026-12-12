using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using System.Text;
using Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;
using Common.Applications.NpOn.CommonApplication.Extensions;
using Common.Applications.NpOn.CommonApplication.Services;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using Common.Infrastructures.NpOn.KafkaExtCm.Events;
using Common.Infrastructures.NpOn.KafkaExtCm.Senders;
using Grpc.Core;
using Grpc.Core.Interceptors;
using MicroServices.Query.Contract.NpOn.QueryServiceCommand.Commands;
using MicroServices.Query.Contract.NpOn.QueryServiceCommand.Queries;
using MicroServices.Query.Contract.NpOn.QueryServiceReadModel.ReadModels;
using MicroServices.Query.Service.NpOn.IQueryService;
using MicroServices.Tracker.Contract.NpOn.TrackerServiceCommand.Commands;
using MicroServices.Tracker.Contract.NpOn.TrackerServiceDomain.Domains;
using MicroServices.Tracker.Contract.NpOn.TrackerServiceReadModel.ReadModels;
using MicroServices.Tracker.Definitions.NpOn.TrackerEnum;
using MicroServices.Tracker.Service.NpOn.ITrackerService;
using MicroServices.Tracker.Service.NpOn.TrackerService.Services;
using MicroServices.Tracker.StorageAdapter.NpOn.TrackerStorageAdapter;
using MicroServices.Tracker.StorageAdapter.NpOn.TrackerStorageAdapter.QueryProtoClient;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace NpOn.Core.Tests;

public class TrackerLogPipelineSimulationTests
{
    [Fact]
    public async Task Simulation01_FireAndForget_1000MixedLogs_ReturnsImmediatelyAndFlushesAsyncBatches()
    {
        var queue = new TrackerLogPartitionedQueue();
        var fakeClickHouse = new FakeClickHouseFactoryWrapper();
        var fakeKafka = new FakeKafkaProducer();
        var sink = new ClickHouseKafkaTrackerLogSink(
            NullLogger<ClickHouseKafkaTrackerLogSink>.Instance,
            fakeClickHouse,
            fakeKafka);

        using var writer = new TrackerLogBatchWriterService(
            queue,
            sink,
            NullLogger<TrackerLogBatchWriterService>.Instance);

        var trackerService = new TrackerLogService(queue, NullLogger<TrackerLogService>.Instance);

        const int errorCount = 200;
        const int warningCount = 300;
        const int normalCount = 500;
        const int totalCount = errorCount + warningCount + normalCount;

        var commands = new TrackerLogAddCommand[totalCount];
        int idx = 0;

        for (int i = 0; i < errorCount; i++)
        {
            commands[idx++] = CreateCommand(
                $"err-{i}",
                ETrackerLogLevel.Error,
                ETrackerSeverityBucket.Error,
                ETrackerLogCategory.GatewayHttpRequest,
                500,
                false,
                false);
        }

        for (int i = 0; i < warningCount; i++)
        {
            commands[idx++] = CreateCommand(
                $"warn-{i}",
                ETrackerLogLevel.Warning,
                ETrackerSeverityBucket.Warning,
                ETrackerLogCategory.DbQuery,
                429,
                false,
                true);
        }

        for (int i = 0; i < normalCount; i++)
        {
            commands[idx++] = CreateCommand(
                $"norm-{i}",
                ETrackerLogLevel.Information,
                ETrackerSeverityBucket.Normal,
                ETrackerLogCategory.GrpcOutbound,
                200,
                true,
                false);
        }

        // Warm up JIT for empty + non-empty SystemLog/queue path before timing fire-and-forget enqueue.
        await trackerService.PushLogs(Array.Empty<TrackerLogAddCommand>());
        var warmupQueue = new TrackerLogPartitionedQueue();
        warmupQueue.TryEnqueue(new SystemLog(commands[0]));

        await writer.StartAsync(CancellationToken.None);

        try
        {
            var sw = Stopwatch.StartNew();
            var response = await trackerService.PushLogs(commands);
            sw.Stop();

            Assert.True(response.Status);
            Assert.Equal(totalCount, response.TotalRow);
            Assert.True(
                sw.Elapsed.TotalMilliseconds < 200.0,
                $"Expected PushLogs fire-and-forget enqueue to complete in <200ms, actual={sw.Elapsed.TotalMilliseconds:F2}ms");

            // NormalBatchIntervalMs is 2500ms; wait up to 6s for all 3 independent partition loops to flush.
            bool flushed = await WaitUntilAsync(
                () => fakeClickHouse.AddedLogs.Count >= totalCount && fakeKafka.Events.Count >= 3,
                TimeSpan.FromSeconds(6));

            Assert.True(
                flushed,
                $"Timed out waiting for async batch flush. ClickHouseCount={fakeClickHouse.AddedLogs.Count}, KafkaEvents={fakeKafka.Events.Count}");
        }
        finally
        {
            await writer.StopAsync(CancellationToken.None);
        }

        var persisted = fakeClickHouse.AddedLogs.ToArray();
        Assert.Equal(totalCount, persisted.Length);
        Assert.Equal(errorCount, persisted.Count(l => l.SeverityBucket == ETrackerSeverityBucket.Error));
        Assert.Equal(warningCount, persisted.Count(l => l.SeverityBucket == ETrackerSeverityBucket.Warning));
        Assert.Equal(normalCount, persisted.Count(l => l.SeverityBucket == ETrackerSeverityBucket.Normal));
        Assert.All(persisted, l => Assert.NotEqual(Guid.Empty, l.Id));

        var kafkaBatches = fakeKafka.Events
            .OfType<KafkaEvent<TrackerLogKafkaBatchEvent>>()
            .Select(e => e.MessageContent!)
            .ToList();

        Assert.Equal(
            errorCount,
            kafkaBatches.Where(e => e.Topic == TrackerLogPartitionChannelOptions.ErrorKafkaTopic).Sum(e => e.Count));
        Assert.Equal(
            warningCount,
            kafkaBatches.Where(e => e.Topic == TrackerLogPartitionChannelOptions.WarningKafkaTopic).Sum(e => e.Count));
        Assert.Equal(
            normalCount,
            kafkaBatches.Where(e => e.Topic == TrackerLogPartitionChannelOptions.NormalKafkaTopic).Sum(e => e.Count));
    }

    [Fact]
    public async Task Simulation02_ThreePartitionIsolation_NormalBurstShedsNormalOnly_ZeroErrorAndWarningDrops()
    {
        var queue = new TrackerLogPartitionedQueue();
        var fakeClickHouse = new FakeClickHouseFactoryWrapper();
        var fakeKafka = new FakeKafkaProducer();
        var sink = new ClickHouseKafkaTrackerLogSink(
            NullLogger<ClickHouseKafkaTrackerLogSink>.Instance,
            fakeClickHouse,
            fakeKafka);

        const int normalOverflow = 500;
        int normalBurstCount = TrackerLogPartitionChannelOptions.NormalCap + normalOverflow;
        const int errorCount = 250;
        const int warningCount = 250;

        // Flood Normal channel past NormalCap (50,000) while interleaving Error & Warning logs before starting the writer.
        for (int i = 0; i < normalBurstCount; i++)
        {
            var normalLog = new SystemLog
            {
                Level = ETrackerLogLevel.Information,
                SeverityBucket = ETrackerSeverityBucket.Normal,
                Category = ETrackerLogCategory.GatewayHttpRequest,
                Source = "BurstSim",
                Message = $"normal-seq-{i:D5}",
                TraceId = $"norm-{i:D5}",
                IsSuccess = true,
                StatusCode = 200
            };
            Assert.True(queue.TryEnqueue(normalLog));

            if (i < errorCount)
            {
                var errLog = new SystemLog
                {
                    Level = ETrackerLogLevel.Error,
                    SeverityBucket = ETrackerSeverityBucket.Error,
                    Category = ETrackerLogCategory.GatewayHttpRequest,
                    Source = "BurstSim",
                    Message = $"error-seq-{i:D5}",
                    TraceId = $"err-{i:D5}",
                    IsSuccess = false,
                    StatusCode = 500
                };
                Assert.True(queue.TryEnqueue(errLog));
            }

            if (i < warningCount)
            {
                var warnLog = new SystemLog
                {
                    Level = ETrackerLogLevel.Warning,
                    SeverityBucket = ETrackerSeverityBucket.Warning,
                    Category = ETrackerLogCategory.GatewayHttpRequest,
                    Source = "BurstSim",
                    Message = $"warning-seq-{i:D5}",
                    TraceId = $"warn-{i:D5}",
                    IsSuccess = false,
                    HasWarning = true,
                    StatusCode = 400
                };
                Assert.True(queue.TryEnqueue(warnLog));
            }
        }

        Assert.Equal(TrackerLogPartitionChannelOptions.NormalCap, queue.GetDepth(ETrackerSeverityBucket.Normal));
        Assert.Equal(errorCount, queue.GetDepth(ETrackerSeverityBucket.Error));
        Assert.Equal(warningCount, queue.GetDepth(ETrackerSeverityBucket.Warning));

        using var writer = new TrackerLogBatchWriterService(
            queue,
            sink,
            NullLogger<TrackerLogBatchWriterService>.Instance);

        await writer.StartAsync(CancellationToken.None);

        int expectedPersistedTotal = TrackerLogPartitionChannelOptions.NormalCap + errorCount + warningCount;
        try
        {
            bool drained = await WaitUntilAsync(
                () => fakeClickHouse.AddedLogs.Count >= expectedPersistedTotal,
                TimeSpan.FromSeconds(10));

            Assert.True(
                drained,
                $"Timed out draining partitioned burst. Persisted={fakeClickHouse.AddedLogs.Count}/{expectedPersistedTotal}");
        }
        finally
        {
            await writer.StopAsync(CancellationToken.None);
        }

        var persisted = fakeClickHouse.AddedLogs.ToArray();
        var persistedErrors = persisted.Where(l => l.SeverityBucket == ETrackerSeverityBucket.Error).ToList();
        var persistedWarnings = persisted.Where(l => l.SeverityBucket == ETrackerSeverityBucket.Warning).ToList();
        var persistedNormals = persisted.Where(l => l.SeverityBucket == ETrackerSeverityBucket.Normal).ToList();

        Assert.Equal(errorCount, persistedErrors.Count);
        Assert.Equal(warningCount, persistedWarnings.Count);
        Assert.Equal(TrackerLogPartitionChannelOptions.NormalCap, persistedNormals.Count);

        // DropOldest sheds the oldest 500 normal records (0..499) and preserves 500..50499.
        var normalTraceIds = persistedNormals.Select(l => l.TraceId).ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain("norm-00000", normalTraceIds);
        Assert.DoesNotContain($"norm-{normalOverflow - 1:D5}", normalTraceIds);
        Assert.Contains($"norm-{normalOverflow:D5}", normalTraceIds);
        Assert.Contains($"norm-{normalBurstCount - 1:D5}", normalTraceIds);

        // Also validate client-side TrackerLogChannelPublisher partition isolation.
        var clientPublisher = new TrackerLogChannelPublisher(errorCapacity: 50, warningCapacity: 50, normalCapacity: 10);
        for (int i = 0; i < 25; i++)
        {
            clientPublisher.TryPublish(new TrackerTelemetryRecord
            {
                SeverityBucket = ETrackerPipelineSeverity.Normal,
                TraceId = $"c-norm-{i}"
            });
        }
        for (int i = 0; i < 25; i++)
        {
            Assert.True(clientPublisher.TryPublish(new TrackerTelemetryRecord
            {
                SeverityBucket = ETrackerPipelineSeverity.Error,
                TraceId = $"c-err-{i}"
            }));
            Assert.True(clientPublisher.TryPublish(new TrackerTelemetryRecord
            {
                SeverityBucket = ETrackerPipelineSeverity.Warning,
                TraceId = $"c-warn-{i}"
            }));
        }

        Assert.Equal(15, clientPublisher.GetDroppedCount(ETrackerPipelineSeverity.Normal));
        Assert.Equal(0, clientPublisher.GetDroppedCount(ETrackerPipelineSeverity.Error));
        Assert.Equal(0, clientPublisher.GetDroppedCount(ETrackerPipelineSeverity.Warning));
        Assert.Equal(25, clientPublisher.GetQueueDepth(ETrackerPipelineSeverity.Error));
        Assert.Equal(25, clientPublisher.GetQueueDepth(ETrackerPipelineSeverity.Warning));
    }

    [Fact]
    public async Task Simulation03_GatewayMiddleware_CapturesTraceLatencyErrorWarning_AndMasksSensitiveSecrets()
    {
        var spyPublisher = new SpyTrackerLogPublisher();
        var options = new TrackerPipelineOptions
        {
            Enabled = true,
            CapturePayload = true,
            ServiceName = "SSO",
            SlowRequestWarningThresholdMs = 5_000.0
        };

        // Case 1: 200 OK with sensitive query parameter
        var okMiddleware = new TrackerGatewayLoggingMiddleware(
            ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                return Task.CompletedTask;
            },
            spyPublisher,
            NullLogger<TrackerGatewayLoggingMiddleware>.Instance,
            options);

        var okContext = CreateHttpContext(
            HttpMethods.Get,
            "/api/orders",
            queryString: "?page=2&token=super-secret-jwt-value",
            traceId: "trace-ok-001",
            accountId: "acc-100");
        await okMiddleware.InvokeAsync(okContext);

        // Case 2: 401 Warning with JSON body containing password, api_key, and nested refreshToken
        var warnMiddleware = new TrackerGatewayLoggingMiddleware(
            ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                ctx.Response.ContentType = "application/json";
                return Task.CompletedTask;
            },
            spyPublisher,
            NullLogger<TrackerGatewayLoggingMiddleware>.Instance,
            options);

        var warnContext = CreateHttpContext(
            HttpMethods.Post,
            "/api/auth/login",
            jsonBody: "{\"username\":\"alice\",\"password\":\"MySecretPass123!\",\"api_key\":\"ak-live-secret\",\"nested\":{\"refreshToken\":\"rt-secret-999\"}}",
            traceId: "trace-warn-002",
            accountId: "acc-200");
        await warnMiddleware.InvokeAsync(warnContext);

        // Case 3: 500 Unhandled exception with pwd & authorization secrets
        var errMiddleware = new TrackerGatewayLoggingMiddleware(
            _ => throw new InvalidOperationException("Downstream database timeout"),
            spyPublisher,
            NullLogger<TrackerGatewayLoggingMiddleware>.Instance,
            options);

        var errContext = CreateHttpContext(
            HttpMethods.Post,
            "/api/payment/charge",
            jsonBody: "{\"orderId\":\"ord-42\",\"pwd\":\"HiddenPwd999\",\"authorization\":\"Bearer top-secret-bearer\"}",
            traceId: "trace-err-003",
            accountId: "acc-300");

        await Assert.ThrowsAsync<InvalidOperationException>(() => errMiddleware.InvokeAsync(errContext));

        Assert.Equal(3, spyPublisher.Records.Count);

        var okRec = spyPublisher.Records[0];
        Assert.Equal(ETrackerPipelineSeverity.Normal, okRec.SeverityBucket);
        Assert.Equal(ETrackerPipelineLogLevel.Information, okRec.Level);
        Assert.True(okRec.IsSuccess);
        Assert.False(okRec.HasWarning);
        Assert.Equal(200, okRec.StatusCode);
        Assert.Equal("trace-ok-001", okRec.TraceId);
        Assert.True(okRec.DurationMs >= 0);
        Assert.Equal("acc-100", okRec.AccountId);
        Assert.Contains("page=2", okRec.InputPayload);
        Assert.Contains("token=***", okRec.InputPayload);
        Assert.DoesNotContain("super-secret-jwt-value", okRec.InputPayload);

        var warnRec = spyPublisher.Records[1];
        Assert.Equal(ETrackerPipelineSeverity.Warning, warnRec.SeverityBucket);
        Assert.Equal(ETrackerPipelineLogLevel.Warning, warnRec.Level);
        Assert.False(warnRec.IsSuccess);
        Assert.True(warnRec.HasWarning);
        Assert.Equal(401, warnRec.StatusCode);
        Assert.Equal("HTTP_401", warnRec.ErrorCode);
        Assert.Equal("trace-warn-002", warnRec.TraceId);
        Assert.True(warnRec.DurationMs >= 0);
        Assert.Contains("\"username\":\"alice\"", warnRec.InputPayload);
        Assert.Contains("\"password\":\"***\"", warnRec.InputPayload);
        Assert.Contains("\"api_key\":\"***\"", warnRec.InputPayload);
        Assert.Contains("\"refreshToken\":\"***\"", warnRec.InputPayload);
        Assert.DoesNotContain("MySecretPass123!", warnRec.InputPayload);
        Assert.DoesNotContain("ak-live-secret", warnRec.InputPayload);
        Assert.DoesNotContain("rt-secret-999", warnRec.InputPayload);

        var errRec = spyPublisher.Records[2];
        Assert.Equal(ETrackerPipelineSeverity.Error, errRec.SeverityBucket);
        Assert.Equal(ETrackerPipelineLogLevel.Error, errRec.Level);
        Assert.False(errRec.IsSuccess);
        Assert.False(errRec.HasWarning);
        Assert.Equal(500, errRec.StatusCode);
        Assert.Equal(nameof(InvalidOperationException), errRec.ErrorCode);
        Assert.Contains("Downstream database timeout", errRec.ErrorMessage);
        Assert.Equal("trace-err-003", errRec.TraceId);
        Assert.True(errRec.DurationMs >= 0);
        Assert.Contains("\"orderId\":\"ord-42\"", errRec.InputPayload);
        Assert.Contains("\"pwd\":\"***\"", errRec.InputPayload);
        Assert.Contains("\"authorization\":\"***\"", errRec.InputPayload);
        Assert.DoesNotContain("HiddenPwd999", errRec.InputPayload);
        Assert.DoesNotContain("top-secret-bearer", errRec.InputPayload);

        var trackerCmd = errRec.ToCommand();
        Assert.Equal("trace-err-003", trackerCmd.TraceId);
        Assert.Equal(ETrackerSeverityBucket.Error, trackerCmd.SeverityBucket);
        Assert.Contains("***", trackerCmd.InputPayload);
    }

    [Fact]
    public async Task Simulation04_SystemLogStorageAdapter_ResolvesQueriesThroughQueryService_WithL1Cache()
    {
        var fakeQueryClient = new FakeFldMasterService();
        SeedTrackerQuerySpecs(fakeQueryClient);

        var fakeClickHouse = new FakeClickHouseFactoryWrapper();
        var logId = IndexerMode.CreateGuid();
        var nowUtc = DateTime.UtcNow;

        fakeClickHouse.QueryResponder = cmd =>
        {
            if (cmd.CommandText.Contains("mv_system_log_1m_stats", StringComparison.Ordinal))
            {
                return CreateFakeTabularResult(
                    new Dictionary<string, int>(StringComparer.Ordinal)
                    {
                        ["bucket_minute"] = 0,
                        ["severity_bucket"] = 1,
                        ["service_name"] = 2,
                        ["category"] = 3,
                        ["total_count"] = 4,
                        ["error_count"] = 5,
                        ["warning_count"] = 6,
                        ["total_duration_ms"] = 7
                    },
                    [
                        [
                            nowUtc,
                            (int)ETrackerSeverityBucket.Error,
                            "SSO",
                            (int)ETrackerLogCategory.GatewayHttpRequest,
                            42L,
                            7L,
                            3L,
                            1250.5
                        ]
                    ]);
            }

            return CreateFakeTabularResult(
                new Dictionary<string, int>(StringComparer.Ordinal)
                {
                    ["id"] = 0,
                    ["event_date"] = 1,
                    ["level"] = 2,
                    ["source"] = 3,
                    ["message"] = 4,
                    ["log_type"] = 5,
                    ["created_at"] = 6,
                    ["trace_id"] = 7,
                    ["correlation_id"] = 8,
                    ["service_name"] = 9,
                    ["action_name"] = 10,
                    ["category"] = 11,
                    ["severity_bucket"] = 12,
                    ["is_success"] = 13,
                    ["has_warning"] = 14,
                    ["status_code"] = 15,
                    ["duration_ms"] = 16,
                    ["query_code"] = 17,
                    ["error_code"] = 18,
                    ["error_message"] = 19,
                    ["input_payload"] = 20,
                    ["output_summary"] = 21,
                    ["client_ip"] = 22,
                    ["account_id"] = 23
                },
                [
                    [
                        logId,
                        nowUtc,
                        (byte)ETrackerLogLevel.Error,
                        "TrackerGatewayLoggingMiddleware",
                        "Simulated ClickHouse query row",
                        (byte)ETrackerLogType.ErrorLog,
                        nowUtc,
                        "trace-lookup-001",
                        "corr-lookup-001",
                        "SSO",
                        "POST /api/login",
                        (int)ETrackerLogCategory.GatewayHttpRequest,
                        (int)ETrackerSeverityBucket.Error,
                        false,
                        false,
                        500,
                        48.25,
                        "q_login",
                        "HTTP_500",
                        "Boom",
                        "{\"password\":\"***\"}",
                        "Status=500",
                        "127.0.0.1",
                        "acc-42"
                    ]
                ]);
        };

        var l1Cache = new TrackerQueryCommandL1Cache();
        var adapter = new SystemLogStorageAdapter(fakeClickHouse, fakeQueryClient, l1Cache);

        var fromUtc = nowUtc.AddMinutes(-15);
        var toUtc = nowUtc.AddMinutes(5);

        // Call each ETrackerQueryCode twice: first call resolves via QueryService, second hits L1 cache.
        var bySeverity1 = await adapter.SearchBySeverityAsync(ETrackerSeverityBucket.Error, fromUtc, toUtc, "SSO", 50, 0);
        var bySeverity2 = await adapter.SearchBySeverityAsync(ETrackerSeverityBucket.Error, fromUtc, toUtc, "SSO", 50, 0);

        var byTrace1 = await adapter.SearchByTraceAsync("trace-lookup-001");
        var byTrace2 = await adapter.SearchByTraceAsync("trace-lookup-001");

        var stats1 = await adapter.GetStatsByMinuteAsync(fromUtc, toUtc, ETrackerSeverityBucket.Error, "SSO");
        var stats2 = await adapter.GetStatsByMinuteAsync(fromUtc, toUtc, ETrackerSeverityBucket.Error, "SSO");

        Assert.Equal(3, fakeQueryClient.GetExecCommandCallCount);
        Assert.Equal(6, fakeClickHouse.ExecutedCommands.Count);

        Assert.NotNull(bySeverity1);
        Assert.Single(bySeverity1);
        Assert.Equal(logId, bySeverity1[0].Id);
        Assert.Equal("trace-lookup-001", bySeverity1[0].TraceId);
        Assert.NotNull(bySeverity2);
        Assert.Single(bySeverity2);

        Assert.NotNull(byTrace1);
        Assert.Single(byTrace1);
        Assert.Equal("SSO", byTrace1[0].ServiceName);
        Assert.NotNull(byTrace2);
        Assert.Single(byTrace2);

        Assert.NotNull(stats1);
        Assert.Single(stats1);
        Assert.Equal(42L, stats1[0].TotalCount);
        Assert.Equal(7L, stats1[0].ErrorCount);
        Assert.NotNull(stats2);
        Assert.Single(stats2);

        Assert.Contains("tracker_system_log_search_by_severity", l1Cache.GetCachedCodes());
        Assert.Contains("tracker_system_log_search_by_trace", l1Cache.GetCachedCodes());
        Assert.Contains("tracker_system_log_stats_by_minute", l1Cache.GetCachedCodes());
    }

    [Fact]
    public void Simulation05_PrometheusMetrics_ExposesPerPartitionCountersAndQueueDepth()
    {
        var queue = new TrackerLogPartitionedQueue();

        queue.TryEnqueue(new SystemLog
        {
            Level = ETrackerLogLevel.Error,
            SeverityBucket = ETrackerSeverityBucket.Error,
            Category = ETrackerLogCategory.GatewayHttpRequest,
            Message = "prom-error"
        });
        queue.TryEnqueue(new SystemLog
        {
            Level = ETrackerLogLevel.Warning,
            SeverityBucket = ETrackerSeverityBucket.Warning,
            Category = ETrackerLogCategory.DbQuery,
            Message = "prom-warning"
        });
        queue.TryEnqueue(new SystemLog
        {
            Level = ETrackerLogLevel.Information,
            SeverityBucket = ETrackerSeverityBucket.Normal,
            Category = ETrackerLogCategory.GrpcInbound,
            Message = "prom-normal"
        });

        TrackerLogMetrics.TrackBatchFlush(ETrackerSeverityBucket.Error, 12.345, 1, succeeded: true);
        TrackerLogMetrics.TrackBatchFlush(ETrackerSeverityBucket.Warning, 5.500, 1, succeeded: true);
        TrackerLogMetrics.TrackDropped(ETrackerSeverityBucket.Normal, 2);

        string metricsText = TrackerLogMetrics.Collect(queue);

        Assert.Contains("# HELP npon_tracker_logs_ingested_total", metricsText);
        Assert.Contains("# TYPE npon_tracker_logs_ingested_total counter", metricsText);
        Assert.Contains("# TYPE npon_tracker_logs_persisted_total counter", metricsText);
        Assert.Contains("# TYPE npon_tracker_logs_dropped_total counter", metricsText);
        Assert.Contains("# TYPE npon_tracker_queue_depth gauge", metricsText);
        Assert.Contains("# TYPE npon_tracker_batch_flush_duration_ms gauge", metricsText);
        Assert.Contains("# TYPE npon_tracker_batch_flush_count_total counter", metricsText);

        foreach (string bucketLabel in new[] { "error", "warning", "normal" })
        {
            Assert.Contains($"npon_tracker_logs_ingested_total{{severity_bucket=\"{bucketLabel}\",category=\"GatewayHttpRequest\"}}", metricsText);
            Assert.Contains($"npon_tracker_logs_persisted_total{{severity_bucket=\"{bucketLabel}\"}}", metricsText);
            Assert.Contains($"npon_tracker_logs_dropped_total{{severity_bucket=\"{bucketLabel}\"}}", metricsText);
            Assert.Contains($"npon_tracker_queue_depth{{severity_bucket=\"{bucketLabel}\"}}", metricsText);
            Assert.Contains($"npon_tracker_batch_flush_duration_ms{{severity_bucket=\"{bucketLabel}\"}}", metricsText);
            Assert.Contains($"npon_tracker_batch_flush_count_total{{severity_bucket=\"{bucketLabel}\"}}", metricsText);
        }

        Assert.Contains("npon_tracker_queue_depth{severity_bucket=\"error\"} 1", metricsText);
        Assert.Contains("npon_tracker_queue_depth{severity_bucket=\"warning\"} 1", metricsText);
        Assert.Contains("npon_tracker_queue_depth{severity_bucket=\"normal\"} 1", metricsText);
    }

    private static TrackerLogAddCommand CreateCommand(
        string traceId,
        ETrackerLogLevel level,
        ETrackerSeverityBucket bucket,
        ETrackerLogCategory category,
        int statusCode,
        bool isSuccess,
        bool hasWarning)
    {
        return new TrackerLogAddCommand
        {
            EventDate = DateTime.UtcNow,
            Level = level,
            Source = "SimulationTest",
            Message = $"Log {traceId}",
            TrackerLogTypes = [ETrackerLogType.TraceLog],
            TraceId = traceId,
            CorrelationId = $"corr-{traceId}",
            ServiceName = "SSO",
            ActionName = "GET /api/sim",
            Category = category,
            SeverityBucket = bucket,
            IsSuccess = isSuccess,
            HasWarning = hasWarning,
            StatusCode = statusCode,
            DurationMs = 15.2,
            QueryCode = string.Empty,
            ErrorCode = isSuccess ? string.Empty : $"HTTP_{statusCode}",
            ErrorMessage = isSuccess ? string.Empty : "Simulated failure",
            InputPayload = "{}",
            OutputSummary = $"Status={statusCode}",
            ClientIp = "127.0.0.1",
            AccountId = "acc-sim"
        };
    }

    private static HttpContext CreateHttpContext(
        string method,
        string path,
        string? queryString = null,
        string? jsonBody = null,
        string traceId = "trace-test",
        string accountId = "acc-test")
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Scheme = "https";
        context.Request.Path = path;
        if (!string.IsNullOrEmpty(queryString))
        {
            context.Request.QueryString = new QueryString(queryString);
        }

        context.Request.Headers[TrackerPipelineConstants.TraceIdHeader] = traceId;
        context.Request.Headers[TrackerPipelineConstants.CorrelationIdHeader] = $"corr-{traceId}";
        context.Request.Headers[TrackerPipelineConstants.ForwardedForHeader] = "10.0.0.5, 127.0.0.1";
        context.User = new ClaimsPrincipal(
            new ClaimsIdentity(
                [new Claim(TrackerPipelineConstants.JwtSidClaim, accountId)],
                authenticationType: "TestAuth"));

        if (!string.IsNullOrEmpty(jsonBody))
        {
            byte[] bytes = Encoding.UTF8.GetBytes(jsonBody);
            context.Request.Body = new MemoryStream(bytes);
            context.Request.ContentType = "application/json";
            context.Request.ContentLength = bytes.Length;
        }

        return context;
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> predicate, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (predicate())
                return true;
            await Task.Delay(20);
        }

        return predicate();
    }

    private static void SeedTrackerQuerySpecs(FakeFldMasterService client)
    {
        client.Specs[ETrackerQueryCode.SystemLogSearchBySeverity.ToQueryCode()] = CreateClickHouseSpec(
            "SELECT * FROM np_on_db.system_log WHERE severity_bucket = @severity_bucket AND created_at >= @from_utc AND created_at <= @to_utc",
            "severity_bucket", "from_utc", "to_utc", "service_name", "limit", "offset");

        client.Specs[ETrackerQueryCode.SystemLogSearchByTrace.ToQueryCode()] = CreateClickHouseSpec(
            "SELECT * FROM np_on_db.system_log WHERE trace_id = @trace_id",
            "trace_id");

        client.Specs[ETrackerQueryCode.SystemLogStatsByMinute.ToQueryCode()] = CreateClickHouseSpec(
            "SELECT bucket_minute, severity_bucket, service_name, category, sum(total_count) AS total_count, sum(error_count) AS error_count, sum(warning_count) AS warning_count, sum(total_duration_ms) AS total_duration_ms FROM np_on_db.mv_system_log_1m_stats WHERE bucket_minute >= @from_utc AND bucket_minute <= @to_utc",
            "from_utc", "to_utc", "severity_bucket", "service_name");
    }

    private static CommandRModel CreateClickHouseSpec(string sql, params string[] paramNames)
    {
        return new CommandRModel
        {
            CommandText = sql,
            DatabaseType = EDb.ClickHouse,
            ExecType = EExecType.Query,
            DeserializeParamType = typeof(object),
            Parameters = paramNames.Select(p => new NpOnDbCommandParam(p, null)).ToArray()
        };
    }

    private static INpOnWrapperResult CreateFakeTabularResult(
        Dictionary<string, int> nameToIndexMap,
        List<object[]> rows)
    {
        var result = new FakeClickHouseTabularResult(nameToIndexMap, rows);
        result.SetSuccess();
        return result;
    }

    [Fact]
    public async Task Simulation06_OutboundAndInboundGrpc_PropagatesSpanHierarchyTargetEndpointAndAttributesJson()
    {
        var ssoSpy = new SpyTrackerLogPublisher();
        var accountSpy = new SpyTrackerLogPublisher();

        var ssoInterceptor = new TrackerGrpcLoggingInterceptor(
                ssoSpy,
                NullLogger<TrackerGrpcLoggingInterceptor>.Instance,
                options: new TrackerPipelineOptions { ServiceName = "SSO", Enabled = true })
            .ForOutboundTarget("http://account-service.npon-apps.svc.cluster.local:40004");

        var accountInterceptor = new TrackerGrpcLoggingInterceptor(
            accountSpy,
            NullLogger<TrackerGrpcLoggingInterceptor>.Instance,
            options: new TrackerPipelineOptions { ServiceName = "AccountService", Enabled = true });

        using var rootScope = TraceContext.BeginScope(
            explicitTraceId: "0123456789abcdef0123456789abcdef",
            explicitCorrelationId: "NP-20261211-210000-ABCDEF");
        string rootSpanId = TraceContext.CurrentSpanId;

        var grpcMethod = new Method<string, string>(
            MethodType.Unary,
            "MicroServices.Account.Service.NpOn.IAccountService.AuthenticationService",
            "Login",
            Marshallers.Create(s => Encoding.UTF8.GetBytes(s), b => Encoding.UTF8.GetString(b)),
            Marshallers.Create(s => Encoding.UTF8.GetBytes(s), b => Encoding.UTF8.GetString(b)));

        var clientContext = new ClientInterceptorContext<string, string>(
            grpcMethod,
            host: null,
            new CallOptions(new Metadata()));

        Metadata? capturedOutboundHeaders = null;
        var call = ssoInterceptor.AsyncUnaryCall(
            "login-req",
            clientContext,
            (req, ctx) =>
            {
                capturedOutboundHeaders = ctx.Options.Headers;
                return new AsyncUnaryCall<string>(
                    Task.FromResult("login-ok"),
                    Task.FromResult(new Metadata()),
                    () => Status.DefaultSuccess,
                    () => [],
                    () => { });
            });

        string outboundRes = await call.ResponseAsync;
        Assert.Equal("login-ok", outboundRes);
        Assert.NotNull(capturedOutboundHeaders);

        var outboundRecord = Assert.Single(ssoSpy.Records);
        Assert.Equal("SSO", outboundRecord.ServiceName);
        Assert.Equal("AccountService", outboundRecord.TargetService);
        Assert.Equal(
            "http://account-service.npon-apps.svc.cluster.local:40004/MicroServices.Account.Service.NpOn.IAccountService.AuthenticationService/Login",
            outboundRecord.TargetEndpoint);
        Assert.Equal("0123456789abcdef0123456789abcdef", outboundRecord.TraceId);
        Assert.Equal(rootSpanId, outboundRecord.ParentSpanId);
        Assert.False(string.IsNullOrWhiteSpace(outboundRecord.SpanId));
        Assert.NotEqual(rootSpanId, outboundRecord.SpanId);

        // Verify self-exclusion for Code-First ITrackerLogService / TrackerLogService prevents recursive telemetry loops
        var trackerSelfMethod = new Method<string, string>(
            MethodType.Unary,
            "MicroServices.Tracker.Service.NpOn.ITrackerService.TrackerLogService",
            "PushLogs",
            Marshallers.Create(s => Encoding.UTF8.GetBytes(s), b => Encoding.UTF8.GetString(b)),
            Marshallers.Create(s => Encoding.UTF8.GetBytes(s), b => Encoding.UTF8.GetString(b)));
        var selfCall = ssoInterceptor.AsyncUnaryCall(
            "self-log",
            new ClientInterceptorContext<string, string>(trackerSelfMethod, host: null, new CallOptions(new Metadata())),
            (req, ctx) => new AsyncUnaryCall<string>(
                Task.FromResult("ok"), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { }));
        Assert.Equal("ok", await selfCall.ResponseAsync);
        Assert.Single(ssoSpy.Records); // Still 1: PushLogs to TrackerLogService was self-excluded

        // Verify downstream inbound gRPC server receives traceparent carrying outboundRecord.SpanId as parent_span_id
        var serverContext = new FakeServerCallContext(
            method: "/MicroServices.Account.Service.NpOn.IAccountService.AuthenticationService/Login",
            host: "account-service.npon-apps.svc.cluster.local:40004",
            peer: "ipv4:10.42.0.10:51234",
            requestHeaders: capturedOutboundHeaders!);

        string inboundRes = await accountInterceptor.UnaryServerHandler(
            "login-req",
            serverContext,
            (_, _) => Task.FromResult("login-ok"));
        Assert.Equal("login-ok", inboundRes);

        var inboundRecord = Assert.Single(accountSpy.Records);
        Assert.Equal("AccountService", inboundRecord.ServiceName);
        Assert.Equal("0123456789abcdef0123456789abcdef", inboundRecord.TraceId);
        Assert.Equal(outboundRecord.SpanId, inboundRecord.ParentSpanId);
        Assert.False(string.IsNullOrWhiteSpace(inboundRecord.SpanId));
        Assert.NotEqual(outboundRecord.SpanId, inboundRecord.SpanId);

        // Verify Code-First ToCommand() -> TrackerLogAddCommand -> SystemLog preserves span/target/attributes_json for ClickHouse
        TrackerLogAddCommand addCmd = outboundRecord.ToCommand();
        Assert.Equal(outboundRecord.SpanId, addCmd.SpanId);
        Assert.Equal(outboundRecord.ParentSpanId, addCmd.ParentSpanId);
        Assert.Equal("AccountService", addCmd.TargetService);
        Assert.Equal(outboundRecord.TargetEndpoint, addCmd.TargetEndpoint);
        Assert.Contains("peer.service", addCmd.AttributesJson, StringComparison.Ordinal);

        var domainLog = new SystemLog(addCmd);
        Assert.Equal(outboundRecord.SpanId, domainLog.SpanId);
        Assert.Equal(outboundRecord.ParentSpanId, domainLog.ParentSpanId);
        Assert.Equal("AccountService", domainLog.TargetService);
        Assert.Equal(outboundRecord.TargetEndpoint, domainLog.TargetEndpoint);
        Assert.Contains("peer.service", domainLog.AttributesJson, StringComparison.Ordinal);
        Assert.Contains("AccountService", domainLog.AttributesJson, StringComparison.Ordinal);
    }

    [Fact]
    public void Simulation07_TraceContextLogEnricher_EnrichesSerilogEventsWithActiveTraceAndCorrelationId()
    {
        var enricher = new TraceContextLogEnricher();
        var logEvent = new Serilog.Events.LogEvent(
            DateTimeOffset.UtcNow,
            Serilog.Events.LogEventLevel.Information,
            exception: null,
            new Serilog.Events.MessageTemplate([]),
            []);

        var propFactory = new SimpleSerilogPropertyFactory();
        using var scope = TraceContext.BeginScope(
            traceparent: "00-fedcba9876543210fedcba9876543210-1122334455667788-01",
            explicitCorrelationId: "NP-20261211-210500-LOKI99");

        enricher.Enrich(logEvent, propFactory);

        Assert.Equal("\"fedcba9876543210fedcba9876543210\"", logEvent.Properties[TraceContextLogEnricher.TraceIdPropertyName].ToString());
        Assert.Equal("\"1122334455667788\"", logEvent.Properties[TraceContextLogEnricher.ParentSpanIdPropertyName].ToString());
        Assert.Equal("\"NP-20261211-210500-LOKI99\"", logEvent.Properties[TraceContextLogEnricher.CorrelationIdPropertyName].ToString());
        Assert.Equal($"\"{TraceContext.CurrentSpanId}\"", logEvent.Properties[TraceContextLogEnricher.SpanIdPropertyName].ToString());
    }

    private sealed class SimpleSerilogPropertyFactory : Serilog.Core.ILogEventPropertyFactory
    {
        public Serilog.Events.LogEventProperty CreateProperty(string name, object? value, bool destructureObjects = false) =>
            new(name, new Serilog.Events.ScalarValue(value));
    }

    private sealed class FakeServerCallContext(
        string method,
        string host,
        string peer,
        Metadata requestHeaders) : ServerCallContext
    {
        protected override string MethodCore => method;
        protected override string HostCore => host;
        protected override string PeerCore => peer;
        protected override DateTime DeadlineCore => DateTime.UtcNow.AddMinutes(1);
        protected override Metadata RequestHeadersCore => requestHeaders;
        protected override CancellationToken CancellationTokenCore => CancellationToken.None;
        protected override Metadata ResponseTrailersCore { get; } = [];
        protected override Status StatusCore { get; set; } = Status.DefaultSuccess;
        protected override WriteOptions? WriteOptionsCore { get; set; }
        protected override AuthContext AuthContextCore => new("test", new Dictionary<string, List<AuthProperty>>());
        protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options) => throw new NotImplementedException();
        protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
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

    private sealed class FakeKafkaProducer : IKafkaProducer
    {
        public ConcurrentQueue<IKafkaEvent> Events { get; } = new();

        public void AddEvent(IKafkaEvent @event, bool isCompress = false)
        {
            Events.Enqueue(@event);
        }
    }

    private sealed class FakeClickHouseFactoryWrapper : IClickHouseFactoryWrapper
    {
        public ConcurrentQueue<SystemLog> AddedLogs { get; } = new();
        public ConcurrentQueue<NpOnDbExecuteCommand> ExecutedCommands { get; } = new();
        public Func<NpOnDbExecuteCommand, INpOnWrapperResult?>? QueryResponder { get; set; }

        public string? FactoryOptionCode => "FakeClickHouse";
        public EDb GetDbType() => EDb.ClickHouse;

        public Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
            where T : BaseDomain
        {
            foreach (var item in domains)
            {
                if (item is SystemLog log)
                {
                    AddedLogs.Enqueue(log);
                }
            }

            var res = new NpOnWrapperResult();
            res.SetSuccess();
            return Task.FromResult<INpOnWrapperResult?>(res);
        }

        public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand)
        {
            ExecutedCommands.Enqueue(npOnExecuteCommand);
            if (QueryResponder != null)
            {
                return Task.FromResult(QueryResponder(npOnExecuteCommand));
            }

            var res = new NpOnWrapperResult();
            res.SetSuccess();
            return Task.FromResult<INpOnWrapperResult?>(res);
        }

        public Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => Add(domains, isUseDefaultWhenNull);
        public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => Add(domains, isUseDefaultWhenNull);
        public Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters) => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters) => throw new NotImplementedException();
        public Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(IEnumerable<IBaseNpOnDbCommand> commands) => throw new NotImplementedException();
        public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
    }

    private sealed class FakeClickHouseTabularResult(
        IReadOnlyDictionary<string, int> nameToIndexMap,
        IReadOnlyList<object[]> rawData) : NpOnWrapperResult, INpOnSuperTableWrapper
    {
        public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers { get; } = new Dictionary<int, INpOnRowWrapper?>();
        public INpOnCollectionWrapper CollectionWrappers => throw new NotImplementedException();
        public IReadOnlyDictionary<string, int>? NameToIndexMap { get; } = nameToIndexMap;
        public IReadOnlyList<object[]>? RawData { get; } = rawData;
    }

    private sealed class FakeFldMasterService : IFldMasterService
    {
        public Dictionary<string, CommandRModel> Specs { get; } = new(StringComparer.Ordinal);
        public int GetExecCommandCallCount;

        public Task<CommonResponse<CommandRModel?>> GetExecCommand(TblFldExecutionCommand request)
        {
            Interlocked.Increment(ref GetExecCommandCallCount);

            var reply = new CommonResponse<CommandRModel?>();
            if (!string.IsNullOrEmpty(request.Code) && Specs.TryGetValue(request.Code, out var spec))
            {
                reply.Data = spec;
                reply.SetSuccess();
            }
            else
            {
                reply.SetFail($"Query '{request.Code}' not found.");
            }

            return Task.FromResult(reply);
        }

        public Task<CommonResponse> ExecuteDomainAction(DomainActionCommand command) => throw new NotImplementedException();
        public Task<CommonResponse<List<TblFldRModel>>> GetExecution(TblFldExecutionCommand executionCommand) => throw new NotImplementedException();
        public Task<CommonResponse<INpOnGrpcObject>> Execute(TblFldExecutionCommand executionCommand) => throw new NotImplementedException();
        public Task<CommonResponse<BulkSyncQueriesRModel?>> BulkSyncQueries(BulkSyncQueriesCommand command) => throw new NotImplementedException();
    }
}
