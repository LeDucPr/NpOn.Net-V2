using System.Collections.Concurrent;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.NpOn.RedisExtCm.Commands;
using Common.Infrastructures.NpOn.RedisExtCm.Results;
using StackExchange.Redis;

namespace Common.Infrastructures.NpOn.RedisExtCm.Connections;

public class RedisDriver : NpOnDbDriver
{
    private static readonly ConcurrentDictionary<string, long> ConnectCooldownUntilUtcTicks = new(StringComparer.Ordinal);
    private static readonly TimeSpan ConnectCooldownDuration = TimeSpan.FromSeconds(2);
    private const int DefaultFastConnectTimeoutMs = 500;
    private const int DefaultFastOperationTimeoutMs = 1000;

    private ConnectionMultiplexer? _connection;
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    public override string Name { get; set; } = "Redis";
    public override string Version { get; set; } = "Unknown";

    public override bool IsValidSession => _connection is { IsConnected: true };
    public override EDbPoolStrategy? PreferredPoolStrategy => EDbPoolStrategy.MultiplexedSingleton;

    public override object? GetConnection() => _connection;

    public RedisDriver(INpOnConnectOption option) : base(option)
    {
    }

    public override async Task ConnectAsync(CancellationToken cancellationToken)
    {
        if (IsValidSession)
        {
            return;
        }

        string? connectionString = Option.ConnectionString;
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        if (ConnectCooldownUntilUtcTicks.TryGetValue(connectionString, out long cooldownUntilTicks)
            && DateTime.UtcNow.Ticks < cooldownUntilTicks)
        {
            throw new RedisConnectionException(
                ConnectionFailureType.UnableToConnect,
                "Redis endpoint is in outage cooldown.");
        }

        await _connectLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsValidSession)
            {
                return;
            }

            if (ConnectCooldownUntilUtcTicks.TryGetValue(connectionString, out cooldownUntilTicks)
                && DateTime.UtcNow.Ticks < cooldownUntilTicks)
            {
                throw new RedisConnectionException(
                    ConnectionFailureType.UnableToConnect,
                    "Redis endpoint is in outage cooldown.");
            }

            // Replace stale / broken multiplexer when disconnected so reconnect recovers cleanly.
            if (_connection != null)
            {
                try
                {
                    await _connection.CloseAsync(allowCommandsToComplete: false).ConfigureAwait(false);
                    await _connection.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Ignore errors disposing dead multiplexer.
                }
                _connection = null;
            }

            var configOptions = ConfigurationOptions.Parse(connectionString);
            configOptions.ReconnectRetryPolicy ??= new ExponentialRetry(500, 5000);
            if (!connectionString.Contains("connectTimeout", StringComparison.OrdinalIgnoreCase))
                configOptions.ConnectTimeout = DefaultFastConnectTimeoutMs;
            if (!connectionString.Contains("syncTimeout", StringComparison.OrdinalIgnoreCase))
                configOptions.SyncTimeout = DefaultFastOperationTimeoutMs;
            if (!connectionString.Contains("asyncTimeout", StringComparison.OrdinalIgnoreCase))
                configOptions.AsyncTimeout = DefaultFastOperationTimeoutMs;
            if (!connectionString.Contains("connectRetry", StringComparison.OrdinalIgnoreCase))
                configOptions.ConnectRetry = 1;

            try
            {
                _connection = await ConnectionMultiplexer.ConnectAsync(configOptions).ConfigureAwait(false);
            }
            catch
            {
                ConnectCooldownUntilUtcTicks[connectionString] =
                    DateTime.UtcNow.Add(ConnectCooldownDuration).Ticks;
                throw;
            }

            if (_connection is { IsConnected: true })
            {
                ConnectCooldownUntilUtcTicks.TryRemove(connectionString, out _);
                var endpoints = _connection.GetEndPoints();
                if (endpoints.Length > 0)
                {
                    var server = _connection.GetServer(endpoints[0]);
                    Version = server.Version.ToString();
                    Name = $"Redis on {server.EndPoint}";
                }
            }
            else
            {
                ConnectCooldownUntilUtcTicks[connectionString] =
                    DateTime.UtcNow.Add(ConnectCooldownDuration).Ticks;
            }
        }
        finally
        {
            _connectLock.Release();
        }
    }

    public override async Task DisconnectAsync()
    {
        await _connectLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_connection != null)
            {
                try
                {
                    await _connection.CloseAsync().ConfigureAwait(false);
                    await _connection.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Ignore close errors during shutdown.
                }
                _connection = null;
            }
        }
        finally
        {
            _connectLock.Release();
        }
    }

    public override async Task<INpOnWrapperResult> Execute(IBaseNpOnDbCommand? command)
    {
        if (!IsValidSession || _connection == null)
        {
            try
            {
                await ConnectAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                return new RedisValueWrapper(new RedisValueContainer(RedisValue.Null)).SetFail(EDbError.Connection);
            }

            if (!IsValidSession || _connection == null)
            {
                return new RedisValueWrapper(new RedisValueContainer(RedisValue.Null)).SetFail(EDbError.Connection);
            }
        }

        if (command is not RedisDbCommand redisCommand)
        {
            return new RedisValueWrapper(new RedisValueContainer(RedisValue.Null))
                .SetFail(EDbError.CommandNotSupported);
        }

        try
        {
            IDatabase db = Option.DatabaseIndex == null
                ? _connection.GetDatabase()
                : _connection.GetDatabase(Option.DatabaseIndex.AsDefaultInt());

            if (redisCommand.IsSkipped)
            {
                return new RedisValueWrapper(new RedisValueContainer(true));
            }

            CommandFlags resolvedFlags = ResolveCommandFlags(redisCommand);

            return redisCommand.CommandTypeTypeType switch
            {
                ERedisCommand.Batch => await HandleBatchAsync(db, redisCommand, resolvedFlags).ConfigureAwait(false),
                ERedisCommand.Set => new RedisValueWrapper(new RedisValueContainer(
                    await db.StringSetAsync(redisCommand.Key, redisCommand.Value, redisCommand.Expiry, redisCommand.WhenCondition, resolvedFlags))),
                ERedisCommand.Get => new RedisValueWrapper(new RedisValueContainer(
                    await db.StringGetAsync(redisCommand.Key, resolvedFlags))),
                ERedisCommand.Delete => new RedisValueWrapper(new RedisValueContainer(
                    await db.KeyDeleteAsync(redisCommand.Key, resolvedFlags))),
                ERedisCommand.GetMany when redisCommand.Keys != null => redisCommand.Keys.Length == 0
                    ? new RedisValueWrapper(new RedisValueContainer(Array.Empty<RedisValue>()))
                    : new RedisValueWrapper(new RedisValueContainer(
                        await db.StringGetAsync(redisCommand.Keys, resolvedFlags))),
                ERedisCommand.SetMany when redisCommand.KeyValues != null => await HandleSetMany(db, redisCommand, resolvedFlags),
                ERedisCommand.DeleteMany when redisCommand.Keys != null => redisCommand.Keys.Length == 0
                    ? new RedisValueWrapper(new RedisValueContainer(0L))
                    : new RedisValueWrapper(new RedisValueContainer(
                        await db.KeyDeleteAsync(redisCommand.Keys, resolvedFlags))),

                // Set operations
                ERedisCommand.SetAdd => new RedisValueWrapper(new RedisValueContainer(
                    redisCommand.Values is { Length: > 0 }
                        ? await db.SetAddAsync(redisCommand.Key, redisCommand.Values, resolvedFlags)
                        : (await db.SetAddAsync(redisCommand.Key, redisCommand.Value, resolvedFlags) ? 1L : 0L))),
                ERedisCommand.SetRemove => new RedisValueWrapper(new RedisValueContainer(
                    redisCommand.Values is { Length: > 0 }
                        ? await db.SetRemoveAsync(redisCommand.Key, redisCommand.Values, resolvedFlags)
                        : (await db.SetRemoveAsync(redisCommand.Key, redisCommand.Value, resolvedFlags) ? 1L : 0L))),
                ERedisCommand.SetMembers => new RedisValueWrapper(new RedisValueContainer(
                    await db.SetMembersAsync(redisCommand.Key, resolvedFlags))),

                // Hash operations & indirect hash lookups
                ERedisCommand.HashSet when redisCommand.HashEntries != null => await HandleHashSet(db, redisCommand, resolvedFlags),
                ERedisCommand.HashGetAll => new RedisHashWrapper(
                    await db.HashGetAllAsync(redisCommand.Key, resolvedFlags)),
                ERedisCommand.HashGetMany => await HandleHashGetManyAsync(db, redisCommand.Keys, resolvedFlags).ConfigureAwait(false),
                ERedisCommand.RefHashGetAll => await HandleRefHashGetAllAsync(db, redisCommand, resolvedFlags).ConfigureAwait(false),
                ERedisCommand.SetHashGetAll => await HandleSetHashGetAllAsync(db, redisCommand, resolvedFlags).ConfigureAwait(false),

                // Pub/Sub
                ERedisCommand.Publish => await HandlePublish(redisCommand),
                ERedisCommand.Subscribe => await HandleSubscribe(redisCommand),
                ERedisCommand.Unsubscribe => await HandleUnsubscribe(redisCommand),

                _ => new RedisValueWrapper(new RedisValueContainer(RedisValue.Null))
                    .SetFail(EDbError.CommandNotSupported)
            };
        }
        catch (ObjectDisposedException)
        {
            _connection = null;
            return new RedisValueWrapper(new RedisValueContainer(RedisValue.Null)).SetFail(EDbError.Connection);
        }
        catch (RedisConnectionException)
        {
            return new RedisValueWrapper(new RedisValueContainer(RedisValue.Null)).SetFail(EDbError.Connection);
        }
        catch (Exception)
        {
            return new RedisValueWrapper(new RedisValueContainer(RedisValue.Null)).SetFail(EDbError.RedisExecute);
        }
        finally
        {
            ResetSessionTimeout();
        }
    }

    private static CommandFlags ResolveCommandFlags(RedisDbCommand redisCommand)
    {
        CommandFlags combined = CommandFlags.None;
        CommandFlags[]? configured = redisCommand.CommandFlagsUse;
        if (configured != null)
        {
            for (int i = 0; i < configured.Length; i++)
                combined |= configured[i];
        }

        if (combined == CommandFlags.None && redisCommand.AccessMode == EDbAccessMode.Read)
            return CommandFlags.PreferReplica;

        return combined;
    }

    private static async Task<RedisValueWrapper> HandleSetMany(IDatabase db, RedisDbCommand redisCommand, CommandFlags flags)
    {
        var pairs = redisCommand.KeyValues!;
        var batch = db.CreateBatch();
        var tasks = new Task<bool>[pairs.Length];
        for (int i = 0; i < pairs.Length; i++)
        {
            tasks[i] = batch.StringSetAsync(pairs[i].Key, pairs[i].Value, redisCommand.Expiry, redisCommand.WhenCondition, flags);
        }

        batch.Execute();
        bool[] results = await Task.WhenAll(tasks).ConfigureAwait(false);
        bool allSucceeded = Array.TrueForAll(results, static r => r);
        return new RedisValueWrapper(new RedisValueContainer(allSucceeded));
    }

    private static async Task<RedisValueWrapper> HandleHashSet(IDatabase db, RedisDbCommand redisCommand, CommandFlags flags)
    {
        if (redisCommand.HashEntries is { Length: > 0 })
        {
            await db.HashSetAsync(redisCommand.Key, redisCommand.HashEntries, flags).ConfigureAwait(false);
        }
        if (redisCommand.Expiry.HasValue)
        {
            await db.KeyExpireAsync(redisCommand.Key, redisCommand.Expiry, ExpireWhen.Always, flags).ConfigureAwait(false);
        }
        return new RedisValueWrapper(new RedisValueContainer(true));
    }

    private async Task<INpOnWrapperResult> HandleBatchAsync(IDatabase db, RedisDbCommand batchCommand, CommandFlags batchFlags)
    {
        var subCommands = batchCommand.BatchCommands;
        if (subCommands == null || subCommands.Count == 0)
            return new RedisValueWrapper(new RedisValueContainer(true));

        var activeOps = new List<RedisDbCommand>(subCommands.Count);
        bool allBatchCompatible = true;
        for (int i = 0; i < subCommands.Count; i++)
        {
            RedisDbCommand op = subCommands[i];
            if (op.IsSkipped) continue;
            activeOps.Add(op);
            if (op.CommandTypeTypeType is ERedisCommand.Batch or ERedisCommand.HashGetMany
                or ERedisCommand.RefHashGetAll or ERedisCommand.SetHashGetAll
                or ERedisCommand.Publish or ERedisCommand.Subscribe or ERedisCommand.Unsubscribe
                or ERedisCommand.Customize)
            {
                allBatchCompatible = false;
            }
        }

        if (activeOps.Count == 0)
            return new RedisValueWrapper(new RedisValueContainer(true));

        if (!allBatchCompatible)
        {
            INpOnWrapperResult? lastSequentialResult = null;
            for (int i = 0; i < activeOps.Count; i++)
            {
                lastSequentialResult = await Execute(activeOps[i]).ConfigureAwait(false);
                if (!lastSequentialResult.Status)
                    return lastSequentialResult;
            }

            RedisDbCommand lastSeqOp = activeOps[^1];
            return lastSeqOp.IsReadCommand && lastSequentialResult != null
                ? RedisJsonTableWrapper.FromExecuteResult(lastSequentialResult, lastSeqOp.CommandTypeTypeType)
                : new RedisValueWrapper(new RedisValueContainer(true));
        }

        IBatch batch = db.CreateBatch();
        var allTasks = new List<Task>(activeOps.Count);
        Task? lastOpTask = null;
        RedisDbCommand lastOp = activeOps[^1];

        for (int i = 0; i < activeOps.Count; i++)
        {
            RedisDbCommand op = activeOps[i];
            CommandFlags opFlags = batchCommand.AccessMode == EDbAccessMode.Write
                ? CommandFlags.None
                : batchFlags;

            Task? opTask = null;
            switch (op.CommandTypeTypeType)
            {
                case ERedisCommand.Set:
                    opTask = batch.StringSetAsync(op.Key, op.Value, op.Expiry, op.WhenCondition, opFlags);
                    allTasks.Add(opTask);
                    break;

                case ERedisCommand.Get:
                    opTask = batch.StringGetAsync(op.Key, opFlags);
                    allTasks.Add(opTask);
                    break;

                case ERedisCommand.Delete:
                    opTask = batch.KeyDeleteAsync(op.Key, opFlags);
                    allTasks.Add(opTask);
                    break;

                case ERedisCommand.GetMany:
                    if (op.Keys is { Length: > 0 })
                    {
                        opTask = batch.StringGetAsync(op.Keys, opFlags);
                        allTasks.Add(opTask);
                    }
                    break;

                case ERedisCommand.SetMany:
                    if (op.KeyValues is { Length: > 0 })
                    {
                        for (int p = 0; p < op.KeyValues.Length; p++)
                        {
                            Task t = batch.StringSetAsync(op.KeyValues[p].Key, op.KeyValues[p].Value, op.Expiry, op.WhenCondition, opFlags);
                            allTasks.Add(t);
                            opTask = t;
                        }
                    }
                    break;

                case ERedisCommand.DeleteMany:
                    if (op.Keys is { Length: > 0 })
                    {
                        opTask = batch.KeyDeleteAsync(op.Keys, opFlags);
                        allTasks.Add(opTask);
                    }
                    break;

                case ERedisCommand.SetAdd:
                    opTask = op.Values is { Length: > 0 }
                        ? batch.SetAddAsync(op.Key, op.Values, opFlags)
                        : batch.SetAddAsync(op.Key, op.Value, opFlags);
                    allTasks.Add(opTask);
                    break;

                case ERedisCommand.SetRemove:
                    opTask = op.Values is { Length: > 0 }
                        ? batch.SetRemoveAsync(op.Key, op.Values, opFlags)
                        : batch.SetRemoveAsync(op.Key, op.Value, opFlags);
                    allTasks.Add(opTask);
                    break;

                case ERedisCommand.SetMembers:
                    opTask = batch.SetMembersAsync(op.Key, opFlags);
                    allTasks.Add(opTask);
                    break;

                case ERedisCommand.HashSet:
                    if (op.HashEntries is { Length: > 0 })
                    {
                        opTask = batch.HashSetAsync(op.Key, op.HashEntries, opFlags);
                        allTasks.Add(opTask);
                    }
                    if (op.Expiry.HasValue)
                    {
                        Task expTask = batch.KeyExpireAsync(op.Key, op.Expiry, ExpireWhen.Always, opFlags);
                        allTasks.Add(expTask);
                    }
                    break;

                case ERedisCommand.HashGetAll:
                    opTask = batch.HashGetAllAsync(op.Key, opFlags);
                    allTasks.Add(opTask);
                    break;
            }

            if (i == activeOps.Count - 1)
                lastOpTask = opTask;
        }

        batch.Execute();
        if (allTasks.Count > 0)
            await Task.WhenAll(allTasks).ConfigureAwait(false);

        if (lastOp.IsReadCommand)
        {
            INpOnWrapperResult rawLast = lastOp.CommandTypeTypeType switch
            {
                ERedisCommand.Get when lastOpTask is Task<RedisValue> t =>
                    new RedisValueWrapper(new RedisValueContainer(await t.ConfigureAwait(false))),
                ERedisCommand.GetMany when lastOpTask is Task<RedisValue[]> t =>
                    new RedisValueWrapper(new RedisValueContainer(await t.ConfigureAwait(false))),
                ERedisCommand.GetMany =>
                    new RedisValueWrapper(new RedisValueContainer(Array.Empty<RedisValue>())),
                ERedisCommand.SetMembers when lastOpTask is Task<RedisValue[]> t =>
                    new RedisValueWrapper(new RedisValueContainer(await t.ConfigureAwait(false))),
                ERedisCommand.HashGetAll when lastOpTask is Task<HashEntry[]> t =>
                    new RedisHashWrapper(await t.ConfigureAwait(false)),
                _ => new RedisValueWrapper(new RedisValueContainer(RedisValue.Null))
            };
            return RedisJsonTableWrapper.FromExecuteResult(rawLast, lastOp.CommandTypeTypeType);
        }

        return new RedisValueWrapper(new RedisValueContainer(true));
    }

    private static async Task<INpOnWrapperResult> HandleHashGetManyAsync(
        IDatabase db,
        RedisKey[]? keys,
        CommandFlags flags)
    {
        if (keys is not { Length: > 0 })
            return new RedisJsonTableWrapper();

        IBatch batch = db.CreateBatch();
        var tasks = new Task<HashEntry[]>[keys.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            tasks[i] = batch.HashGetAllAsync(keys[i], flags);
        }

        batch.Execute();
        HashEntry[][] allHashes = await Task.WhenAll(tasks).ConfigureAwait(false);

        var rows = new List<IReadOnlyDictionary<string, INpOnCell>>(allHashes.Length);
        for (int i = 0; i < allHashes.Length; i++)
        {
            if (allHashes[i].Length > 0)
                rows.Add(RedisJsonTableWrapper.CreateRowFromHashEntries(allHashes[i]));
        }

        return new RedisJsonTableWrapper(rows);
    }

    private static async Task<INpOnWrapperResult> HandleRefHashGetAllAsync(
        IDatabase db,
        RedisDbCommand cmd,
        CommandFlags flags)
    {
        if (cmd.RefKeys is not { Length: > 0 })
            return new RedisJsonTableWrapper();

        var redisRefKeys = new RedisKey[cmd.RefKeys.Length];
        for (int i = 0; i < cmd.RefKeys.Length; i++)
            redisRefKeys[i] = cmd.RefKeys[i];

        RedisValue[] refValues = await db.StringGetAsync(redisRefKeys, flags).ConfigureAwait(false);

        var targetKeys = new List<RedisKey>(refValues.Length);
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < refValues.Length; i++)
        {
            if (!refValues[i].HasValue || refValues[i].IsNullOrEmpty)
                continue;

            string rawId = refValues[i].ToString();
            if (string.IsNullOrWhiteSpace(rawId) || !seenIds.Add(rawId))
                continue;

            string fullKey = string.IsNullOrEmpty(cmd.TargetPrefix) || rawId.StartsWith(cmd.TargetPrefix, StringComparison.Ordinal)
                ? rawId
                : string.Concat(cmd.TargetPrefix, rawId);
            targetKeys.Add(fullKey);
        }

        if (targetKeys.Count == 0)
            return new RedisJsonTableWrapper();

        HashEntry[][] fetchedHashes;
        if (targetKeys.Count == 1)
        {
            fetchedHashes = [await db.HashGetAllAsync(targetKeys[0], flags).ConfigureAwait(false)];
        }
        else
        {
            IBatch batch = db.CreateBatch();
            var tasks = new Task<HashEntry[]>[targetKeys.Count];
            for (int i = 0; i < targetKeys.Count; i++)
                tasks[i] = batch.HashGetAllAsync(targetKeys[i], flags);
            batch.Execute();
            fetchedHashes = await Task.WhenAll(tasks).ConfigureAwait(false);
        }

        var rows = new List<IReadOnlyDictionary<string, INpOnCell>>(fetchedHashes.Length);
        for (int i = 0; i < fetchedHashes.Length; i++)
        {
            HashEntry[] entries = fetchedHashes[i];
            if (entries.Length == 0) continue;
            if (MatchesFilterCriteria(entries, cmd.FilterCriteria, allowNullFilterSkip: false))
                rows.Add(RedisJsonTableWrapper.CreateRowFromHashEntries(entries));
        }

        return new RedisJsonTableWrapper(rows);
    }

    private static async Task<INpOnWrapperResult> HandleSetHashGetAllAsync(
        IDatabase db,
        RedisDbCommand cmd,
        CommandFlags flags)
    {
        if (string.IsNullOrWhiteSpace(cmd.Key))
            return new RedisJsonTableWrapper();

        RedisValue[] members = await db.SetMembersAsync(cmd.Key, flags).ConfigureAwait(false);
        if (members.Length == 0)
            return new RedisJsonTableWrapper();

        var targetKeys = new List<RedisKey>(members.Length);
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < members.Length; i++)
        {
            if (!members[i].HasValue || members[i].IsNullOrEmpty) continue;
            string rawId = members[i].ToString();
            if (string.IsNullOrWhiteSpace(rawId) || !seenIds.Add(rawId)) continue;

            string fullKey = string.IsNullOrEmpty(cmd.TargetPrefix) || rawId.StartsWith(cmd.TargetPrefix, StringComparison.Ordinal)
                ? rawId
                : string.Concat(cmd.TargetPrefix, rawId);
            targetKeys.Add(fullKey);
        }

        if (targetKeys.Count == 0)
            return new RedisJsonTableWrapper();

        IBatch batch = db.CreateBatch();
        var tasks = new Task<HashEntry[]>[targetKeys.Count];
        for (int i = 0; i < targetKeys.Count; i++)
            tasks[i] = batch.HashGetAllAsync(targetKeys[i], flags);

        batch.Execute();
        HashEntry[][] allHashes = await Task.WhenAll(tasks).ConfigureAwait(false);

        var matched = new List<HashEntry[]>(allHashes.Length);
        for (int i = 0; i < allHashes.Length; i++)
        {
            HashEntry[] entries = allHashes[i];
            if (entries.Length == 0) continue;
            if (MatchesFilterCriteria(entries, cmd.FilterCriteria, allowNullFilterSkip: true))
                matched.Add(entries);
        }

        if (matched.Count == 0)
            return new RedisJsonTableWrapper();

        matched.Sort(CompareHashEntriesForPaging);

        int totalRows = matched.Count;
        int start = Math.Max(0, cmd.Offset);
        if (start >= totalRows)
            return new RedisJsonTableWrapper();

        int count = cmd.Limit > 0 ? Math.Min(cmd.Limit, totalRows - start) : totalRows - start;
        var rows = new List<IReadOnlyDictionary<string, INpOnCell>>(count);
        for (int i = 0; i < count; i++)
        {
            rows.Add(RedisJsonTableWrapper.CreateRowFromHashEntries(matched[start + i], totalRows));
        }

        return new RedisJsonTableWrapper(rows);
    }

    private static int CompareHashEntriesForPaging(HashEntry[] left, HashEntry[] right)
    {
        TryGetHashField(left, "created_at", out string? leftCreated);
        TryGetHashField(right, "created_at", out string? rightCreated);
        int cmp = string.Compare(leftCreated, rightCreated, StringComparison.Ordinal);
        if (cmp != 0) return cmp;

        TryGetHashField(left, "id", out string? leftId);
        TryGetHashField(right, "id", out string? rightId);
        return string.Compare(leftId, rightId, StringComparison.Ordinal);
    }

    private static bool MatchesFilterCriteria(
        HashEntry[] entries,
        IReadOnlyList<RedisFilterCriterion>? criteria,
        bool allowNullFilterSkip)
    {
        if (criteria == null || criteria.Count == 0)
            return true;

        for (int i = 0; i < criteria.Count; i++)
        {
            RedisFilterCriterion c = criteria[i];
            if (c.IsNull)
            {
                if (allowNullFilterSkip || c.IsNegated)
                    continue;
                // Strict equality against null param (e.g. null password in auth filter) -> fail closed
                return false;
            }

            if (string.Equals(c.FieldName, "keyword", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(c.StringValue))
                    continue;

                bool keywordHit = false;
                for (int e = 0; e < entries.Length; e++)
                {
                    string fieldName = entries[e].Name.ToString();
                    if (string.Equals(fieldName, "password", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (entries[e].Value.HasValue &&
                        entries[e].Value.ToString().Contains(c.StringValue, StringComparison.OrdinalIgnoreCase))
                    {
                        keywordHit = true;
                        break;
                    }
                }

                bool passesKeyword = c.IsNegated ? !keywordHit : keywordHit;
                if (!passesKeyword) return false;
                continue;
            }

            if (string.Equals(c.FieldName, "permissions", StringComparison.OrdinalIgnoreCase) && c.IntArrayValue != null)
            {
                if (c.IntArrayValue.Length == 0)
                    continue;

                if (!TryGetHashField(entries, "permission", out string? permStr) &&
                    !TryGetHashField(entries, "permissions", out permStr))
                {
                    if (!c.IsNegated) return false;
                    continue;
                }

                if (!long.TryParse(permStr, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long hashPerm))
                {
                    if (!c.IsNegated) return false;
                    continue;
                }

                bool anyMaskMatches = false;
                for (int p = 0; p < c.IntArrayValue.Length; p++)
                {
                    int mask = c.IntArrayValue[p];
                    if ((hashPerm & mask) == mask)
                    {
                        anyMaskMatches = true;
                        break;
                    }
                }

                bool passesPerm = c.IsNegated ? !anyMaskMatches : anyMaskMatches;
                if (!passesPerm) return false;
                continue;
            }

            bool hasField = TryGetHashField(entries, c.FieldName, out string? actualVal);
            bool isSensitive = c.FieldName.Contains("password", StringComparison.OrdinalIgnoreCase)
                               || c.FieldName.Contains("token", StringComparison.OrdinalIgnoreCase)
                               || c.FieldName.Contains("secret", StringComparison.OrdinalIgnoreCase);
            StringComparison cmpMode = isSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            bool equals = hasField && string.Equals(actualVal, c.StringValue, cmpMode);
            bool passes = c.IsNegated ? !equals : equals;
            if (!passes)
                return false;
        }

        return true;
    }

    private static bool TryGetHashField(HashEntry[] entries, string fieldName, out string? value)
    {
        for (int i = 0; i < entries.Length; i++)
        {
            if (string.Equals(entries[i].Name.ToString(), fieldName, StringComparison.OrdinalIgnoreCase))
            {
                value = entries[i].Value.HasValue ? entries[i].Value.ToString() : null;
                return entries[i].Value.HasValue;
            }
        }

        value = null;
        return false;
    }

    private async Task<INpOnWrapperResult> HandlePublish(RedisDbCommand redisCommand)
    {
        if (_connection == null)
            return new RedisValueWrapper(new RedisValueContainer(RedisValue.Null)).SetFail(EDbError.Connection);

        var subscriber = _connection.GetSubscriber();
        var receiverCount = await subscriber.PublishAsync(redisCommand.Channel, redisCommand.Value);
        return new RedisValueWrapper(new RedisValueContainer(receiverCount));
    }

    private async Task<INpOnWrapperResult> HandleSubscribe(RedisDbCommand redisCommand)
    {
        if (_connection == null)
            return new RedisValueWrapper(new RedisValueContainer(RedisValue.Null)).SetFail(EDbError.Connection);

        if (redisCommand.SubscribeHandler == null)
            return new RedisValueWrapper(new RedisValueContainer(RedisValue.Null))
                .SetFail(EDbError.CommandNotSupported);

        var subscriber = _connection.GetSubscriber();
        await subscriber.SubscribeAsync(redisCommand.Channel, redisCommand.SubscribeHandler);
        return new RedisValueWrapper(new RedisValueContainer(true));
    }

    private async Task<INpOnWrapperResult> HandleUnsubscribe(RedisDbCommand redisCommand)
    {
        if (_connection == null)
            return new RedisValueWrapper(new RedisValueContainer(RedisValue.Null)).SetFail(EDbError.Connection);

        var subscriber = _connection.GetSubscriber();
        await subscriber.UnsubscribeAsync(redisCommand.Channel);
        return new RedisValueWrapper(new RedisValueContainer(true));
    }
}
