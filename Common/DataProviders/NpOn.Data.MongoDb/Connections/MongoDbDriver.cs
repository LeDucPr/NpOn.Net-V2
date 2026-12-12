using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.Transactions;
using Common.Infrastructures.NpOn.MongoDbExtCm.Bsons;
using Common.Infrastructures.NpOn.MongoDbExtCm.Results;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Clusters;

namespace Common.Infrastructures.NpOn.MongoDbExtCm.Connections;

/// <summary>
/// MongoDB driver implementation.
/// Handles the full command hierarchy:
///   Database → Collection → Document(s) → Aggregation / Index / BulkWrite.
/// </summary>
public class MongoDbDriver : NpOnDbDriver
{
    private MongoClient?              _client;
    private IMongoDatabase?           _database;
    private bool?                     _probedMultiDocTxSupport;

    public sealed override string Name    { get; set; } = "MongoDB";
    public sealed override string Version { get; set; } = "Unknown";
    public Exception? LastConnectionException { get; private set; }

    public override bool IsValidSession => _client != null && _database != null;
    public override EDbPoolStrategy? PreferredPoolStrategy => EDbPoolStrategy.MultiplexedSingleton;

    public virtual bool IsReplicaSetOrSharded =>
        _probedMultiDocTxSupport ??
        (_client?.Cluster.Description.Type is ClusterType.ReplicaSet or ClusterType.Sharded);

    public MongoDbDriver(MongoNpOnDbConnectOption option) : base(option) { }

    // ─────────────────────────────────────────────────────────────────────────
    //  Connection
    // ─────────────────────────────────────────────────────────────────────────

    public override async Task ConnectAsync(CancellationToken cancellationToken)
    {
        if (IsValidSession) return;
        cancellationToken.ThrowIfCancellationRequested();

        var staleClient = Interlocked.Exchange(ref _client, null);
        _database = null;
        _probedMultiDocTxSupport = null;
        LastConnectionException = null;
        if (staleClient != null)
        {
            try
            {
                staleClient.Dispose();
            }
            catch
            {
                // Ignore errors disposing stale client.
            }
        }

        MongoClient? createdClient = null;
        try
        {
            var settings = MongoClientSettings.FromConnectionString(Option.ConnectionString);
            settings.ServerApi = new ServerApi(ServerApiVersion.V1);
            createdClient = new MongoClient(settings);
            var database = createdClient.GetDatabase(Option.DatabaseName);

            await database.RunCommandAsync(
                (Command<BsonDocument>)"{ping: 1}", cancellationToken: cancellationToken).ConfigureAwait(false);

            var buildInfo = await database.RunCommandAsync<BsonDocument>(
                new BsonDocument("buildInfo", 1), cancellationToken: cancellationToken).ConfigureAwait(false);
            Version   = buildInfo["version"].AsString;
            Name      = $"MongoDB {Version}";
            _client   = createdClient;
            _database = database;

            try
            {
                var hello = await database.RunCommandAsync<BsonDocument>(
                    new BsonDocument("hello", 1), cancellationToken: cancellationToken).ConfigureAwait(false);
                _probedMultiDocTxSupport = hello.Contains("setName") ||
                    (hello.TryGetValue("msg", out var msgVal) && msgVal.IsString && msgVal.AsString == "isdbgrid");
            }
            catch
            {
                _probedMultiDocTxSupport = createdClient.Cluster.Description.Type is ClusterType.ReplicaSet or ClusterType.Sharded;
            }
        }
        catch (Exception ex)
        {
            LastConnectionException = ex;
            _client   = null;
            _database = null;
            _probedMultiDocTxSupport = null;
            if (createdClient != null)
            {
                try
                {
                    createdClient.Dispose();
                }
                catch
                {
                    // Ignore dispose errors on failed connect.
                }
            }
            throw;
        }
    }

    public virtual async Task<bool> ProbeSupportsMultiDocTransactionsAsync(CancellationToken cancellationToken = default)
    {
        if (!IsValidSession || _database == null || _client == null)
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
        }

        if (_probedMultiDocTxSupport.HasValue)
            return _probedMultiDocTxSupport.Value;

        if (_database == null || _client == null)
            return false;

        try
        {
            var hello = await _database.RunCommandAsync<BsonDocument>(
                new BsonDocument("hello", 1), cancellationToken: cancellationToken).ConfigureAwait(false);
            bool supported = hello.Contains("setName") ||
                (hello.TryGetValue("msg", out var msgVal) && msgVal.IsString && msgVal.AsString == "isdbgrid");
            _probedMultiDocTxSupport = supported;
            return supported;
        }
        catch
        {
            return _client.Cluster.Description.Type is ClusterType.ReplicaSet or ClusterType.Sharded;
        }
    }

    public override Task DisconnectAsync()
    {
        var client = Interlocked.Exchange(ref _client, null);
        _database = null;
        if (client != null)
        {
            try
            {
                client.Dispose();
            }
            catch
            {
                // Ignore dispose errors during disconnect.
            }
        }
        return Task.CompletedTask;
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Execute dispatcher
    // ─────────────────────────────────────────────────────────────────────────

    public override Task<INpOnWrapperResult> Execute(IBaseNpOnDbCommand? command)
        => ExecuteCore(command, forcePrimary: false);

    private async Task<INpOnWrapperResult> ExecuteCore(IBaseNpOnDbCommand? command, bool forcePrimary)
    {
        if (!IsValidSession || _database == null)
            return LastConnectionException != null
                ? new MongoResultSetWrapper().SetFail(LastConnectionException)
                : new MongoResultSetWrapper().SetFail(EDbError.Session);

        // ── Legacy MongoCommand (raw BSON filter string) ──────────────────────
        if (command is INpOnDbCommand legacyCmd && command is not MongoDbCommand)
        {
            return await ExecuteLegacy(legacyCmd);
        }

        if (command is not MongoDbCommand mongoCmd)
            return new MongoResultSetWrapper().SetFail(EDbError.Command);

        bool useSecondary = !forcePrimary && mongoCmd.AccessMode == EDbAccessMode.Read;

        try
        {
            return mongoCmd.CommandType switch
            {
                // Database level
                EMongoCommand.ListCollections  => await ExecListCollections(),
                EMongoCommand.CreateCollection => await ExecCreateCollection(mongoCmd),
                EMongoCommand.DropCollection   => await ExecDropCollection(mongoCmd),
                EMongoCommand.RunDbCommand     => await ExecRunDbCommand(mongoCmd, useSecondary),

                // Query (read) level
                EMongoCommand.FindOne          => await ExecFindOne(mongoCmd, useSecondary),
                EMongoCommand.FindMany         => await ExecFindMany(mongoCmd, useSecondary),
                EMongoCommand.CountDocuments   => await ExecCountDocuments(mongoCmd, useSecondary),
                EMongoCommand.Distinct         => await ExecDistinct(mongoCmd, useSecondary),
                EMongoCommand.Exists           => await ExecExists(mongoCmd, useSecondary),

                // Write level
                EMongoCommand.InsertOne        => await ExecInsertOne(mongoCmd),
                EMongoCommand.InsertMany       => await ExecInsertMany(mongoCmd),
                EMongoCommand.UpdateOne        => await ExecUpdateOne(mongoCmd),
                EMongoCommand.UpdateMany       => await ExecUpdateMany(mongoCmd),
                EMongoCommand.ReplaceOne       => await ExecReplaceOne(mongoCmd),
                EMongoCommand.UpsertOne        => await ExecUpsertOne(mongoCmd),
                EMongoCommand.DeleteOne        => await ExecDeleteOne(mongoCmd),
                EMongoCommand.DeleteMany       => await ExecDeleteMany(mongoCmd),

                // Bulk
                EMongoCommand.BulkWrite        => await ExecBulkWrite(mongoCmd),

                // Aggregation
                EMongoCommand.Aggregate        => await ExecAggregate(mongoCmd, useSecondary),

                // Index management
                EMongoCommand.CreateIndex      => await ExecCreateIndex(mongoCmd),
                EMongoCommand.DropIndex        => await ExecDropIndex(mongoCmd),
                EMongoCommand.ListIndexes      => await ExecListIndexes(mongoCmd),

                // Custom / raw
                EMongoCommand.Customize        => await ExecCustomize(mongoCmd, useSecondary),

                _ => new MongoResultSetWrapper().SetFail(EDbError.Command)
            };
        }
        catch (Exception ex) when (ex is MongoConnectionException
            or MongoNodeIsRecoveringException
            or MongoNotPrimaryException
            or MongoExecutionTimeoutException
            or TimeoutException
            or IOException
            or System.Net.Sockets.SocketException
            or ObjectDisposedException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new MongoResultSetWrapper().SetFail(ex);
        }
        finally
        {
            ResetSessionTimeout();
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Collection resolver
    // ─────────────────────────────────────────────────────────────────────────

    private IMongoCollection<BsonDocument> GetCollection(MongoDbCommand cmd, bool preferSecondary = false)
    {
        var name = cmd.CollectionName
                   ?? (string.IsNullOrWhiteSpace(Option.CollectionName)
                       ? throw new InvalidOperationException(
                           "No collection name specified in command or options.")
                       : Option.CollectionName);
        var collection = _database!.GetCollection<BsonDocument>(name);
        return preferSecondary
            ? collection.WithReadPreference(ReadPreference.SecondaryPreferred)
            : collection;
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Helpers
    // ─────────────────────────────────────────────────────────────────────────

    private static FindOptions<BsonDocument> BuildFindOptions(MongoDbCommand cmd)
    {
        var opts = new FindOptions<BsonDocument>();
        if (cmd.Projection != null) opts.Projection = cmd.Projection;
        if (cmd.Sort       != null) opts.Sort        = cmd.Sort;
        if (cmd.Limit.HasValue)     opts.Limit       = cmd.Limit;
        if (cmd.Skip.HasValue)      opts.Skip        = cmd.Skip;
        return opts;
    }

    private static MongoResultSetWrapper WrapScalar(long value)
    {
        var doc = new BsonDocument("value", new BsonInt64(value));
        return new MongoResultSetWrapper([doc]);
    }

    private static MongoResultSetWrapper WrapScalar(bool value)
    {
        var doc = new BsonDocument("value", new BsonBoolean(value));
        return new MongoResultSetWrapper([doc]);
    }

    private static MongoResultSetWrapper WrapAffected(long affected, string key = "affected")
    {
        var doc = new BsonDocument(key, new BsonInt64(affected));
        return new MongoResultSetWrapper([doc]);
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Legacy handler (old MongoCommand with raw BSON text)
    // ─────────────────────────────────────────────────────────────────────────

    private async Task<INpOnWrapperResult> ExecuteLegacy(INpOnDbCommand cmd)
    {
        var collectionName = Option.CollectionName;
        if (string.IsNullOrWhiteSpace(collectionName))
            return new MongoResultSetWrapper().SetFail(EDbError.Command);

        var collection = _database!.GetCollection<BsonDocument>(collectionName);
        var filterText = string.IsNullOrWhiteSpace(cmd.CommandText) ? "{}" : cmd.CommandText;
        var filter     = BsonDocument.Parse(filterText);
        var documents  = await collection.Find(filter).ToListAsync();
        return new MongoResultSetWrapper(documents);
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Database-level executors
    // ─────────────────────────────────────────────────────────────────────────

    private async Task<INpOnWrapperResult> ExecListCollections()
    {
        var cursor    = await _database!.ListCollectionNamesAsync();
        var names     = await cursor.ToListAsync();
        var documents = names.Select(n => new BsonDocument("name", n)).ToList();
        return new MongoResultSetWrapper(documents);
    }

    private async Task<INpOnWrapperResult> ExecCreateCollection(MongoDbCommand cmd)
    {
        await _database!.CreateCollectionAsync(cmd.CollectionName!);
        return new MongoResultSetWrapper([new BsonDocument("created", cmd.CollectionName)]);
    }

    private async Task<INpOnWrapperResult> ExecDropCollection(MongoDbCommand cmd)
    {
        await _database!.DropCollectionAsync(cmd.CollectionName!);
        return new MongoResultSetWrapper([new BsonDocument("dropped", cmd.CollectionName)]);
    }

    private async Task<INpOnWrapperResult> ExecRunDbCommand(MongoDbCommand cmd, bool preferSecondary = false)
    {
        if (cmd.RawDbCommand == null)
            return new MongoResultSetWrapper().SetFail(EDbError.Command);
        var result = preferSecondary
            ? await _database!.RunCommandAsync<BsonDocument>(cmd.RawDbCommand, ReadPreference.SecondaryPreferred)
            : await _database!.RunCommandAsync<BsonDocument>(cmd.RawDbCommand);
        return new MongoResultSetWrapper([result]);
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Query executors
    // ─────────────────────────────────────────────────────────────────────────

    private async Task<INpOnWrapperResult> ExecFindOne(MongoDbCommand cmd, bool preferSecondary = false)
    {
        var collection = GetCollection(cmd, preferSecondary);
        var filter     = cmd.Filter ?? new BsonDocument();
        var opts       = BuildFindOptions(cmd);
        opts.Limit     = 1;

        var cursor = await collection.FindAsync(filter, opts);
        var doc    = await cursor.FirstOrDefaultAsync();
        return doc == null
            ? new MongoResultSetWrapper([])
            : new MongoResultSetWrapper([doc]);
    }

    private async Task<INpOnWrapperResult> ExecFindMany(MongoDbCommand cmd, bool preferSecondary = false)
    {
        var collection = GetCollection(cmd, preferSecondary);
        var filter     = cmd.Filter ?? new BsonDocument();
        var opts       = BuildFindOptions(cmd);

        var cursor    = await collection.FindAsync(filter, opts);
        var documents = await cursor.ToListAsync();
        return new MongoResultSetWrapper(documents);
    }

    private async Task<INpOnWrapperResult> ExecCountDocuments(MongoDbCommand cmd, bool preferSecondary = false)
    {
        var collection = GetCollection(cmd, preferSecondary);
        var filter     = cmd.Filter ?? new BsonDocument();
        var count      = await collection.CountDocumentsAsync(filter);
        return WrapScalar(count);
    }

    private async Task<INpOnWrapperResult> ExecDistinct(MongoDbCommand cmd, bool preferSecondary = false)
    {
        if (cmd.DistinctField == null)
            return new MongoResultSetWrapper().SetFail(EDbError.Command);

        var collection = GetCollection(cmd, preferSecondary);
        var filter     = cmd.Filter ?? new BsonDocument();
        var cursor     = await collection.DistinctAsync<BsonValue>(cmd.DistinctField, filter);
        var values     = await cursor.ToListAsync();
        var docs       = values.Select(v => new BsonDocument("value", v)).ToList();
        return new MongoResultSetWrapper(docs);
    }

    private async Task<INpOnWrapperResult> ExecExists(MongoDbCommand cmd, bool preferSecondary = false)
    {
        var collection = GetCollection(cmd, preferSecondary);
        var filter     = cmd.Filter ?? new BsonDocument();
        var count      = await collection.CountDocumentsAsync(filter, new CountOptions { Limit = 1 });
        return WrapScalar(count > 0);
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Write executors
    // ─────────────────────────────────────────────────────────────────────────

    private async Task<INpOnWrapperResult> ExecInsertOne(MongoDbCommand cmd)
    {
        if (cmd.Document == null)
            return new MongoResultSetWrapper().SetFail(EDbError.Command);
        var collection = GetCollection(cmd);
        await collection.InsertOneAsync(cmd.Document);
        return new MongoResultSetWrapper([cmd.Document]);
    }

    private async Task<INpOnWrapperResult> ExecInsertMany(MongoDbCommand cmd)
    {
        if (cmd.Documents == null || cmd.Documents.Count == 0)
            return new MongoResultSetWrapper().SetFail(EDbError.Command);
        var collection = GetCollection(cmd);
        await collection.InsertManyAsync(cmd.Documents);
        return WrapAffected(cmd.Documents.Count, "inserted");
    }

    private async Task<INpOnWrapperResult> ExecUpdateOne(MongoDbCommand cmd)
    {
        if (cmd.Filter == null || cmd.UpdateDefinition == null)
            return new MongoResultSetWrapper().SetFail(EDbError.Command);
        var collection = GetCollection(cmd);
        var opts       = new UpdateOptions { IsUpsert = cmd.IsUpsert };
        var result     = await collection.UpdateOneAsync(cmd.Filter, cmd.UpdateDefinition, opts);
        return WrapAffected(result.ModifiedCount);
    }

    private async Task<INpOnWrapperResult> ExecUpdateMany(MongoDbCommand cmd)
    {
        if (cmd.Filter == null || cmd.UpdateDefinition == null)
            return new MongoResultSetWrapper().SetFail(EDbError.Command);
        var collection = GetCollection(cmd);
        var opts       = new UpdateOptions { IsUpsert = cmd.IsUpsert };
        var result     = await collection.UpdateManyAsync(cmd.Filter, cmd.UpdateDefinition, opts);
        return WrapAffected(result.ModifiedCount);
    }

    private async Task<INpOnWrapperResult> ExecReplaceOne(MongoDbCommand cmd)
    {
        if (cmd.Filter == null || cmd.Document == null)
            return new MongoResultSetWrapper().SetFail(EDbError.Command);
        var collection = GetCollection(cmd);
        var opts       = new ReplaceOptions { IsUpsert = cmd.IsUpsert };
        var result     = await collection.ReplaceOneAsync(cmd.Filter, cmd.Document, opts);
        return WrapAffected(result.ModifiedCount);
    }

    private async Task<INpOnWrapperResult> ExecUpsertOne(MongoDbCommand cmd)
    {
        if (cmd.Filter == null || cmd.UpdateDefinition == null)
            return new MongoResultSetWrapper().SetFail(EDbError.Command);
        var collection = GetCollection(cmd);
        var opts       = new UpdateOptions { IsUpsert = true };
        var result     = await collection.UpdateOneAsync(cmd.Filter, cmd.UpdateDefinition, opts);
        var affected   = result.UpsertedId != null ? 1L : result.ModifiedCount;
        return WrapAffected(affected);
    }

    private async Task<INpOnWrapperResult> ExecDeleteOne(MongoDbCommand cmd)
    {
        if (cmd.Filter == null)
            return new MongoResultSetWrapper().SetFail(EDbError.Command);
        var collection = GetCollection(cmd);
        var result     = await collection.DeleteOneAsync(cmd.Filter);
        return WrapAffected(result.DeletedCount, "deleted");
    }

    private async Task<INpOnWrapperResult> ExecDeleteMany(MongoDbCommand cmd)
    {
        if (cmd.Filter == null)
            return new MongoResultSetWrapper().SetFail(EDbError.Command);
        var collection = GetCollection(cmd);
        var result     = await collection.DeleteManyAsync(cmd.Filter);
        return WrapAffected(result.DeletedCount, "deleted");
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Bulk write executor
    // ─────────────────────────────────────────────────────────────────────────

    private async Task<INpOnWrapperResult> ExecBulkWrite(MongoDbCommand cmd)
    {
        if (cmd.BulkModels == null || cmd.BulkModels.Count == 0)
            return new MongoResultSetWrapper().SetFail(EDbError.Command);

        var collection = GetCollection(cmd);
        var models     = cmd.BulkModels.Select(m => m.Model).ToList();
        var opts       = new BulkWriteOptions { IsOrdered = cmd.IsOrderedBulk };
        var result     = await collection.BulkWriteAsync(models, opts);

        var summary = new BsonDocument
        {
            { "inserted",  result.InsertedCount  },
            { "matched",   result.MatchedCount   },
            { "modified",  result.ModifiedCount  },
            { "deleted",   result.DeletedCount   },
            { "upserted",  result.Upserts.Count  }
        };
        return new MongoResultSetWrapper([summary]);
    }

    public virtual Task<BulkWriteResult<BsonDocument>> ExecBulkWriteRawAsync(
        string collectionName,
        IReadOnlyList<WriteModel<BsonDocument>> models,
        bool isOrdered = true,
        CancellationToken cancellationToken = default) =>
        ExecBulkWriteRawAsync(collectionName, models, isOrdered, session: null, cancellationToken);

    public virtual async Task<BulkWriteResult<BsonDocument>> ExecBulkWriteRawAsync(
        string collectionName,
        IReadOnlyList<WriteModel<BsonDocument>> models,
        bool isOrdered,
        IClientSessionHandle? session,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidSession || _database == null)
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
        }

        if (_database == null)
            throw new InvalidOperationException("MongoDB session is not connected.");

        var collection = _database.GetCollection<BsonDocument>(collectionName);
        var opts = new BulkWriteOptions { IsOrdered = isOrdered };
        return session != null
            ? await collection.BulkWriteAsync(session, models, opts, cancellationToken).ConfigureAwait(false)
            : await collection.BulkWriteAsync(models, opts, cancellationToken).ConfigureAwait(false);
    }

    public virtual Task<IReadOnlyList<BsonDocument>> FindRawAsync(
        string collectionName,
        BsonDocument filter,
        BsonDocument? projection = null,
        bool majorityReadConcern = false,
        CancellationToken cancellationToken = default) =>
        FindRawAsync(collectionName, filter, projection, majorityReadConcern, session: null, cancellationToken);

    public virtual async Task<IReadOnlyList<BsonDocument>> FindRawAsync(
        string collectionName,
        BsonDocument filter,
        BsonDocument? projection,
        bool majorityReadConcern,
        IClientSessionHandle? session,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidSession || _database == null)
            await ConnectAsync(cancellationToken).ConfigureAwait(false);

        if (_database == null)
            throw new InvalidOperationException("MongoDB session is not connected.");

        var collection = majorityReadConcern
            ? _database.GetCollection<BsonDocument>(collectionName).WithReadConcern(ReadConcern.Majority)
            : _database.GetCollection<BsonDocument>(collectionName);

        var opts = new FindOptions<BsonDocument>();
        if (projection != null)
            opts.Projection = projection;

        using var cursor = session != null
            ? await collection.FindAsync(session, filter, opts, cancellationToken).ConfigureAwait(false)
            : await collection.FindAsync(filter, opts, cancellationToken).ConfigureAwait(false);
        return await cursor.ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public virtual async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<IMongoDatabase, IClientSessionHandle, CancellationToken, Task<TResult>> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        bool supported = await ProbeSupportsMultiDocTransactionsAsync(cancellationToken).ConfigureAwait(false);
        if (!supported)
        {
            throw new NotSupportedException(
                "MongoDB standalone topology does not support multi-document ACID transactions (requires ReplicaSet or Sharded cluster).");
        }

        using var session = await _client!.StartSessionAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        session.StartTransaction();
        try
        {
            var result = await action(_database!, session, cancellationToken).ConfigureAwait(false);
            await session.CommitTransactionAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch
        {
            try
            {
                await session.AbortTransactionAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Ignore abort errors
            }
            throw;
        }
        finally
        {
            ResetSessionTimeout();
        }
    }

    public override async Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>> ExecuteWithTransaction(
        IEnumerable<IBaseNpOnDbCommand> commands,
        CancellationToken cancellationToken = default)
    {
        bool supported = await ProbeSupportsMultiDocTransactionsAsync(cancellationToken).ConfigureAwait(false);
        if (!supported)
        {
            throw new NotSupportedException(
                "MongoDB standalone topology does not support multi-document ACID transactions (requires ReplicaSet or Sharded cluster).");
        }

        return await ExecuteInTransactionAsync(async (_, _, ct) =>
        {
            var results = new Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>();
            foreach (var cmd in commands)
            {
                ct.ThrowIfCancellationRequested();
                var res = await ExecuteCore(cmd, forcePrimary: true).ConfigureAwait(false);
                results[cmd] = res;
                if (!res.Status)
                {
                    throw res.LastException ?? new InvalidOperationException(res.ErrorMessage ?? "MongoDB transaction command failed.");
                }
            }
            return results;
        }, cancellationToken).ConfigureAwait(false);
    }

    protected override Task<INpOnDbTransaction> CreateTransaction(CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException(
            "MongoDB uses IClientSessionHandle transactions via ExecuteInTransactionAsync (ReplicaSet/Sharded only).");
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Aggregation executor
    // ─────────────────────────────────────────────────────────────────────────

    private async Task<INpOnWrapperResult> ExecAggregate(MongoDbCommand cmd, bool preferSecondary = false)
    {
        if (cmd.Pipeline == null || cmd.Pipeline.Count == 0)
            return new MongoResultSetWrapper().SetFail(EDbError.Command);

        var collection = GetCollection(cmd, preferSecondary);
        var pipeline   = PipelineDefinition<BsonDocument, BsonDocument>
                            .Create(cmd.Pipeline.ToList());

        var cursor    = await collection.AggregateAsync(pipeline);
        var documents = await cursor.ToListAsync();
        return new MongoResultSetWrapper(documents);
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Index executors
    // ─────────────────────────────────────────────────────────────────────────

    private async Task<INpOnWrapperResult> ExecCreateIndex(MongoDbCommand cmd)
    {
        if (cmd.IndexKeys == null || cmd.IndexKeys.Count == 0)
            return new MongoResultSetWrapper().SetFail(EDbError.Command);

        var collection = GetCollection(cmd);
        var keyDoc     = new BsonDocument();
        foreach (var key in cmd.IndexKeys)
            keyDoc.Add(key.Field, key.Direction);

        var model = new CreateIndexModel<BsonDocument>(
            keyDoc,
            new CreateIndexOptions
            {
                Name   = cmd.IndexName,
                Unique = cmd.IsUniqueIndex
            });

        var indexName = await collection.Indexes.CreateOneAsync(model);
        return new MongoResultSetWrapper([new BsonDocument("indexName", indexName)]);
    }

    private async Task<INpOnWrapperResult> ExecDropIndex(MongoDbCommand cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd.IndexName))
            return new MongoResultSetWrapper().SetFail(EDbError.Command);

        var collection = GetCollection(cmd);
        await collection.Indexes.DropOneAsync(cmd.IndexName);
        return new MongoResultSetWrapper([new BsonDocument("dropped", cmd.IndexName)]);
    }

    private async Task<INpOnWrapperResult> ExecListIndexes(MongoDbCommand cmd)
    {
        var collection = GetCollection(cmd);
        var cursor     = await collection.Indexes.ListAsync();
        var indexes    = await cursor.ToListAsync();
        return new MongoResultSetWrapper(indexes);
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Custom / raw executor
    // ─────────────────────────────────────────────────────────────────────────

    private async Task<INpOnWrapperResult> ExecCustomize(MongoDbCommand cmd, bool preferSecondary = false)
    {
        var filterText = string.IsNullOrWhiteSpace(cmd.CommandText) ? "{}" : cmd.CommandText;
        var collection = GetCollection(cmd, preferSecondary);
        var filter     = BsonDocument.Parse(filterText);
        var documents  = await collection.Find(filter).ToListAsync();
        return new MongoResultSetWrapper(documents);
    }
}