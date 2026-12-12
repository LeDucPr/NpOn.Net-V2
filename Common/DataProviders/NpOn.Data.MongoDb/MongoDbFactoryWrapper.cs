using System.Globalization;
using Common.Extensions.NpOn.BaseDbFactory.Bulk;
using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.BaseDbFactory.Saga;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.DbFactories.NpOn.MongoDbFactory.FactoryResults;
using Common.Infrastructures.NpOn.MongoDbExtCm.Bsons;
using Common.Infrastructures.NpOn.MongoDbExtCm.Connections;
using Common.Infrastructures.NpOn.MongoDbExtCm.Results;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Common.Infrastructures.DbFactories.NpOn.MongoDbFactory;

public class MongoDbFactoryWrapper : BaseDbFactoryWrapper, IMongoDbFactoryWrapper, IActionGenerator, ISagaMergeCapableWrapper
{
    public SagaEngineCapabilities SagaCapabilities
    {
        get
        {
            bool multiDocTx = Factory?.FirstValidConnection?.Driver is MongoDbDriver md && md.IsReplicaSetOrSharded;
            return BuildCapabilities(multiDocTx);
        }
    }

    public async Task<SagaEngineCapabilities> ResolveCapabilitiesAsync(CancellationToken cancellationToken = default)
    {
        if (Factory?.FirstValidConnection?.Driver is MongoDbDriver existingDriver && existingDriver.IsValidSession)
            return BuildCapabilities(existingDriver.IsReplicaSetOrSharded);

        var box = await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is not MongoDbDriver mongoDriver)
                throw new InvalidOperationException("Connection is not a valid MongoDB connection.");

            bool multiDocTx = await mongoDriver.ProbeSupportsMultiDocTransactionsAsync(cancellationToken).ConfigureAwait(false);
            return new ResultBox<SagaEngineCapabilities>(BuildCapabilities(multiDocTx));
        }, isReadOnlyOrIdempotent: true).ConfigureAwait(false);

        return box?.Value ?? SagaCapabilities;
    }

    private static SagaEngineCapabilities BuildCapabilities(bool multiDocTx) => new()
    {
        Engine = EDb.MongoDb,
        SupportsAcidOcc = true,
        SupportsReturningDelta = false,
        SupportsMultiDocAcidTransactions = multiDocTx,
        SupportsAdvisoryLocks = false,
        SupportsTransactionalOutbox = multiDocTx,
        MergeSemantics = ESagaMergeSemantics.DocumentBulkWriteCas,
        DiagnosticReason = multiDocTx
            ? "MongoDB ReplicaSet/Sharded supports single-doc BulkWrite OCC CAS and multi-doc ACID transactions."
            : "MongoDB standalone topology supports single-doc BulkWrite OCC CAS ({ _id, version }) but does NOT support multi-doc ACID transactions or atomic Outbox."
    };

    protected MongoDbFactoryWrapper(IDbDriverFactory factory, bool isUseCaching = false)
        : base(factory, isUseCaching)
    {
        DbType = EDb.MongoDb;
    }

    public MongoDbFactoryWrapper(
        string openConnectString,
        string databaseName = "np_on_db",
        string? collectionName = null,
        IObjectPoolStore? poolStore = null,
        int connectionNumber = 1,
        bool isUseCaching = true)
    {
        DbType = EDb.MongoDb;
        var opt = new MongoNpOnDbConnectOption()
            .SetConnectionString(openConnectString)
            .SetDatabaseName(databaseName);
        if (!string.IsNullOrWhiteSpace(collectionName))
            opt.SetCollectionName(collectionName);

        Factory = new MongoDbDriverFactory(opt, poolStore: poolStore, connectionNumber: connectionNumber);
        if (isUseCaching)
            this.AddToDbFactoryWrapperCache();
    }

    public MongoDbFactoryWrapper(
        INpOnConnectOption connectOption,
        IObjectPoolStore? poolStore = null,
        int connectionNumber = 1,
        bool isUseCaching = true)
    {
        DbType = EDb.MongoDb;
        if (connectOption is not MongoNpOnDbConnectOption)
            throw new ArgumentException("connectOption must be a MongoNpOnDbConnectOption");

        Factory = new MongoDbDriverFactory(connectOption, poolStore: poolStore, connectionNumber: connectionNumber);
        if (isUseCaching)
            this.AddToDbFactoryWrapperCache();
    }

    public async Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count == 0)
            return null;

        using var batch = BulkDomainRowExtractor.ExtractWithKeysPooled(
            list,
            isUseDefaultWhenNull: isUseDefaultWhenNull,
            coalesceNullStringsToEmpty: false,
            pruneAllDefaultColumns: !isUseDefaultWhenNull);

        string collection = SagaAdapterHelpers.StripDefaultPostgresSchema(batch.TableName);
        var models = new List<MongoBulkModel>(batch.RowCount);
        for (int r = 0; r < batch.RowCount; r++)
        {
            models.Add(MongoBulkModel.Insert(BuildDocument(batch.ColumnNames, batch.PrimaryKeyColumns, batch.Rows[r])));
        }

        return await ExecuteAsync(MongoDbCommand.ForBulkWrite(models).WithCollection(collection)).ConfigureAwait(false);
    }

    public async Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count == 0)
            return null;

        using var batch = BulkDomainRowExtractor.ExtractWithKeysPooled(
            list,
            isUseDefaultWhenNull: isUseDefaultWhenNull,
            coalesceNullStringsToEmpty: false,
            pruneAllDefaultColumns: !isUseDefaultWhenNull);

        string collection = SagaAdapterHelpers.StripDefaultPostgresSchema(batch.TableName);
        var models = BuildUpsertModels(batch.ColumnNames, batch.PrimaryKeyColumns, batch.Rows, upsert: false);
        return await ExecuteAsync(MongoDbCommand.ForBulkWrite(models).WithCollection(collection)).ConfigureAwait(false);
    }

    public Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain =>
        BulkMerge(domains, isUseDefaultWhenNull);

    public async Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count == 0)
            return null;

        using var batch = BulkDomainRowExtractor.ExtractWithKeysPooled(
            list,
            isUseDefaultWhenNull: true,
            coalesceNullStringsToEmpty: false,
            pruneAllDefaultColumns: false);

        string collection = SagaAdapterHelpers.StripDefaultPostgresSchema(batch.TableName);
        var models = new List<MongoBulkModel>(batch.RowCount);
        for (int r = 0; r < batch.RowCount; r++)
        {
            BsonValue id = ResolveIdValue(batch.ColumnNames, batch.PrimaryKeyColumns, batch.Rows[r]);
            models.Add(MongoBulkModel.DeleteOne(new BsonDocument("_id", id)));
        }

        return await ExecuteAsync(MongoDbCommand.ForBulkWrite(models).WithCollection(collection)).ConfigureAwait(false);
    }

    public override Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand)
    {
        ArgumentNullException.ThrowIfNull(npOnExecuteCommand);
        MongoDbCommand mongoCommand = MongoDbCommand.FromExecuteCommand(npOnExecuteCommand);
        return ExecuteAsync(mongoCommand);
    }

    public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType,
        bool isUseDefaultWhenNull = false) where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        using var batch = BulkDomainRowExtractor.ExtractWithKeysPooled(
            list,
            isUseDefaultWhenNull: isUseDefaultWhenNull,
            coalesceNullStringsToEmpty: false,
            pruneAllDefaultColumns: !isUseDefaultWhenNull);

        string collection = SagaAdapterHelpers.StripDefaultPostgresSchema(batch.TableName);
        IReadOnlyList<MongoBulkModel> models = actionType switch
        {
            ERepositoryAction.Add => batch.Rows.Select(r => MongoBulkModel.Insert(BuildDocument(batch.ColumnNames, batch.PrimaryKeyColumns, r))).ToList(),
            ERepositoryAction.Update => BuildUpsertModels(batch.ColumnNames, batch.PrimaryKeyColumns, batch.Rows, upsert: false),
            ERepositoryAction.Merge => BuildUpsertModels(batch.ColumnNames, batch.PrimaryKeyColumns, batch.Rows, upsert: true),
            ERepositoryAction.Delete => batch.Rows.Select(r => MongoBulkModel.DeleteOne(new BsonDocument("_id", ResolveIdValue(batch.ColumnNames, batch.PrimaryKeyColumns, r)))).ToList(),
            _ => throw new ArgumentOutOfRangeException(nameof(actionType), actionType, null)
        };

        return MongoDbCommand.ForBulkWrite(models).WithCollection(collection);
    }

    public IBaseNpOnDbCommand? TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName)
    {
        table.CheckBuildTableActionCommand(action, tableName);
        var tableWrapper = (INpOnTableWrapper)table;
        if (tableWrapper.NameToIndexMap is not { Count: > 0 } nameMap || tableWrapper.RawData is not { Count: > 0 } rawData)
            throw new ArgumentException("Table must provide NameToIndexMap and RawData for MongoDB TableActionCommand.");

        var columns = nameMap.OrderBy(k => k.Value).Select(k => k.Key).ToArray();
        var pkColumns = tableWrapper.PrimaryKeyColumns is { Count: > 0 } ? tableWrapper.PrimaryKeyColumns.ToArray() : [];
        string collection = SagaAdapterHelpers.StripDefaultPostgresSchema(tableName);

        IReadOnlyList<MongoBulkModel> models = action switch
        {
            ERepositoryAction.Add => rawData.Select(r => MongoBulkModel.Insert(BuildDocument(columns, pkColumns, r))).ToList(),
            ERepositoryAction.Update => BuildUpsertModels(columns, pkColumns, rawData.ToArray(), upsert: false),
            ERepositoryAction.Merge => BuildUpsertModels(columns, pkColumns, rawData.ToArray(), upsert: true),
            ERepositoryAction.Delete => rawData.Select(r => MongoBulkModel.DeleteOne(new BsonDocument("_id", ResolveIdValue(columns, pkColumns, r)))).ToList(),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
        };

        return MongoDbCommand.ForBulkWrite(models).WithCollection(collection);
    }

    public async Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (table.NameToIndexMap == null || table.RawData == null)
            throw new ArgumentException("Table must provide fast-path NameToIndexMap and RawData for MongoDB BulkCopy.");

        var columns = table.NameToIndexMap.OrderBy(k => k.Value).Select(k => k.Key).ToArray();
        var pkColumns = table.PrimaryKeyColumns is { Count: > 0 } ? table.PrimaryKeyColumns.ToArray() : [];
        string collection = SagaAdapterHelpers.StripDefaultPostgresSchema(tableName);
        var models = new List<WriteModel<BsonDocument>>(table.RawData.Count);

        for (int r = 0; r < table.RawData.Count; r++)
        {
            models.Add(new InsertOneModel<BsonDocument>(BuildDocument(columns, pkColumns, table.RawData[r])));
        }

        if (models.Count == 0)
            return null;

        return await ExecuteBulkWriteWrappedAsync(collection, models).ConfigureAwait(false);
    }

    public async Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count == 0)
            return null;

        using var batch = BulkDomainRowExtractor.ExtractWithKeysPooled(
            list,
            isUseDefaultWhenNull: isUseDefaultWhenNull,
            coalesceNullStringsToEmpty: false,
            pruneAllDefaultColumns: !isUseDefaultWhenNull);

        string collection = SagaAdapterHelpers.StripDefaultPostgresSchema(batch.TableName);
        var models = new List<WriteModel<BsonDocument>>(batch.RowCount);
        for (int r = 0; r < batch.RowCount; r++)
        {
            models.Add(new InsertOneModel<BsonDocument>(BuildDocument(batch.ColumnNames, batch.PrimaryKeyColumns, batch.Rows[r])));
        }

        return await ExecuteBulkWriteWrappedAsync(collection, models).ConfigureAwait(false);
    }

    public async Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count == 0)
            return null;

        using var batch = BulkDomainRowExtractor.ExtractWithKeysPooled(
            list,
            isUseDefaultWhenNull: isUseDefaultWhenNull,
            coalesceNullStringsToEmpty: false,
            pruneAllDefaultColumns: !isUseDefaultWhenNull);

        string collection = SagaAdapterHelpers.StripDefaultPostgresSchema(batch.TableName);
        var models = new List<WriteModel<BsonDocument>>(batch.RowCount);
        for (int r = 0; r < batch.RowCount; r++)
        {
            BsonValue id = ResolveIdValue(batch.ColumnNames, batch.PrimaryKeyColumns, batch.Rows[r]);
            var setDoc = BuildSetDocument(batch.ColumnNames, batch.PrimaryKeyColumns, batch.Rows[r]);
            models.Add(new UpdateOneModel<BsonDocument>(
                new BsonDocument("_id", id),
                new BsonDocument("$set", setDoc)) { IsUpsert = true });
        }

        return await ExecuteBulkWriteWrappedAsync(collection, models).ConfigureAwait(false);
    }

    private sealed class ResultBox<T>(T value)
    {
        public T Value { get; } = value;
    }

    private async Task<INpOnWrapperResult?> ExecuteBulkWriteWrappedAsync(
        string collection,
        IReadOnlyList<WriteModel<BsonDocument>> models)
    {
        return await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is not MongoDbDriver mongoDriver)
                throw new InvalidOperationException("Connection is not a valid MongoDB connection.");

            try
            {
                var bwResult = await mongoDriver.ExecBulkWriteRawAsync(collection, models, isOrdered: true).ConfigureAwait(false);
                var summary = new BsonDocument
                {
                    { "inserted", bwResult.InsertedCount },
                    { "matched", bwResult.MatchedCount },
                    { "modified", bwResult.ModifiedCount },
                    { "deleted", bwResult.DeletedCount },
                    { "upserted", bwResult.Upserts.Count }
                };
                return (INpOnWrapperResult)new MongoResultSetWrapper([summary]);
            }
            catch (Exception ex)
            {
                return new MongoResultSetWrapper().SetFail(ex);
            }
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);
    }

    public async Task<long?> ReadVersionAsync(
        string qualifiedTable,
        string pkColumn,
        object pkValue,
        string versionColumn = "version_id",
        CancellationToken cancellationToken = default)
    {
        string collection = SagaAdapterHelpers.StripDefaultPostgresSchema(qualifiedTable);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(collection, nameof(qualifiedTable));
        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));
        ArgumentNullException.ThrowIfNull(pkValue);

        var box = await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is not MongoDbDriver mongoDriver)
                throw new InvalidOperationException("Connection is not a valid MongoDB connection.");

            var filter = new BsonDocument("_id", ToBsonValue(pkValue));
            var proj = new BsonDocument(versionColumn, 1);
            var docs = await mongoDriver.FindRawAsync(collection, filter, proj, majorityReadConcern: false, cancellationToken).ConfigureAwait(false);
            if (docs.Count == 0 || !docs[0].TryGetValue(versionColumn, out var verVal) || verVal.IsBsonNull)
                return new ResultBox<long?>(null);

            return new ResultBox<long?>(Convert.ToInt64(MongoDbUtils.ConvertBsonValue(verVal), CultureInfo.InvariantCulture));
        }).ConfigureAwait(false);

        return box!.Value;
    }

    public async Task<Dictionary<Guid, long>> ReadVersionsAsync(
        string qualifiedTable,
        string pkColumn,
        IEnumerable<Guid> pkValues,
        string versionColumn = "version_id",
        CancellationToken cancellationToken = default)
    {
        string collection = SagaAdapterHelpers.StripDefaultPostgresSchema(qualifiedTable);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(collection, nameof(qualifiedTable));
        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));
        ArgumentNullException.ThrowIfNull(pkValues);

        var distinctIds = pkValues.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (distinctIds.Length == 0)
            return new Dictionary<Guid, long>();

        var box = await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is not MongoDbDriver mongoDriver)
                throw new InvalidOperationException("Connection is not a valid MongoDB connection.");

            var idArray = new BsonArray(distinctIds.Select(id => ToBsonValue(id)));
            var filter = new BsonDocument("_id", new BsonDocument("$in", idArray));
            var proj = new BsonDocument { { "_id", 1 }, { versionColumn, 1 } };
            var docs = await mongoDriver.FindRawAsync(collection, filter, proj, majorityReadConcern: false, cancellationToken).ConfigureAwait(false);

            var map = new Dictionary<Guid, long>(docs.Count);
            foreach (var doc in docs)
            {
                if (!doc.TryGetValue("_id", out var idVal) || !doc.TryGetValue(versionColumn, out var verVal) || verVal.IsBsonNull)
                    continue;
                object? convertedId = MongoDbUtils.ConvertBsonValue(idVal);
                Guid id = convertedId switch
                {
                    Guid g => g,
                    string s when Guid.TryParse(s, out var p) => p,
                    _ => Guid.Empty
                };
                if (id != Guid.Empty)
                    map[id] = Convert.ToInt64(MongoDbUtils.ConvertBsonValue(verVal), CultureInfo.InvariantCulture);
            }
            return new ResultBox<Dictionary<Guid, long>>(map);
        }).ConfigureAwait(false);

        return box!.Value;
    }

    public IBaseNpOnDbCommand? BuildLockCommand(string lockKey)
    {
        SagaCapabilities.EnsureAdvisoryLockSupported("BuildLockCommand");
        return null;
    }

    public async Task<IReadOnlyList<(string Key, long Version)>?> ReadSnapshotPairsAsync(
        string qualifiedTable,
        string pkColumn,
        string versionColumn,
        string? whereClause = null,
        CancellationToken cancellationToken = default)
    {
        string collection = SagaAdapterHelpers.StripDefaultPostgresSchema(qualifiedTable);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(collection, nameof(qualifiedTable));
        SqlIdentifierValidator.EnsureValidIdentifier(pkColumn, nameof(pkColumn));
        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));

        BsonDocument filter = string.IsNullOrWhiteSpace(whereClause)
            ? new BsonDocument()
            : BsonDocument.Parse(whereClause);
        var proj = new BsonDocument { { "_id", 1 }, { pkColumn, 1 }, { versionColumn, 1 } };

        var box = await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is not MongoDbDriver mongoDriver)
                throw new InvalidOperationException("Connection is not a valid MongoDB connection.");

            var docs = await mongoDriver.FindRawAsync(
                collection, filter, proj, majorityReadConcern: true, cancellationToken).ConfigureAwait(false);

            var pairs = new List<(string Key, long Version)>(docs.Count);
            foreach (var doc in docs)
            {
                BsonValue? rawKey = doc.TryGetValue(pkColumn, out var pkVal) && !pkVal.IsBsonNull
                    ? pkVal
                    : (doc.TryGetValue("_id", out var idVal) && !idVal.IsBsonNull ? idVal : null);

                if (rawKey == null || !doc.TryGetValue(versionColumn, out var verVal) || verVal.IsBsonNull)
                    continue;

                object? convertedKey = MongoDbUtils.ConvertBsonValue(rawKey);
                string keyStr = convertedKey is Guid g ? g.ToString("D") : convertedKey?.ToString() ?? string.Empty;
                long ver = Convert.ToInt64(MongoDbUtils.ConvertBsonValue(verVal), CultureInfo.InvariantCulture);
                pairs.Add((keyStr, ver));
            }
            return new ResultBox<IReadOnlyList<(string Key, long Version)>>(pairs);
        }).ConfigureAwait(false);

        return box!.Value;
    }

    public async Task<SagaMergeBatchResult> ExecuteSagaMergeAsync(
        SagaMergeExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.LockKeys.Count > 0)
            SagaCapabilities.EnsureAdvisoryLockSupported(request.TableName);

        string collection = SagaAdapterHelpers.StripDefaultPostgresSchema(request.QualifiedTableName);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(collection, nameof(request.QualifiedTableName));

        var box = await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is not MongoDbDriver mongoDriver)
                throw new InvalidOperationException("Connection is not a valid MongoDB connection.");

            bool requiresMultiDocTx = request.EmitOutbox || request.ExplicitOutboxItems.Count > 0;
            bool supportsMultiDocTx = await mongoDriver.ProbeSupportsMultiDocTransactionsAsync(cancellationToken).ConfigureAwait(false);
            if (requiresMultiDocTx && !supportsMultiDocTx)
            {
                throw new NotSupportedException(
                    $"Engine 'MongoDb' standalone topology does not support multi-document ACID transactions for '{request.TableName} + Transactional Outbox' (requires ReplicaSet or Sharded cluster).");
            }

            if (request.Entities.Count == 0 && request.ExplicitOutboxItems.Count == 0)
                return new ResultBox<SagaMergeBatchResult>(new SagaMergeBatchResult());

            if (request.Entities.Count == 0)
            {
                int outboxOnly = await mongoDriver.ExecuteInTransactionAsync(async (db, session, ct) =>
                {
                    await InsertMongoOutboxRowsAsync(db, session, request.ExplicitOutboxItems, ct).ConfigureAwait(false);
                    return request.ExplicitOutboxItems.Count;
                }, cancellationToken).ConfigureAwait(false);

                return new ResultBox<SagaMergeBatchResult>(new SagaMergeBatchResult { OutboxInsertedCount = outboxOnly });
            }

            async Task<SagaMergeBatchResult> ExecuteMergeCoreAsync(IMongoDatabase? txDb, IClientSessionHandle? session, CancellationToken ct)
            {
                var idArray = new BsonArray(request.Entities.Select(e => ToBsonValue(e.PrimaryKeyValue)));
                var existingDocs = await mongoDriver.FindRawAsync(
                    collection,
                    new BsonDocument("_id", new BsonDocument("$in", idArray)),
                    projection: null,
                    majorityReadConcern: false,
                    session: session,
                    cancellationToken: ct).ConfigureAwait(false);

                var existingById = new Dictionary<BsonValue, BsonDocument>(existingDocs.Count);
                foreach (var doc in existingDocs)
                {
                    if (doc.TryGetValue("_id", out var idVal))
                        existingById[idVal] = doc;
                }

                var models = new List<WriteModel<BsonDocument>>(request.Entities.Count);
                var writtenEntities = new List<SagaMergeEntityRequest>(request.Entities.Count);
                var opKinds = new List<(SagaMergeEntityRequest Entity, bool IsInsert, bool HasChanges, long PreVer, long PostVer, List<SagaMergeDeltaField> Deltas)>(request.Entities.Count);
                bool occEnabled = request.UseOcc && request.HasNumericVersion;

                for (int r = 0; r < request.Entities.Count; r++)
                {
                    var entity = request.Entities[r];
                    BsonValue idBson = ToBsonValue(entity.PrimaryKeyValue);
                    bool existed = existingById.TryGetValue(idBson, out var existingDoc);

                    if (existed && existingDoc != null)
                    {
                        long existingVer = request.HasNumericVersion &&
                            existingDoc.TryGetValue(request.VersionColumn, out var verVal) && !verVal.IsBsonNull
                            ? Convert.ToInt64(MongoDbUtils.ConvertBsonValue(verVal), CultureInfo.InvariantCulture)
                            : 0L;

                        if (occEnabled && entity.ExpectedVersion.HasValue && existingVer != entity.ExpectedVersion.Value)
                        {
                            throw new SagaAdapterConflictException(
                                request.TableName, entity.EntityKey, entity.ExpectedVersion.Value, existingVer);
                        }

                        var setDoc = new BsonDocument();
                        var deltas = new List<SagaMergeDeltaField>(request.Columns.Count);

                        for (int c = 0; c < request.Columns.Count; c++)
                        {
                            var spec = request.Columns[c];
                            if (spec.IsPrimaryKey || spec.IsVersion || spec.MergeRule == ESagaMergeRule.ImmutableOnUpdate)
                                continue;

                            object? preVal = existingDoc.TryGetValue(spec.ColumnName, out var preBson)
                                ? MongoDbUtils.ConvertBsonValue(preBson)
                                : null;
                            object? incomingVal = SagaAdapterHelpers.NormalizeDbCell(entity.ColumnValues[c]);
                            if (!request.IsUseDefaultWhenNull && incomingVal == null && spec.MergeRule == ESagaMergeRule.Overwrite)
                                continue;

                            object? postVal = SagaAdapterHelpers.ComputeMergedFieldValue(
                                spec.MergeRule, preVal, incomingVal, spec.MemberType);

                            if (SagaAdapterHelpers.AreValuesEqual(preVal, postVal))
                                continue;

                            setDoc[spec.ColumnName] = ToBsonValue(postVal);
                            if (!spec.IsIgnored)
                            {
                                deltas.Add(new SagaMergeDeltaField(
                                    spec.ColumnName,
                                    SagaAdapterHelpers.ApplyMask(preVal, spec.MaskMode),
                                    SagaAdapterHelpers.ApplyMask(postVal, spec.MaskMode),
                                    spec.MaskMode));
                            }
                        }

                        if (setDoc.ElementCount == 0)
                        {
                            opKinds.Add((entity, false, false, existingVer, existingVer, deltas));
                            continue;
                        }

                        var filter = new BsonDocument("_id", idBson);
                        if (occEnabled && entity.ExpectedVersion.HasValue)
                            filter[request.VersionColumn] = entity.ExpectedVersion.Value;

                        var updateDoc = new BsonDocument();
                        if (setDoc.ElementCount > 0)
                            updateDoc["$set"] = setDoc;

                        long postVer = request.HasNumericVersion ? existingVer + 1 : 1L;
                        if (request.HasNumericVersion)
                            updateDoc["$inc"] = new BsonDocument(request.VersionColumn, 1L);

                        models.Add(new UpdateOneModel<BsonDocument>(filter, updateDoc) { IsUpsert = false });
                        writtenEntities.Add(entity);
                        opKinds.Add((entity, false, true, existingVer, postVer, deltas));
                    }
                    else
                    {
                        var doc = new BsonDocument("_id", idBson);
                        var deltas = new List<SagaMergeDeltaField>(request.Columns.Count);
                        long postVer = 1L;

                        for (int c = 0; c < request.Columns.Count; c++)
                        {
                            var spec = request.Columns[c];
                            object? val = SagaAdapterHelpers.NormalizeDbCell(entity.ColumnValues[c]);
                            if (spec.IsVersion && request.HasNumericVersion)
                            {
                                long v = val != null ? Convert.ToInt64(val, CultureInfo.InvariantCulture) : 0L;
                                postVer = v > 0 ? v : 1L;
                                val = postVer;
                            }
                            else if (val == null && !request.IsUseDefaultWhenNull && !spec.IsPrimaryKey)
                            {
                                continue;
                            }

                            doc[spec.ColumnName] = ToBsonValue(val);
                            if (!spec.IsIgnored && val != null)
                            {
                                deltas.Add(new SagaMergeDeltaField(
                                    spec.ColumnName, null, SagaAdapterHelpers.ApplyMask(val, spec.MaskMode), spec.MaskMode));
                            }
                        }

                        if (occEnabled)
                        {
                            models.Add(new InsertOneModel<BsonDocument>(doc));
                        }
                        else
                        {
                            models.Add(new UpdateOneModel<BsonDocument>(
                                new BsonDocument("_id", idBson),
                                new BsonDocument("$set", doc)) { IsUpsert = true });
                        }
                        writtenEntities.Add(entity);
                        opKinds.Add((entity, true, true, 0L, postVer, deltas));
                    }
                }

                if (models.Count > 0)
                {
                    if (occEnabled && models.Count > 1)
                    {
                        for (int i = 0; i < models.Count; i++)
                        {
                            var singleModel = new[] { models[i] };
                            BulkWriteResult<BsonDocument> singleRes;
                            try
                            {
                                singleRes = await mongoDriver.ExecBulkWriteRawAsync(
                                    collection, singleModel, isOrdered: true, session, ct).ConfigureAwait(false);
                            }
                            catch (MongoBulkWriteException<BsonDocument> mbwEx) when (mbwEx.WriteErrors.Any(we => we.Code == 11000))
                            {
                                var culprit = writtenEntities[i];
                                long? actual = await ReadVersionOnDriverAsync(
                                    mongoDriver, collection, culprit.PrimaryKeyValue, request.VersionColumn, ct).ConfigureAwait(false);
                                throw new SagaAdapterConflictException(
                                    request.TableName, culprit.EntityKey, culprit.ExpectedVersion ?? 0L, actual, mbwEx);
                            }

                            long singleApplied = singleRes.InsertedCount + singleRes.Upserts.Count + singleRes.MatchedCount;
                            if (singleApplied < 1)
                            {
                                var culprit = writtenEntities[i];
                                long? actual = await ReadVersionOnDriverAsync(
                                    mongoDriver, collection, culprit.PrimaryKeyValue, request.VersionColumn, ct).ConfigureAwait(false);
                                throw new SagaAdapterConflictException(
                                    request.TableName, culprit.EntityKey, culprit.ExpectedVersion ?? 0L, actual);
                            }
                        }
                    }
                    else
                    {
                        BulkWriteResult<BsonDocument> bwResult;
                        try
                        {
                            bwResult = await mongoDriver.ExecBulkWriteRawAsync(collection, models, isOrdered: true, session, ct).ConfigureAwait(false);
                        }
                        catch (MongoBulkWriteException<BsonDocument> mbwEx) when (mbwEx.WriteErrors.Any(we => we.Code == 11000))
                        {
                            var dupErr = mbwEx.WriteErrors.First(we => we.Code == 11000);
                            var culprit = dupErr.Index >= 0 && dupErr.Index < writtenEntities.Count
                                ? writtenEntities[dupErr.Index]
                                : writtenEntities[0];
                            long? actual = await ReadVersionOnDriverAsync(
                                mongoDriver, collection, culprit.PrimaryKeyValue, request.VersionColumn, ct).ConfigureAwait(false);
                            throw new SagaAdapterConflictException(
                                request.TableName, culprit.EntityKey, culprit.ExpectedVersion ?? 0L, actual, mbwEx);
                        }

                        long appliedCount = bwResult.InsertedCount + bwResult.Upserts.Count + bwResult.MatchedCount;
                        if (occEnabled && appliedCount < models.Count)
                        {
                            var culprit = writtenEntities[0];
                            long? actual = await ReadVersionOnDriverAsync(
                                mongoDriver, collection, culprit.PrimaryKeyValue, request.VersionColumn, ct).ConfigureAwait(false);
                            throw new SagaAdapterConflictException(
                                request.TableName, culprit.EntityKey, culprit.ExpectedVersion ?? 0L, actual);
                        }
                    }
                }

                int insertedCount = 0;
                int updatedCount = 0;
                int noOpCount = 0;
                int outboxCount = 0;
                var audits = new List<SagaMergeAuditRecord>(opKinds.Count);
                var autoOutboxItems = new List<SagaOutboxExplicitItem>();
                bool emitAutoOutbox = request.EmitOutbox && request.ExplicitOutboxItems.Count == 0;
                string eventPrefix = string.IsNullOrWhiteSpace(request.OutboxEventPrefix) ? request.TableName : request.OutboxEventPrefix!;

                for (int i = 0; i < opKinds.Count; i++)
                {
                    var (entity, isInsert, hasChanges, preVer, postVer, deltas) = opKinds[i];
                    if (!isInsert && !hasChanges)
                    {
                        noOpCount++;
                        audits.Add(new SagaMergeAuditRecord(
                            request.TableName, entity.EntityKey, EMergeClassification.NoOp,
                            preVer, preVer, [], null, false));
                        continue;
                    }

                    var cls = isInsert ? EMergeClassification.Inserted : EMergeClassification.Updated;
                    if (isInsert) insertedCount++;
                    else updatedCount++;

                    if (emitAutoOutbox)
                    {
                        autoOutboxItems.Add(new SagaOutboxExplicitItem(
                            entity.SagaId,
                            request.TableName,
                            entity.EntityKey,
                            entity.KeyHash,
                            preVer,
                            postVer,
                            postVer,
                            $"{eventPrefix}:{cls}",
                            JsonMode.ToJson(new { entity_key = entity.EntityKey, is_insert = isInsert })));
                    }

                    audits.Add(new SagaMergeAuditRecord(
                        request.TableName,
                        entity.EntityKey,
                        cls,
                        preVer,
                        postVer,
                        deltas,
                        SagaAdapterHelpers.SerializeDeltasJson(deltas),
                        emitAutoOutbox));
                }

                if (request.EmitOutbox && txDb != null && session != null)
                {
                    var outboxToWrite = request.ExplicitOutboxItems.Count > 0
                        ? request.ExplicitOutboxItems
                        : autoOutboxItems;

                    if (outboxToWrite.Count > 0)
                    {
                        await InsertMongoOutboxRowsAsync(txDb, session, outboxToWrite, ct).ConfigureAwait(false);
                        outboxCount = outboxToWrite.Count;
                    }
                }

                return new SagaMergeBatchResult
                {
                    InsertedCount = insertedCount,
                    UpdatedCount = updatedCount,
                    NoOpCount = noOpCount,
                    OutboxInsertedCount = outboxCount,
                    AuditRecords = audits
                };
            }

            SagaMergeBatchResult finalResult = supportsMultiDocTx && requiresMultiDocTx
                ? await mongoDriver.ExecuteInTransactionAsync(
                    (db, session, ct) => ExecuteMergeCoreAsync(db, session, ct), cancellationToken).ConfigureAwait(false)
                : await ExecuteMergeCoreAsync(null, null, cancellationToken).ConfigureAwait(false);

            return new ResultBox<SagaMergeBatchResult>(finalResult);
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);

        return box!.Value;
    }

    public async Task<int> ExecuteSagaOutboxOnlyAsync(
        IReadOnlyList<SagaOutboxExplicitItem> outboxItems,
        IReadOnlyList<string>? lockKeys = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(outboxItems);
        if (lockKeys is { Count: > 0 })
            SagaCapabilities.EnsureAdvisoryLockSupported("ExecuteSagaOutboxOnlyAsync");
        if (outboxItems.Count == 0)
            return 0;

        var box = await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is not MongoDbDriver mongoDriver)
                throw new InvalidOperationException("Connection is not a valid MongoDB connection.");

            int inserted = await mongoDriver.ExecuteInTransactionAsync(async (db, session, ct) =>
            {
                await InsertMongoOutboxRowsAsync(db, session, outboxItems, ct).ConfigureAwait(false);
                return outboxItems.Count;
            }, cancellationToken).ConfigureAwait(false);

            return new ResultBox<int>(inserted);
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);

        return box!.Value;
    }

    private static async Task InsertMongoOutboxRowsAsync(
        IMongoDatabase db,
        IClientSessionHandle session,
        IReadOnlyList<SagaOutboxExplicitItem> items,
        CancellationToken ct)
    {
        var outboxColl = db.GetCollection<BsonDocument>("saga_outbox");
        var docs = new List<BsonDocument>(items.Count);
        foreach (var item in items)
        {
            Guid sagaId = item.SagaId == Guid.Empty ? Guid.CreateVersion7() : item.SagaId;
            docs.Add(new BsonDocument
            {
                { "_id", new BsonBinaryData(sagaId, GuidRepresentation.Standard) },
                { "saga_id", new BsonBinaryData(sagaId, GuidRepresentation.Standard) },
                { "entity_type", string.IsNullOrWhiteSpace(item.EntityType) ? "unknown" : item.EntityType },
                { "key_hash", item.KeyHash },
                { "entity_key", item.EntityKey ?? string.Empty },
                { "pre_version", item.PreVersion },
                { "post_version", item.PostVersion },
                { "sequence_number", item.SequenceNumber },
                { "event_type", item.EventType },
                { "payload_json", string.IsNullOrWhiteSpace(item.PayloadJson) ? "{}" : item.PayloadJson },
                { "status", "NEW" },
                { "created_at", DateTime.UtcNow }
            });
        }
        await outboxColl.InsertManyAsync(session, docs, cancellationToken: ct).ConfigureAwait(false);
    }

    private static List<MongoBulkModel> BuildUpsertModels(
        string[] columnNames,
        string[] pkColumns,
        IReadOnlyList<object?[]> rows,
        bool upsert)
    {
        var models = new List<MongoBulkModel>(rows.Count);
        for (int r = 0; r < rows.Count; r++)
        {
            BsonValue id = ResolveIdValue(columnNames, pkColumns, rows[r]);
            BsonDocument setDoc = BuildSetDocument(columnNames, pkColumns, rows[r]);
            models.Add(MongoBulkModel.UpdateOne(
                new BsonDocument("_id", id),
                new BsonDocument("$set", setDoc),
                upsert));
        }
        return models;
    }

    private static BsonDocument BuildDocument(string[] columnNames, string[] pkColumns, object?[] row)
    {
        var doc = new BsonDocument();
        BsonValue id = ResolveIdValue(columnNames, pkColumns, row);
        doc["_id"] = id;
        for (int c = 0; c < columnNames.Length; c++)
        {
            doc[columnNames[c]] = ToBsonValue(row[c]);
        }
        return doc;
    }

    private static BsonDocument BuildSetDocument(string[] columnNames, string[] pkColumns, object?[] row)
    {
        var pkSet = new HashSet<string>(pkColumns, StringComparer.OrdinalIgnoreCase);
        var setDoc = new BsonDocument();
        for (int c = 0; c < columnNames.Length; c++)
        {
            if (pkSet.Contains(columnNames[c]))
                continue;
            setDoc[columnNames[c]] = ToBsonValue(row[c]);
        }
        return setDoc;
    }

    private static BsonValue ResolveIdValue(string[] columnNames, string[] pkColumns, object?[] row)
    {
        if (pkColumns.Length == 1)
        {
            int idx = Array.FindIndex(columnNames, c => string.Equals(c, pkColumns[0], StringComparison.OrdinalIgnoreCase));
            if (idx >= 0 && row[idx] != null)
                return ToBsonValue(row[idx]);
        }
        else if (pkColumns.Length > 1)
        {
            var parts = new string[pkColumns.Length];
            for (int i = 0; i < pkColumns.Length; i++)
            {
                int idx = Array.FindIndex(columnNames, c => string.Equals(c, pkColumns[i], StringComparison.OrdinalIgnoreCase));
                parts[i] = idx >= 0 ? row[idx]?.ToString() ?? string.Empty : string.Empty;
            }
            return BsonValue.Create(string.Join(":", parts));
        }
        return ObjectId.GenerateNewId();
    }

    private static BsonValue ToBsonValue(object? val)
    {
        if (val == null || val == DBNull.Value)
            return BsonNull.Value;
        return val switch
        {
            BsonValue bv => bv,
            Guid g => new BsonBinaryData(g, GuidRepresentation.Standard),
            DateTime dt => new BsonDateTime(dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime()),
            DateTimeOffset dto => new BsonDateTime(dto.UtcDateTime),
            decimal dec => new BsonDecimal128(dec),
            Enum e => ConvertEnumToBsonValue(e),
            _ => BsonValue.Create(val)
        };
    }

    private static BsonValue ConvertEnumToBsonValue(Enum e)
    {
        var underlying = Enum.GetUnderlyingType(e.GetType());
        if (underlying == typeof(ulong))
        {
            ulong u = Convert.ToUInt64(e, CultureInfo.InvariantCulture);
            return u <= long.MaxValue
                ? BsonValue.Create(unchecked((long)u))
                : new BsonDecimal128(new decimal(u));
        }

        if (underlying == typeof(long) || underlying == typeof(uint))
            return BsonValue.Create(Convert.ToInt64(e, CultureInfo.InvariantCulture));

        return BsonValue.Create(Convert.ToInt32(e, CultureInfo.InvariantCulture));
    }

    private static async Task<long?> ReadVersionOnDriverAsync(
        MongoDbDriver mongoDriver,
        string collection,
        object pkValue,
        string versionColumn,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(versionColumn))
            return null;

        var filter = new BsonDocument("_id", ToBsonValue(pkValue));
        var proj = new BsonDocument(versionColumn, 1);
        var docs = await mongoDriver.FindRawAsync(
            collection, filter, proj, majorityReadConcern: false, cancellationToken).ConfigureAwait(false);
        if (docs.Count == 0 || !docs[0].TryGetValue(versionColumn, out var verVal) || verVal.IsBsonNull)
            return null;

        return Convert.ToInt64(MongoDbUtils.ConvertBsonValue(verVal), CultureInfo.InvariantCulture);
    }
}
