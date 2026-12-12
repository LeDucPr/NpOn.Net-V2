using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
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
using Microsoft.Extensions.Logging.Abstractions;
using ProtoBuf;
using RabbitMQ.Client;

namespace NpOn.Core.Tests;

[Collection("DriverGcBenchmarks")]
public class MessagingBrokersHardeningTests
{
    #region Test Models & Helpers

    [ProtoContract]
    public sealed record TestBrokerMessage : CommonMessageContent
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

    [Fact]
    public async Task RabbitMqConnection_Constructor_WithUnreachableBroker_ShouldNotBlockAndBoundsEnsureConnected()
    {
        var ctorSw = Stopwatch.StartNew();
        await using var conn = new RabbitMqConnection("amqp://guest:guest@127.0.0.1:59994/", "npon.resilience.test");
        ctorSw.Stop();

        Assert.True(ctorSw.ElapsedMilliseconds < 1000,
            $"Constructor blocked for {ctorSw.ElapsedMilliseconds}ms; expected non-blocking startup.");
        Assert.False(conn.IsConnected);

        var connectSw = Stopwatch.StartNew();
        bool connected = await conn.EnsureConnectedAsync();
        connectSw.Stop();

        Assert.False(connected);
        Assert.True(connectSw.ElapsedMilliseconds < 4000,
            $"EnsureConnectedAsync took {connectSw.ElapsedMilliseconds}ms; expected bounded 1500ms connect + 500ms abort.");
    }

    [Fact]
    public async Task RabbitMqConnection_DisposeAndDisposeAsync_ShouldBeIdempotentAndThrowOnRent()
    {
        var conn = new RabbitMqConnection("amqp://guest:guest@127.0.0.1:59994/", "npon.resilience.test");

        var sw = Stopwatch.StartNew();
        await conn.DisposeAsync();
        await conn.DisposeAsync();
        conn.Dispose();
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < 2000, $"DisposeAsync took {sw.ElapsedMilliseconds}ms.");
        await Assert.ThrowsAsync<ObjectDisposedException>(() => conn.RentPublishChannelAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => conn.CreateConsumerChannelAsync());
    }

    [Fact]
    public async Task RabbitMqConnection_PublishChannelPool_ConcurrentReturn_ShouldNeverExceedMaxPoolSize()
    {
        await using var conn = new RabbitMqConnection("amqp://guest:guest@127.0.0.1:59994/", "npon.pool.test");
        int capacity = RabbitMqConnection.PublishChannelPoolCapacity;
        int totalChannels = capacity + 12;

        var channels = new IChannel[totalChannels];
        var states = new MockPoolChannelProxy[totalChannels];
        for (int i = 0; i < totalChannels; i++)
        {
            channels[i] = DispatchProxy.Create<IChannel, MockPoolChannelProxy>();
            states[i] = (MockPoolChannelProxy)(object)channels[i];
        }

        await Parallel.ForEachAsync(channels, async (ch, _) =>
        {
            await conn.ReturnPublishChannelAsync(ch);
        });

        Assert.Equal(capacity, conn.PooledChannelCount);
        int abortedOrDisposed = states.Count(s => s.AbortedCount > 0 || s.DisposedCount > 0);
        Assert.Equal(totalChannels - capacity, abortedOrDisposed);
    }

    [Fact]
    public async Task RabbitMqConsumer_Constructor_DoesNotStartConsumeUntilStartAsync()
    {
        var channelProxy = DispatchProxy.Create<IChannel, MockPoolChannelProxy>();
        var channelState = (MockPoolChannelProxy)(object)channelProxy;
        var conn = new MockLifecycleRabbitConnection(channelProxy);

        await using var consumer = new MockLifecycleConsumer(conn);
        Assert.Equal(0, channelState.ConsumeCount);

        await consumer.StartAsync();
        Assert.Equal(1, channelState.ConsumeCount);

        await consumer.StopAsync();
        Assert.True(channelState.AbortedCount >= 1 || channelState.DisposedCount >= 1);
    }

    [Fact]
    public async Task RabbitMqConnection_PublishChannelPool_ConcurrentReturnAndDispose_ShouldNeverLeakChannels()
    {
        const int iterations = 300;
        const int channelsPerIteration = 8;

        for (int iter = 0; iter < iterations; iter++)
        {
            var conn = new RabbitMqConnection("amqp://guest:guest@127.0.0.1:59994/", "npon.pool.race");
            var channels = new IChannel[channelsPerIteration];
            var states = new MockPoolChannelProxy[channelsPerIteration];
            for (int i = 0; i < channelsPerIteration; i++)
            {
                channels[i] = DispatchProxy.Create<IChannel, MockPoolChannelProxy>();
                states[i] = (MockPoolChannelProxy)(object)channels[i];
            }

            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var tasks = new List<Task>(channelsPerIteration + 1);

            for (int i = 0; i < channelsPerIteration; i++)
            {
                int idx = i;
                tasks.Add(Task.Run(async () =>
                {
                    await gate.Task.ConfigureAwait(false);
                    if (idx % 2 == 0)
                    {
                        await conn.ReturnPublishChannelAsync(channels[idx]).ConfigureAwait(false);
                    }
                    else
                    {
                        conn.ReturnPublishChannel(channels[idx]);
                    }
                }));
            }

            tasks.Add(Task.Run(async () =>
            {
                await gate.Task.ConfigureAwait(false);
                await conn.DisposeAsync().ConfigureAwait(false);
            }));

            gate.SetResult();
            await Task.WhenAll(tasks);

            Assert.Equal(0, conn.PooledChannelCount);

            var waitSw = Stopwatch.StartNew();
            while (waitSw.ElapsedMilliseconds < 500 &&
                   states.Any(s => Volatile.Read(ref s.AbortedCount) == 0 && Volatile.Read(ref s.DisposedCount) == 0))
            {
                await Task.Delay(5);
            }

            int leaked = states.Count(s => Volatile.Read(ref s.AbortedCount) == 0 && Volatile.Read(ref s.DisposedCount) == 0);
            Assert.True(leaked == 0, $"Iteration {iter}: leaked {leaked} open channel(s); PooledChannelCount={conn.PooledChannelCount}");
        }
    }

    [Fact]
    public async Task RabbitMqConnection_ImmediateEnsureConnectedAfterCtor_ShouldCoalesceWithWarmUpUnder2000ms()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int unobservedCount = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> unobservedHandler = (_, args) =>
        {
            Interlocked.Increment(ref unobservedCount);
            args.SetObserved();
        };
        TaskScheduler.UnobservedTaskException += unobservedHandler;

        try
        {
            int unreachablePort = GetFreeTcpPort();
            await using var conn = new RabbitMqConnection($"amqp://guest:guest@127.0.0.1:{unreachablePort}/", "npon.coalesce.test");

            var sw = Stopwatch.StartNew();
            bool connected = await conn.EnsureConnectedAsync();
            sw.Stop();

            Assert.False(connected);
            Assert.True(sw.ElapsedMilliseconds <= 2000,
                $"Immediate EnsureConnectedAsync took {sw.ElapsedMilliseconds}ms; expected coalesced single attempt <= 2000ms.");

            // Subsequent EnsureConnectedAsync after coalesced attempt completes performs a fresh attempt cleanly.
            bool retryConnected = await conn.EnsureConnectedAsync();
            Assert.False(retryConnected);

            // Caller CancellationToken is respected via WaitAsync without cancelling the underlying shared warm-up.
            using var cancelCts = new CancellationTokenSource(50);
            var cancelSw = Stopwatch.StartNew();
            bool canceledConnect = await conn.EnsureConnectedAsync(cancelCts.Token);
            cancelSw.Stop();
            Assert.False(canceledConnect);
            Assert.True(cancelSw.ElapsedMilliseconds < 500,
                $"Canceled EnsureConnectedAsync took {cancelSw.ElapsedMilliseconds}ms.");

            await conn.DisposeAsync();
            await Task.Delay(100);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.Equal(0, unobservedCount);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= unobservedHandler;
        }
    }

    [Fact]
    public async Task RabbitMqConsumer_StartAsync_UnreachableOrSubscribeFailure_ShouldAvoidRedundantConnectsAndAbortLeakedChannel()
    {
        // Part A: Spy connection returning false from EnsureConnectedAsync must NOT proceed to AddDefaultQueue
        var spyConn = new SpyFailingRabbitMqConnection();
        await using (var spyConsumer = new MockLifecycleConsumer(spyConn))
        {
            await spyConsumer.StartAsync();
            Assert.True(spyConn.EnsureConnectedCalls >= 1);
            Assert.Equal(0, spyConn.AddDefaultQueueCalls);
            Assert.Equal(0, spyConn.CreateConsumerChannelCalls);
            await spyConsumer.StopAsync();
        }

        // Part B: Real unreachable RabbitMqConnection + immediate consumer.StartAsync completes in <= 2000ms (single connect attempt)
        int unreachablePort = GetFreeTcpPort();
        await using (var realConn = new RabbitMqConnection($"amqp://guest:guest@127.0.0.1:{unreachablePort}/", "npon.consumer.timing"))
        await using (var realConsumer = new MockLifecycleConsumer(realConn))
        {
            var sw = Stopwatch.StartNew();
            await realConsumer.StartAsync();
            sw.Stop();

            Assert.False(realConn.IsConnected);
            Assert.True(sw.ElapsedMilliseconds <= 2000,
                $"Consumer StartAsync against unreachable broker took {sw.ElapsedMilliseconds}ms; expected <= 2000ms.");
            await realConsumer.StopAsync();
        }

        // Part C: Failure during BasicConsumeAsync must abort/dispose the newly created consumer channel
        var failingChannelProxy = DispatchProxy.Create<IChannel, MockPoolChannelProxy>();
        var failingChannelState = (MockPoolChannelProxy)(object)failingChannelProxy;
        failingChannelState.ThrowOnBasicConsume = true;

        var lifecycleConn = new MockLifecycleRabbitConnection(failingChannelProxy);
        await using (var failingConsumer = new MockLifecycleConsumer(lifecycleConn))
        {
            await failingConsumer.StartAsync();
            Assert.True(failingChannelState.AbortedCount >= 1 || failingChannelState.DisposedCount >= 1,
                "Consumer channel opened before BasicConsumeAsync failure must be aborted/disposed.");
            await failingConsumer.StopAsync();
        }
    }

    public class MockPoolChannelProxy : DispatchProxy
    {
        public int ConsumeCount;
        public int AbortedCount;
        public int DisposedCount;
        public bool Open { get; set; } = true;
        public bool ThrowOnBasicConsume { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod == null) return null;
            switch (targetMethod.Name)
            {
                case "get_IsOpen":
                    return Open;
                case "AbortAsync":
                    Interlocked.Increment(ref AbortedCount);
                    return Task.CompletedTask;
                case "DisposeAsync":
                    Interlocked.Increment(ref DisposedCount);
                    return ValueTask.CompletedTask;
                case "BasicQosAsync":
                    return Task.CompletedTask;
                case "BasicConsumeAsync":
                    if (ThrowOnBasicConsume)
                        return Task.FromException<string>(new InvalidOperationException("Simulated BasicConsume failure."));
                    int c = Interlocked.Increment(ref ConsumeCount);
                    return Task.FromResult($"tag-{c}");
                case "add_ChannelShutdownAsync":
                case "remove_ChannelShutdownAsync":
                    return null;
                default:
                    if (targetMethod.ReturnType == typeof(Task))
                        return Task.CompletedTask;
                    if (targetMethod.ReturnType == typeof(ValueTask))
                        return ValueTask.CompletedTask;
                    return targetMethod.ReturnType.IsValueType
                        ? Activator.CreateInstance(targetMethod.ReturnType)
                        : null;
            }
        }
    }

    private sealed class SpyFailingRabbitMqConnection : IRabbitMqConnection
    {
        public int EnsureConnectedCalls;
        public int AddDefaultQueueCalls;
        public int CreateConsumerChannelCalls;

        public IChannel Channel => null!;
        public string RoutingKey => "spy.rk";
        public string ExchangeName => "spy.ex";
        public bool IsConnected => false;
        public event Func<Task>? ReconnectedAsync { add { } remove { } }

        public Task<bool> EnsureConnectedAsync() => EnsureConnectedAsync(CancellationToken.None);

        public Task<bool> EnsureConnectedAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref EnsureConnectedCalls);
            return Task.FromResult(false);
        }

        public Task<IChannel> CreateConsumerChannelAsync(ushort consumerDispatchConcurrency = 1,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref CreateConsumerChannelCalls);
            return Task.FromResult<IChannel>(null!);
        }

        public Task<string> AddDefaultQueue(string exchangeName, string queueName,
            bool isCreateNewExchangeWhenExisted = false, bool isCreateNewQueueWhenExisted = false,
            string? topicRoutingKey = null, ERabbitMqExchangeType exchangeType = ERabbitMqExchangeType.Direct)
        {
            Interlocked.Increment(ref AddDefaultQueueCalls);
            return Task.FromResult($"{exchangeName}.{queueName}");
        }

        public Task AddQueue(RabbitMqQueueProperty property, bool isCreateNewExchangeWhenExisted = false,
            bool isCreateNewQueueWhenExisted = false) => Task.CompletedTask;
    }

    private sealed class MockLifecycleRabbitConnection(IChannel channel) : IRabbitMqConnection
    {
        public IChannel Channel => channel;
        public string RoutingKey => "test.rk";
        public string ExchangeName => "test.ex";
        public bool IsConnected => channel.IsOpen;
        public event Func<Task>? ReconnectedAsync { add { } remove { } }

        public Task<string> AddDefaultQueue(string exchangeName, string queueName,
            bool isCreateNewExchangeWhenExisted = false, bool isCreateNewQueueWhenExisted = false,
            string? topicRoutingKey = null, ERabbitMqExchangeType exchangeType = ERabbitMqExchangeType.Direct)
            => Task.FromResult($"{exchangeName}.{queueName}");

        public Task AddQueue(RabbitMqQueueProperty property, bool isCreateNewExchangeWhenExisted = false,
            bool isCreateNewQueueWhenExisted = false) => Task.CompletedTask;
    }

    private sealed class MockLifecycleConsumer(IRabbitMqConnection conn)
        : RabbitMqConsumer<TestBrokerMessage>(conn, NullLogger<RabbitMqConsumer<TestBrokerMessage>>.Instance)
    {
        public override void AddHandler() => Handler = _ => Task.CompletedTask;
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

    [Fact]
    public async Task SagaAuditChannel_Complete_SetsIsCompletedAndDrainsCleanly()
    {
        using var channel = new Common.Extensions.NpOn.Saga.SagaAuditChannel(capacity: 16);
        Assert.False(channel.IsCompleted);

        Assert.True(channel.TryWrite(new Common.Extensions.NpOn.Saga.SagaAuditBatch([
            new Common.Extensions.NpOn.Saga.SagaEntityAudit
            {
                EntityTypeName = "orders",
                CompositeKey = "k1",
                OperationType = Common.Extensions.NpOn.CommonEnums.EMergeClassification.Inserted,
                FromVersion = 0,
                ToVersion = 1
            }
        ])));

        channel.Complete();
        Assert.True(channel.IsCompleted);
        Assert.False(channel.TryWrite(new Common.Extensions.NpOn.Saga.SagaAuditBatch([])));

        int drained = 0;
        await foreach (var batch in channel.Reader.ReadAllAsync())
        {
            drained += batch.Audits.Count;
        }
        Assert.Equal(1, drained);
    }

    #endregion
}
