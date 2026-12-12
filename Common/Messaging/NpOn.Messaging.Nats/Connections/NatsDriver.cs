using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.NpOn.NatsExtCm.Commands;
using Common.Infrastructures.NpOn.NatsExtCm.Results;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using NATS.Client.KeyValueStore;
using NATS.Client.ObjectStore;
using NATS.Net;

namespace Common.Infrastructures.NpOn.NatsExtCm.Connections;

public class NatsDriver : NpOnDbDriver
{
    private NatsClient? _client;
    private readonly NatsConnectOptions _natsOptions;

    public sealed override string Name { get; set; } = "NpOn-V2.NatsDriver";
    public sealed override string Version { get; set; } = "2.0";
    public override bool IsValidSession => _client is { Connection.ConnectionState: NatsConnectionState.Open };
    public override EDbPoolStrategy? PreferredPoolStrategy => EDbPoolStrategy.MultiplexedSingleton;

    public NatsDriver(INpOnConnectOption option) : base(option)
    {
        _natsOptions = option as NatsConnectOptions
                       ?? throw new ArgumentException($"Expected {nameof(NatsConnectOptions)}.", nameof(option));
    }

    public override object? GetConnection() => _client;

    public override async Task ConnectAsync(CancellationToken cancellationToken)
    {
        if (IsValidSession) return;

        var stale = Interlocked.Exchange(ref _client, null);
        if (stale != null)
        {
            try
            {
                await stale.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore errors disposing stale NATS client.
            }
        }

        var opts = _natsOptions.BuildNatsOpts();
        var client = new NatsClient(opts);
        try
        {
            await client.ConnectAsync().ConfigureAwait(false);
            _client = client;
            Name = $"NATS JetStream ({opts.Url})";
        }
        catch
        {
            try
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore dispose errors on failed connect.
            }
            throw;
        }
    }

    public override async Task DisconnectAsync()
    {
        var client = Interlocked.Exchange(ref _client, null);
        if (client != null)
        {
            try
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore dispose errors on dropped NATS connection.
            }
        }
    }

    public override async Task<INpOnWrapperResult> Execute(IBaseNpOnDbCommand? command)
    {
        if (command is not NatsJetStreamCommand natsCmd)
            return NatsWrapperResult.Fail(EDbError.Command);

        if (!IsValidSession || _client == null)
            return NatsWrapperResult.Fail(EDbError.Connection);

        try
        {
            var js = _client.CreateJetStreamContext();

            switch (natsCmd.Operation)
            {
                case ENatsOperation.Publish:
                {
                    if (!NatsSubjectValidator.IsValidPublishSubject(natsCmd.Subject))
                        return NatsWrapperResult.Fail(EDbError.CommandParam);

                    NatsHeaders? headers = null;
                    if (natsCmd.Headers is { Count: > 0 })
                    {
                        headers = new NatsHeaders();
                        foreach (var kv in natsCmd.Headers)
                            headers.Add(kv.Key, kv.Value);
                    }

                    var ack = await js.PublishAsync(natsCmd.Subject, natsCmd.Payload ?? Array.Empty<byte>(), headers: headers);
                    ack.EnsureSuccess();

                    return new NatsWrapperResult([
                        new NatsMessageRecord
                        {
                            Subject = natsCmd.Subject,
                            Stream = ack.Stream,
                            Sequence = ack.Seq,
                            Duplicate = ack.Duplicate,
                            Payload = natsCmd.Payload
                        }
                    ]);
                }

                case ENatsOperation.CorePublish:
                {
                    if (!NatsSubjectValidator.IsValidPublishSubject(natsCmd.Subject))
                        return NatsWrapperResult.Fail(EDbError.CommandParam);

                    await _client.PublishAsync(natsCmd.Subject, natsCmd.Payload ?? Array.Empty<byte>());
                    return new NatsWrapperResult([
                        new NatsMessageRecord { Subject = natsCmd.Subject, Payload = natsCmd.Payload }
                    ]);
                }

                case ENatsOperation.StreamConfig:
                {
                    var spec = natsCmd.StreamSpec;
                    if (spec == null || string.IsNullOrWhiteSpace(spec.StreamName) || spec.Subjects.Length == 0)
                        return NatsWrapperResult.Fail(EDbError.CommandParam);

                    foreach (var s in spec.Subjects)
                    {
                        if (!NatsSubjectValidator.IsValidSubjectFilter(s))
                            return NatsWrapperResult.Fail(EDbError.CommandParam);
                    }

                    var retention = spec.Retention switch
                    {
                        ENatsRetentionPolicy.Interest => StreamConfigRetention.Interest,
                        ENatsRetentionPolicy.WorkQueue => StreamConfigRetention.Workqueue,
                        _ => StreamConfigRetention.Limits
                    };

                    var cfg = new StreamConfig(spec.StreamName, spec.Subjects)
                    {
                        NumReplicas = spec.Replicas,
                        MaxAge = spec.MaxAge,
                        MaxBytes = spec.MaxBytes,
                        Retention = retention
                    };

                    var stream = await js.CreateStreamAsync(cfg);
                    return new NatsWrapperResult([
                        new NatsMessageRecord
                        {
                            Stream = stream.Info.Config.Name,
                            Subject = string.Join(",", spec.Subjects)
                        }
                    ]);
                }

                case ENatsOperation.Consume:
                {
                    if (string.IsNullOrWhiteSpace(natsCmd.StreamName) || string.IsNullOrWhiteSpace(natsCmd.ConsumerName))
                        return NatsWrapperResult.Fail(EDbError.CommandParam);

                    var consumer = await js.CreateOrUpdateConsumerAsync(
                        natsCmd.StreamName,
                        new ConsumerConfig(natsCmd.ConsumerName));

                    var records = new List<NatsMessageRecord>();
                    var fetchOpts = new NatsJSFetchOpts
                    {
                        MaxMsgs = Math.Max(1, natsCmd.MaxMessages),
                        Expires = natsCmd.FetchTimeout
                    };

                    await foreach (var msg in consumer.FetchAsync<byte[]>(fetchOpts))
                    {
                        records.Add(new NatsMessageRecord
                        {
                            Subject = msg.Subject,
                            Stream = natsCmd.StreamName,
                            Sequence = msg.Metadata?.Sequence.Stream ?? 0,
                            Payload = msg.Data
                        });
                        await msg.AckAsync();
                    }
                    return new NatsWrapperResult(records);
                }

                case ENatsOperation.KvPut:
                {
                    if (string.IsNullOrWhiteSpace(natsCmd.BucketName) || string.IsNullOrWhiteSpace(natsCmd.Key))
                        return NatsWrapperResult.Fail(EDbError.CommandParam);

                    var kvCtx = _client.CreateKeyValueStoreContext();
                    var store = await kvCtx.CreateStoreAsync(new NatsKVConfig(natsCmd.BucketName));
                    var rev = await store.PutAsync(natsCmd.Key, natsCmd.Payload ?? Array.Empty<byte>());

                    return new NatsWrapperResult([
                        new NatsMessageRecord
                        {
                            Stream = natsCmd.BucketName,
                            Key = natsCmd.Key,
                            Sequence = rev,
                            Payload = natsCmd.Payload
                        }
                    ]);
                }

                case ENatsOperation.KvGet:
                {
                    if (string.IsNullOrWhiteSpace(natsCmd.BucketName) || string.IsNullOrWhiteSpace(natsCmd.Key))
                        return NatsWrapperResult.Fail(EDbError.CommandParam);

                    var kvCtx = _client.CreateKeyValueStoreContext();
                    var store = await kvCtx.GetStoreAsync(natsCmd.BucketName);
                    var entry = await store.GetEntryAsync<byte[]>(natsCmd.Key);

                    return new NatsWrapperResult(
                        [
                            new NatsMessageRecord
                            {
                                Stream = natsCmd.BucketName,
                                Key = entry.Key,
                                Sequence = entry.Revision,
                                Payload = entry.Value
                            }
                        ],
                        entry.Value);
                }

                case ENatsOperation.KvDelete:
                {
                    if (string.IsNullOrWhiteSpace(natsCmd.BucketName) || string.IsNullOrWhiteSpace(natsCmd.Key))
                        return NatsWrapperResult.Fail(EDbError.CommandParam);

                    var kvCtx = _client.CreateKeyValueStoreContext();
                    var store = await kvCtx.GetStoreAsync(natsCmd.BucketName);
                    await store.DeleteAsync(natsCmd.Key);

                    return new NatsWrapperResult([
                        new NatsMessageRecord { Stream = natsCmd.BucketName, Key = natsCmd.Key }
                    ]);
                }

                case ENatsOperation.ObjectStorePut:
                {
                    if (string.IsNullOrWhiteSpace(natsCmd.BucketName) || string.IsNullOrWhiteSpace(natsCmd.Key) || natsCmd.Payload == null)
                        return NatsWrapperResult.Fail(EDbError.CommandParam);

                    var objCtx = _client.CreateObjectStoreContext();
                    var store = await objCtx.CreateObjectStoreAsync(new NatsObjConfig(natsCmd.BucketName));
                    var meta = await store.PutAsync(natsCmd.Key, natsCmd.Payload);

                    return new NatsWrapperResult([
                        new NatsMessageRecord
                        {
                            Stream = natsCmd.BucketName,
                            Key = meta.Name,
                            Payload = natsCmd.Payload
                        }
                    ]);
                }

                case ENatsOperation.ObjectStoreGet:
                {
                    if (string.IsNullOrWhiteSpace(natsCmd.BucketName) || string.IsNullOrWhiteSpace(natsCmd.Key))
                        return NatsWrapperResult.Fail(EDbError.CommandParam);

                    var objCtx = _client.CreateObjectStoreContext();
                    var store = await objCtx.GetObjectStoreAsync(natsCmd.BucketName);
                    var bytes = await store.GetBytesAsync(natsCmd.Key);

                    return new NatsWrapperResult(
                        [new NatsMessageRecord { Stream = natsCmd.BucketName, Key = natsCmd.Key, Payload = bytes }],
                        bytes);
                }

                default:
                    return NatsWrapperResult.Fail(EDbError.NatsExecute);
            }
        }
        catch (Exception ex)
        {
            return NatsWrapperResult.Fail(ex);
        }
        finally
        {
            ResetSessionTimeout();
        }
    }
}
