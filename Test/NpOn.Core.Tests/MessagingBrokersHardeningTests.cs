using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.NpOn.KafkaExtCm.Configs;
using Common.Infrastructures.NpOn.KafkaExtCm.Events;
using Common.Infrastructures.NpOn.KafkaExtCm.Receivers;
using Common.Infrastructures.NpOn.KafkaExtCm.Senders;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Events;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Receivers;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Senders;
using Common.Infrastructures.NpOn.ZeroMqExtCm.Commands;
using Common.Infrastructures.NpOn.ZeroMqExtCm.Connections;
using Common.Infrastructures.NpOn.ZeroMqExtCm.Results;
using Common.Infrastructures.NpOn.ZeroMqExtCm.TwoWay;
using Confluent.Kafka;
using ProtoBuf;

namespace NpOn.Core.Tests;

public class MessagingBrokersHardeningTests
{
    #region Test Models & Helpers

    [ProtoContract]
    public class TestBrokerMessage : CommonMessageContent
    {
        [ProtoMember(1)] public string Payload { get; set; } = string.Empty;
    }

    public class PingRequest
    {
        public string Text { get; set; } = string.Empty;
    }

    public class PingResponse
    {
        public string Reply { get; set; } = string.Empty;
    }

    private sealed class PingTrigger() : BaseZeroMqTwoWayTrigger<PingRequest, PingResponse>("ping")
    {
        protected override Task<PingResponse> ProcessLogicAsync(PingRequest request)
            => Task.FromResult(new PingResponse { Reply = $"pong:{request.Text}" });
    }

    private sealed class PingHandler() : BaseZeroMqTwoWayHandler<PingRequest, PingResponse>(new PingTrigger());

    private sealed class UpperTrigger() : BaseZeroMqTwoWayTrigger<PingRequest, PingResponse>("upper")
    {
        protected override Task<PingResponse> ProcessLogicAsync(PingRequest request)
            => Task.FromResult(new PingResponse { Reply = request.Text.ToUpperInvariant() });
    }

    private sealed class UpperHandler() : BaseZeroMqTwoWayHandler<PingRequest, PingResponse>(new UpperTrigger());

    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    #endregion

    #region 1. Kafka Hardening Tests

    [Fact]
    public void Kafka_TopicConfigDefaults_ShouldBeValidBrokerValues()
    {
        var configs = KafkaDefaultConfig.TopicConfigs;

        Assert.Equal("lz4", configs[EKafkaTopicConfig.CompressionType].DefaultValue);
        Assert.Equal("false", configs[EKafkaTopicConfig.UncleanLeaderElectionEnable].DefaultValue);

        Assert.True(long.TryParse(configs[EKafkaTopicConfig.FlushMessages].DefaultValue, out long flushMessages));
        Assert.True(flushMessages > 0, "flush.messages must be >= 1 (0 is rejected by Kafka broker)");

        Assert.True(long.TryParse(configs[EKafkaTopicConfig.FlushMs].DefaultValue, out long flushMs));
        Assert.True(flushMs > 0, "flush.ms must be >= 1 (0 is rejected by Kafka broker)");
    }

    [Fact]
    public void KafkaDefaultConfig_Set_ShouldHandleMissingAndExistingKeysWithoutKeyNotFoundException()
    {
        var dict = new Dictionary<EKafkaTopicConfig, (string Key, string DefaultValue)>();

        // Previously threw KeyNotFoundException when key was not already in dictionary.
        dict.Set(EKafkaTopicConfig.CompressionType, "zstd");
        Assert.True(dict.ContainsKey(EKafkaTopicConfig.CompressionType));
        Assert.Equal("compression.type", dict[EKafkaTopicConfig.CompressionType].Key);
        Assert.Equal("zstd", dict[EKafkaTopicConfig.CompressionType].DefaultValue);

        // Updating an existing key should preserve Key and overwrite DefaultValue.
        dict.Set(EKafkaTopicConfig.CompressionType, "lz4");
        Assert.Equal("compression.type", dict[EKafkaTopicConfig.CompressionType].Key);
        Assert.Equal("lz4", dict[EKafkaTopicConfig.CompressionType].DefaultValue);
    }

    [Fact]
    public void KafkaProducer_MetadataCacheAndPartitionKey_ShouldAvoidConstantKeyAndCacheMetadata()
    {
        var meta1 = KafkaProducer.ResolveEventMetadata(typeof(KafkaEvent<TestBrokerMessage>));
        var meta2 = KafkaProducer.ResolveEventMetadata(typeof(KafkaEvent<TestBrokerMessage>));

        Assert.NotNull(meta1);
        Assert.Equal(meta1, meta2);
        var meta = meta1!.Value;
        Assert.False(string.IsNullOrWhiteSpace(meta.TopicName));
        Assert.Equal($"{nameof(MessagingBrokersHardeningTests)}+{nameof(TestBrokerMessage)}", meta.PartitionName);

        // Verify optimized ProducerConfig defaults
        var prodCfg = KafkaProducer.CreateOptimizedProducerConfig(new ClientConfig { BootstrapServers = "localhost:9092" });
        Assert.Equal(5, prodCfg.LingerMs);
        Assert.Equal(65536, prodCfg.BatchSize);
        Assert.Equal(CompressionType.Lz4, prodCfg.CompressionType);
        Assert.True(prodCfg.EnableIdempotence);
        Assert.Equal(Acks.All, prodCfg.Acks);

        // 1. Explicit PartitionKey takes precedence
        var evtExplicit = new KafkaEvent<TestBrokerMessage> { PartitionKey = "order-1001" };
        Assert.Equal("order-1001", KafkaProducer.ResolvePartitionKey(evtExplicit, meta.DefaultRoutingKey));

        // 2. Header PartitionKey fallback
        var evtHeader = new KafkaEvent<TestBrokerMessage>
        {
            Headers = new Dictionary<string, string> { ["PartitionKey"] = "tenant-42" }
        };
        Assert.Equal("tenant-42", KafkaProducer.ResolvePartitionKey(evtHeader, meta.DefaultRoutingKey));

        // 3. Unique per-message key (MessageId) instead of constant type key
        var evtA = new KafkaEvent<TestBrokerMessage> { MessageId = Guid.NewGuid() };
        var evtB = new KafkaEvent<TestBrokerMessage> { MessageId = Guid.NewGuid() };
        string keyA = KafkaProducer.ResolvePartitionKey(evtA, meta.DefaultRoutingKey);
        string keyB = KafkaProducer.ResolvePartitionKey(evtB, meta.DefaultRoutingKey);
        Assert.NotEqual(keyA, keyB);
        Assert.NotEqual(meta.DefaultRoutingKey, keyA);
    }

    [Fact]
    public void KafkaPartitionOffsetTracker_OutOfOrderCompletion_ShouldNeverSkipPendingOrFailedOffset()
    {
        var tracker = new KafkaPartitionOffsetTracker();
        var p0 = new TopicPartition("orders", new Partition(0));
        var p1 = new TopicPartition("orders", new Partition(1));

        // Dispatch offsets 0, 1, 2, 3, 4 on partition 0
        for (long o = 0; o <= 4; o++)
            tracker.Track(p0, o);

        // Dispatch offsets 10, 11 on partition 1
        tracker.Track(p1, 10);
        tracker.Track(p1, 11);

        // Complete 2 and 3 out of order -> must NOT advance watermark past 0
        Assert.False(tracker.TryMarkCompleted(p0, 2, out var committed));
        Assert.Equal(-1L, committed);
        Assert.False(tracker.TryMarkCompleted(p0, 3, out committed));
        Assert.Equal(-1L, committed);

        // Complete 0 -> watermark advances ONLY to 0 (offset 1 is still pending/failed!)
        Assert.True(tracker.TryMarkCompleted(p0, 0, out committed));
        Assert.Equal(0L, committed);

        // Complete 4 while offset 1 is still pending/failed -> must NOT skip offset 1!
        Assert.False(tracker.TryMarkCompleted(p0, 4, out committed));
        Assert.Equal(-1L, committed);
        Assert.Equal(0L, tracker.GetHighestContiguousCompleted(p0));

        // Partition 1 is independent and can advance to 11
        Assert.True(tracker.TryMarkCompleted(p1, 10, out var p1Commit));
        Assert.Equal(10L, p1Commit);
        Assert.True(tracker.TryMarkCompleted(p1, 11, out p1Commit));
        Assert.Equal(11L, p1Commit);

        // Now offset 1 finally completes (e.g., retry succeeded or routed to DLQ) -> jumps contiguously to 4!
        Assert.True(tracker.TryMarkCompleted(p0, 1, out committed));
        Assert.Equal(4L, committed);
        Assert.Equal(4L, tracker.GetHighestContiguousCompleted(p0));
        Assert.Equal(0, tracker.GetPendingCount(p0));

        // Resetting a partition on rebalance clears state cleanly
        tracker.Track(p0, 5);
        tracker.ResetPartition(p0);
        Assert.False(tracker.TryMarkCompleted(p0, 5, out committed));
    }

    #endregion

    #region 2. RabbitMQ Hardening Tests

    [Fact]
    public void RabbitMqConnection_DeadLetterArgsAndQueueCacheKey_ShouldBeProperlyConstructed()
    {
        const string exchange = "facare.events";
        const string queue = "OrderCreated";
        const string actualQueue = $"{exchange}.{queue}";

        var prop = RabbitMqConnection.BuildDefaultQueueProperty(exchange, queue);

        var dict = prop.DictArgument;
        Assert.NotNull(dict);
        Assert.Equal("facare.events.dlx", dict!["x-dead-letter-exchange"]);
        Assert.Equal("facare.events.OrderCreated.dlq", dict["x-dead-letter-routing-key"]);

        string cacheKey1 = RabbitMqConnection.BuildQueueCacheKey(exchange, queue, actualQueue);
        string cacheKey2 = RabbitMqConnection.BuildQueueCacheKey(exchange, queue, actualQueue);
        Assert.Equal(cacheKey1, cacheKey2);
        Assert.Contains(exchange, cacheKey1);
        Assert.Contains(queue, cacheKey1);
    }

    [Fact]
    public void RabbitMqProducer_CreatePublishProperties_ShouldAlwaysPopulatePersistentAndMessageId()
    {
        var explicitId = Guid.NewGuid();
        var evtWithId = new RabbitMqEvent<TestBrokerMessage> { MessageId = explicitId };
        var props1 = RabbitMqProducer.CreatePublishProperties(evtWithId);

        Assert.True(props1.Persistent);
        Assert.Equal(explicitId.ToString("N"), props1.MessageId);

        // Empty Guid should be auto-populated so consumer never falls back to SHA256 hashing on happy path
        var evtEmptyId = new RabbitMqEvent<TestBrokerMessage> { MessageId = Guid.Empty };
        var props2 = RabbitMqProducer.CreatePublishProperties(evtEmptyId);

        Assert.True(props2.Persistent);
        Assert.NotEqual(Guid.Empty, evtEmptyId.MessageId);
        Assert.Equal(evtEmptyId.MessageId.ToString("N"), props2.MessageId);
    }

    [Fact]
    public void RabbitMqConsumer_ComputeRetryBackoff_ShouldBeExponentialAndBounded()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(100), RabbitMqConsumer<TestBrokerMessage>.ComputeRetryBackoff(1));
        Assert.Equal(TimeSpan.FromMilliseconds(200), RabbitMqConsumer<TestBrokerMessage>.ComputeRetryBackoff(2));
        Assert.Equal(TimeSpan.FromMilliseconds(400), RabbitMqConsumer<TestBrokerMessage>.ComputeRetryBackoff(3));
        Assert.Equal(TimeSpan.FromMilliseconds(800), RabbitMqConsumer<TestBrokerMessage>.ComputeRetryBackoff(4));
        Assert.Equal(TimeSpan.FromMilliseconds(5000), RabbitMqConsumer<TestBrokerMessage>.ComputeRetryBackoff(10));
    }

    #endregion

    #region 3. ZeroMQ Hardening Tests

    [Fact]
    public async Task ZeroMqDriver_MultiClient_RouterDealer_ConcurrentRoundTrip_ShouldDeliverExactReplies()
    {
        string endpoint = $"tcp://127.0.0.1:{GetFreeTcpPort()}";

        var serverOpt = new ZeroMqConnectOption { IsServerMode = true };
        serverOpt.SetConnectionString(endpoint);

        var serverDriver = new ZeroMqDriver(serverOpt, new ObjectPoolStore());
        await serverDriver.ConnectAsync(CancellationToken.None);

        Assert.True(serverDriver.IsValidSession);
        Assert.Contains("Router", serverDriver.Name);

        // Register 2 handlers on the single RouterSocket server
        var regEcho = await serverDriver.Execute(new ZeroMqCommand("echo", async payload =>
        {
            await Task.Delay(5);
            return $"ECHO|{payload}";
        }));
        var regRev = await serverDriver.Execute(new ZeroMqCommand("reverse", payload =>
        {
            char[] arr = payload.ToCharArray();
            Array.Reverse(arr);
            return Task.FromResult(new string(arr));
        }));
        Assert.True(regEcho.Status);
        Assert.True(regRev.Status);

        const int clientCount = 3;
        const int requestsPerClient = 10;
        var clients = new List<ZeroMqDriver>(clientCount);

        try
        {
            for (int c = 0; c < clientCount; c++)
            {
                var clientOpt = new ZeroMqConnectOption { IsServerMode = false };
                clientOpt.SetConnectionString(endpoint);
                var client = new ZeroMqDriver(clientOpt, new ObjectPoolStore());
                await client.ConnectAsync(CancellationToken.None);
                Assert.True(client.IsValidSession);
                Assert.Contains("Dealer", client.Name);
                clients.Add(client);
            }

            // Small warmup for TCP handshake
            await Task.Delay(50);

            // Fire 30 concurrent requests across 3 clients and 2 channels
            var tasks = new List<Task>();
            var failures = new ConcurrentBag<string>();

            for (int c = 0; c < clientCount; c++)
            {
                int clientIdx = c;
                var client = clients[clientIdx];
                for (int r = 0; r < requestsPerClient; r++)
                {
                    int reqIdx = r;
                    tasks.Add(Task.Run(async () =>
                    {
                        bool useEcho = reqIdx % 2 == 0;
                        string rawPayload = $"client-{clientIdx}-req-{reqIdx}-RAW|NO_DOUBLE_JSON";
                        string channel = useEcho ? "echo" : "reverse";

                        var res = await client.Execute(new ZeroMqCommand(channel, rawPayload));
                        var zmqRes = Assert.IsType<ZeroMqResultSetWrapper>(res);

                        if (!zmqRes.Status)
                        {
                            failures.Add($"Client {clientIdx} req {reqIdx} failed: {zmqRes.ErrorMessage}");
                            return;
                        }

                        string expected = useEcho
                            ? $"ECHO|{rawPayload}"
                            : new string(rawPayload.Reverse().ToArray());

                        if (zmqRes.Payload != expected)
                        {
                            failures.Add($"Client {clientIdx} req {reqIdx} mismatch: expected '{expected}', got '{zmqRes.Payload}'");
                        }

                        zmqRes.Dispose();
                    }));
                }
            }

            await Task.WhenAll(tasks);
            Assert.Empty(failures);
        }
        finally
        {
            foreach (var client in clients)
            {
                await client.DisconnectAsync();
                Assert.False(client.IsValidSession);
            }

            await serverDriver.DisconnectAsync();
            Assert.False(serverDriver.IsValidSession);
        }
    }

    [Fact]
    public async Task ZeroMqTwoWayProvider_MultipleHandlers_ShouldBindSingleSocketAndRouteActualChannels()
    {
        string endpoint = $"tcp://127.0.0.1:{GetFreeTcpPort()}";

        var serverOpt = new ZeroMqConnectOption { PoolStore = new ObjectPoolStore() };
        serverOpt.SetConnectionString(endpoint);

        using var serverProvider = new ZeroMqTwoWayProvider(serverOpt);
        _ = serverProvider + new PingHandler();
        _ = serverProvider + new UpperHandler();

        // Previously failed with AddressAlreadyInUseException because it bound HandlerCount sockets!
        bool built = serverProvider.BuildFactory(out string? err);
        Assert.True(built, err);
        Assert.Null(err);
        Assert.Equal(2, serverProvider.HandlerCount);

        var clientOpt = new ZeroMqConnectOption { IsServerMode = false, PoolStore = new ObjectPoolStore() };
        clientOpt.SetConnectionString(endpoint);

        using var clientProvider = new ZeroMqTwoWayProvider(clientOpt);
        Assert.True(clientProvider.BuildFactory(out string? clientErr), clientErr);

        await Task.Delay(50);

        var pingRes = await clientProvider.SendAsync("ping", new PingRequest { Text = "hello" });
        var pingWrapper = Assert.IsType<ZeroMqResultSetWrapper>(pingRes);
        Assert.True(pingWrapper.Status);
        var pingObj = JsonModeWithCache.FromJson<PingResponse>(pingWrapper.Payload!);
        Assert.Equal("pong:hello", pingObj?.Reply);
        Assert.NotNull(pingWrapper.ReturnToPool); // Verifies ZeroMqDriverFactory passed PoolStore!
        pingWrapper.Dispose();

        var upperRes = await clientProvider.SendAsync("upper", new PingRequest { Text = "npon-v2" });
        var upperWrapper = Assert.IsType<ZeroMqResultSetWrapper>(upperRes);
        Assert.True(upperWrapper.Status);
        var upperObj = JsonModeWithCache.FromJson<PingResponse>(upperWrapper.Payload!);
        Assert.Equal("NPON-V2", upperObj?.Reply);
        upperWrapper.Dispose();
    }

    #endregion
}
