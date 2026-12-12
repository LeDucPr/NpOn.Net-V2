using System.ComponentModel.DataAnnotations;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;

namespace Common.Infrastructures.NpOn.NatsExtCm.Commands;

public enum ENatsOperation : byte
{
    [Display(Name = "Publish")] Publish = 1,
    [Display(Name = "CorePublish")] CorePublish = 2,
    [Display(Name = "Consume")] Consume = 3,
    [Display(Name = "StreamConfig")] StreamConfig = 4,
    [Display(Name = "KvPut")] KvPut = 5,
    [Display(Name = "KvGet")] KvGet = 6,
    [Display(Name = "KvDelete")] KvDelete = 7,
    [Display(Name = "ObjectStorePut")] ObjectStorePut = 8,
    [Display(Name = "ObjectStoreGet")] ObjectStoreGet = 9,
}

public enum ENatsRetentionPolicy : byte
{
    [Display(Name = "Limits")] Limits = 0,
    [Display(Name = "Interest")] Interest = 1,
    [Display(Name = "WorkQueue")] WorkQueue = 2,
}

/// <summary>
/// Configuration specification for declaring a NATS JetStream stream.
/// </summary>
public sealed record NatsStreamSpec
{
    public string StreamName { get; set; } = string.Empty;
    public string[] Subjects { get; set; } = [];
    public int Replicas { get; set; } = 1;
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromDays(7);
    public long MaxBytes { get; set; } = -1;
    public ENatsRetentionPolicy Retention { get; set; } = ENatsRetentionPolicy.Limits;
}

/// <summary>
/// Unified UDAL command for NATS Core, JetStream, Key-Value Store, and Object Store operations.
/// </summary>
public sealed class NatsJetStreamCommand : IBaseNpOnDbCommand
{
    public bool IsValidCommandText => !string.IsNullOrWhiteSpace(Subject) || !string.IsNullOrWhiteSpace(StreamName) || !string.IsNullOrWhiteSpace(BucketName);
    public EDb DataBaseType => EDb.Nats;
    public EDbLanguage? DatabaseLanguage => EDb.Nats.ChooseLanguage();
    public List<INpOnDbCommandParam>? Parameters { get; set; }
    public bool IsFetchKeyInfo { get; set; }
    public ENatsOperation Operation { get; set; } = ENatsOperation.Publish;
    public string Subject { get; set; } = string.Empty;
    public string StreamName { get; set; } = string.Empty;
    public string ConsumerName { get; set; } = string.Empty;
    public string BucketName { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public byte[]? Payload { get; set; }
    public int MaxMessages { get; set; } = 10;
    public TimeSpan FetchTimeout { get; set; } = TimeSpan.FromSeconds(5);
    public NatsStreamSpec? StreamSpec { get; set; }
    public Dictionary<string, string>? Headers { get; set; }

    public static NatsJetStreamCommand CreatePublish(string subject, byte[] payload, Dictionary<string, string>? headers = null)
        => new()
        {
            Operation = ENatsOperation.Publish,
            Subject = subject,
            Payload = payload,
            Headers = headers
        };

    public static NatsJetStreamCommand CreateStreamConfig(string streamName, string[] subjects, ENatsRetentionPolicy retention = ENatsRetentionPolicy.Limits)
        => new()
        {
            Operation = ENatsOperation.StreamConfig,
            StreamName = streamName,
            StreamSpec = new NatsStreamSpec
            {
                StreamName = streamName,
                Subjects = subjects,
                Retention = retention
            }
        };

    public static NatsJetStreamCommand CreateKvPut(string bucketName, string key, byte[] value)
        => new()
        {
            Operation = ENatsOperation.KvPut,
            BucketName = bucketName,
            Key = key,
            Payload = value
        };

    public static NatsJetStreamCommand CreateKvGet(string bucketName, string key)
        => new()
        {
            Operation = ENatsOperation.KvGet,
            BucketName = bucketName,
            Key = key
        };

    public static NatsJetStreamCommand CreateObjectStorePut(string bucketName, string key, byte[] payload)
        => new()
        {
            Operation = ENatsOperation.ObjectStorePut,
            BucketName = bucketName,
            Key = key,
            Payload = payload
        };

    public static NatsJetStreamCommand CreateObjectStoreGet(string bucketName, string key)
        => new()
        {
            Operation = ENatsOperation.ObjectStoreGet,
            BucketName = bucketName,
            Key = key
        };
}
