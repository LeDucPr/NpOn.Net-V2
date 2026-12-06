using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.NpOn.MinIoExtCm.Commands;
using Common.Infrastructures.NpOn.MinIoExtCm.Results;
using Minio;
using Minio.DataModel.Args;
using Minio.DataModel.ObjectLock;

namespace Common.Infrastructures.NpOn.MinIoExtCm.Connections;

public class MinIoDriver : NpOnDbDriver
{
    private IMinioClient? _client;

    public sealed override string Name { get; set; } = "NpOn-V2.MinIoDriver";
    public sealed override string Version { get; set; } = "1.0";

    public override bool IsValidSession => _client != null;
    public override EDbPoolStrategy? PreferredPoolStrategy => EDbPoolStrategy.MultiplexedSingleton;

    public MinIoConnectOptions MinIoOption =>
        Option as MinIoConnectOptions ?? throw new InvalidOperationException("Option must be MinIoConnectOptions.");

    public MinIoDriver(INpOnConnectOption option) : base(option)
    {
    }

    public override object? GetConnection() => _client;

    public override Task ConnectAsync(CancellationToken cancellationToken)
    {
        if (IsValidSession) return Task.CompletedTask;

        var opt = MinIoOption;
        if (!opt.IsConnectValid())
            throw new InvalidOperationException("MinIoConnectOptions is not valid.");

        var endpoint = !string.IsNullOrWhiteSpace(opt.Endpoint) ? opt.Endpoint : opt.ConnectionString!;
        var builder = new MinioClient()
            .WithEndpoint(endpoint)
            .WithCredentials(opt.AccessKey, opt.SecretKey)
            .WithRegion(opt.Region);

        if (opt.UseSsl)
            builder = builder.WithSSL();

        _client = builder.Build();
        Name = $"MinIO S3 ({endpoint})";
        return Task.CompletedTask;
    }

    public override Task DisconnectAsync()
    {
        var client = Interlocked.Exchange(ref _client, null);
        if (client != null)
        {
            try
            {
                client.Dispose();
            }
            catch
            {
                // Ignore dispose errors on MinIO client.
            }
        }
        return Task.CompletedTask;
    }

    public override async Task<INpOnWrapperResult> Execute(IBaseNpOnDbCommand? command)
    {
        if (!IsValidSession || _client == null)
            return new MinIoWrapperResult().SetFail(EDbError.Connection);

        if (command is not MinIoCommand minIoCmd)
            return new MinIoWrapperResult().SetFail(EDbError.Command);

        var bucket = !string.IsNullOrWhiteSpace(minIoCmd.BucketName)
            ? minIoCmd.BucketName
            : MinIoOption.DefaultBucket;

        if (string.IsNullOrWhiteSpace(bucket))
            return new MinIoWrapperResult().SetFail(EDbError.CommandParam);

        try
        {
            return minIoCmd.Operation switch
            {
                EMinIoOperation.EnsureBucket => await EnsureBucketAsync(bucket, minIoCmd.ObjectLockConfig != null),
                EMinIoOperation.PutObject => await PutObjectAsync(bucket, minIoCmd),
                EMinIoOperation.GetObject => await GetObjectAsync(bucket, minIoCmd.ObjectKey),
                EMinIoOperation.StatObject => await StatObjectAsync(bucket, minIoCmd.ObjectKey),
                EMinIoOperation.RemoveObject => await RemoveObjectAsync(bucket, minIoCmd.ObjectKey),
                EMinIoOperation.ListObjects => await ListObjectsAsync(bucket, minIoCmd.Prefix, minIoCmd.Recursive),
                EMinIoOperation.SetObjectRetention => await SetObjectRetentionAsync(bucket, minIoCmd),
                EMinIoOperation.SetLegalHold => await SetLegalHoldAsync(bucket, minIoCmd),
                _ => new MinIoWrapperResult().SetFail(EDbError.CommandNotSupported)
            };
        }
        catch (Exception ex)
        {
            return new MinIoWrapperResult().SetFail(ex);
        }
        finally
        {
            ResetSessionTimeout();
        }
    }

    private async Task<INpOnWrapperResult> EnsureBucketAsync(string bucket, bool withObjectLock)
    {
        var exists = await _client!.BucketExistsAsync(new BucketExistsArgs().WithBucket(bucket));
        if (!exists)
        {
            var makeArgs = new MakeBucketArgs().WithBucket(bucket);
            if (withObjectLock)
                makeArgs = makeArgs.WithObjectLock();
            await _client.MakeBucketAsync(makeArgs);
        }

        return new MinIoWrapperResult().SetObject(new MinIoObjectMetadata
        {
            BucketName = bucket,
            ObjectKey = string.Empty,
            ContentType = "application/x-bucket"
        });
    }

    private async Task<INpOnWrapperResult> PutObjectAsync(string bucket, MinIoCommand cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd.ObjectKey) || cmd.Payload == null)
            return new MinIoWrapperResult().SetFail(EDbError.CommandParam);

        using var ms = new MemoryStream(cmd.Payload, writable: false);
        var putArgs = new PutObjectArgs()
            .WithBucket(bucket)
            .WithObject(cmd.ObjectKey)
            .WithStreamData(ms)
            .WithObjectSize(ms.Length)
            .WithContentType(cmd.ContentType);

        if (cmd.Metadata is { Count: > 0 })
            putArgs = putArgs.WithHeaders(cmd.Metadata);

        var response = await _client!.PutObjectAsync(putArgs);

        var lockCfg = cmd.ObjectLockConfig ?? MinIoOption.ObjectLock;
        DateTime? retainUntil = null;
        if (lockCfg != null && lockCfg.Mode != EMinIoRetentionMode.None)
        {
            retainUntil = lockCfg.ComputeRetainUntilDateUtc();
            var mode = lockCfg.Mode == EMinIoRetentionMode.Compliance
                ? ObjectRetentionMode.COMPLIANCE
                : ObjectRetentionMode.GOVERNANCE;

            await _client.SetObjectRetentionAsync(new SetObjectRetentionArgs()
                .WithBucket(bucket)
                .WithObject(cmd.ObjectKey)
                .WithRetentionMode(mode)
                .WithRetentionUntilDate(retainUntil.Value));

            if (lockCfg.LegalHoldEnabled)
            {
                await _client.SetObjectLegalHoldAsync(new SetObjectLegalHoldArgs()
                    .WithBucket(bucket)
                    .WithObject(cmd.ObjectKey)
                    .WithLegalHold(true));
            }
        }

        return new MinIoWrapperResult().SetObject(new MinIoObjectMetadata
        {
            BucketName = bucket,
            ObjectKey = cmd.ObjectKey,
            Size = cmd.Payload.LongLength,
            ETag = response.Etag ?? string.Empty,
            ContentType = cmd.ContentType,
            LastModifiedUtc = DateTime.UtcNow,
            UserMetadata = cmd.Metadata,
            RetentionMode = lockCfg?.Mode ?? EMinIoRetentionMode.None,
            RetainUntilUtc = retainUntil,
            LegalHoldEnabled = lockCfg?.LegalHoldEnabled ?? false
        });
    }

    private async Task<INpOnWrapperResult> GetObjectAsync(string bucket, string objectKey)
    {
        if (string.IsNullOrWhiteSpace(objectKey))
            return new MinIoWrapperResult().SetFail(EDbError.CommandParam);

        using var ms = new MemoryStream();
        var stat = await _client!.GetObjectAsync(new GetObjectArgs()
            .WithBucket(bucket)
            .WithObject(objectKey)
            .WithCallbackStream(stream => stream.CopyTo(ms)));

        return new MinIoWrapperResult().SetObject(new MinIoObjectMetadata
        {
            BucketName = bucket,
            ObjectKey = objectKey,
            Size = stat.Size,
            ETag = stat.ETag ?? string.Empty,
            ContentType = stat.ContentType ?? "application/octet-stream",
            LastModifiedUtc = stat.LastModified.ToUniversalTime(),
            UserMetadata = stat.MetaData
        }, ms.ToArray());
    }

    private async Task<INpOnWrapperResult> StatObjectAsync(string bucket, string objectKey)
    {
        if (string.IsNullOrWhiteSpace(objectKey))
            return new MinIoWrapperResult().SetFail(EDbError.CommandParam);

        var stat = await _client!.StatObjectAsync(new StatObjectArgs()
            .WithBucket(bucket)
            .WithObject(objectKey));

        return new MinIoWrapperResult().SetObject(new MinIoObjectMetadata
        {
            BucketName = bucket,
            ObjectKey = objectKey,
            Size = stat.Size,
            ETag = stat.ETag ?? string.Empty,
            ContentType = stat.ContentType ?? "application/octet-stream",
            LastModifiedUtc = stat.LastModified.ToUniversalTime(),
            UserMetadata = stat.MetaData
        });
    }

    private async Task<INpOnWrapperResult> RemoveObjectAsync(string bucket, string objectKey)
    {
        if (string.IsNullOrWhiteSpace(objectKey))
            return new MinIoWrapperResult().SetFail(EDbError.CommandParam);

        await _client!.RemoveObjectAsync(new RemoveObjectArgs()
            .WithBucket(bucket)
            .WithObject(objectKey));

        return new MinIoWrapperResult().SetObject(new MinIoObjectMetadata
        {
            BucketName = bucket,
            ObjectKey = objectKey
        });
    }

    private async Task<INpOnWrapperResult> ListObjectsAsync(string bucket, string? prefix, bool recursive)
    {
        var items = new List<MinIoObjectMetadata>();
        var listArgs = new ListObjectsArgs()
            .WithBucket(bucket)
            .WithRecursive(recursive);
        if (!string.IsNullOrWhiteSpace(prefix))
            listArgs = listArgs.WithPrefix(prefix);

        await foreach (var item in _client!.ListObjectsEnumAsync(listArgs))
        {
            items.Add(new MinIoObjectMetadata
            {
                BucketName = bucket,
                ObjectKey = item.Key,
                Size = (long)item.Size,
                ETag = item.ETag ?? string.Empty,
                LastModifiedUtc = item.LastModifiedDateTime?.ToUniversalTime() ?? DateTime.UtcNow
            });
        }

        return new MinIoWrapperResult().SetObjects(items);
    }

    private async Task<INpOnWrapperResult> SetObjectRetentionAsync(string bucket, MinIoCommand cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd.ObjectKey) || cmd.ObjectLockConfig == null)
            return new MinIoWrapperResult().SetFail(EDbError.CommandParam);

        var retainUntil = cmd.ObjectLockConfig.ComputeRetainUntilDateUtc();
        var mode = cmd.ObjectLockConfig.Mode == EMinIoRetentionMode.Compliance
            ? ObjectRetentionMode.COMPLIANCE
            : ObjectRetentionMode.GOVERNANCE;

        await _client!.SetObjectRetentionAsync(new SetObjectRetentionArgs()
            .WithBucket(bucket)
            .WithObject(cmd.ObjectKey)
            .WithRetentionMode(mode)
            .WithRetentionUntilDate(retainUntil));

        return new MinIoWrapperResult().SetObject(new MinIoObjectMetadata
        {
            BucketName = bucket,
            ObjectKey = cmd.ObjectKey,
            RetentionMode = cmd.ObjectLockConfig.Mode,
            RetainUntilUtc = retainUntil
        });
    }

    private async Task<INpOnWrapperResult> SetLegalHoldAsync(string bucket, MinIoCommand cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd.ObjectKey) || cmd.ObjectLockConfig == null)
            return new MinIoWrapperResult().SetFail(EDbError.CommandParam);

        await _client!.SetObjectLegalHoldAsync(new SetObjectLegalHoldArgs()
            .WithBucket(bucket)
            .WithObject(cmd.ObjectKey)
            .WithLegalHold(cmd.ObjectLockConfig.LegalHoldEnabled));

        return new MinIoWrapperResult().SetObject(new MinIoObjectMetadata
        {
            BucketName = bucket,
            ObjectKey = cmd.ObjectKey,
            LegalHoldEnabled = cmd.ObjectLockConfig.LegalHoldEnabled
        });
    }
}
