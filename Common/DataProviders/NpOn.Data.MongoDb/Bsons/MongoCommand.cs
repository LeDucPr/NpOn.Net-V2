using System.Collections;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Common.Infrastructures.NpOn.MongoDbExtCm.Bsons;

// ─────────────────────────────────────────────────────────────────────────────
//  Index key descriptor
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>Describes a single field key in an index definition.</summary>
public sealed class MongoIndexKey
{
    public string Field { get; }

    /// <summary>1 = ascending, -1 = descending, "text" for text index, "2dsphere" for geo.</summary>
    public BsonValue Direction { get; }

    public MongoIndexKey(string field, int direction = 1) =>
        (Field, Direction) = (field, direction);

    private MongoIndexKey(string field, BsonValue direction) =>
        (Field, Direction) = (field, direction);

    /// <summary>Creates a text-index key entry.</summary>
    public static MongoIndexKey Text(string field) => new(field, "text");
}

// ─────────────────────────────────────────────────────────────────────────────
//  Bulk-write model
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>Wraps a single operation inside a BulkWrite command.</summary>
public sealed class MongoBulkModel
{
    public WriteModel<BsonDocument> Model { get; }

    private MongoBulkModel(WriteModel<BsonDocument> model) => Model = model;

    public static MongoBulkModel Insert(BsonDocument doc) =>
        new(new InsertOneModel<BsonDocument>(doc));

    public static MongoBulkModel UpdateOne(BsonDocument filter, BsonDocument update, bool upsert = false) =>
        new(new UpdateOneModel<BsonDocument>(filter, update) { IsUpsert = upsert });

    public static MongoBulkModel UpdateMany(BsonDocument filter, BsonDocument update) =>
        new(new UpdateManyModel<BsonDocument>(filter, update));

    public static MongoBulkModel DeleteOne(BsonDocument filter) =>
        new(new DeleteOneModel<BsonDocument>(filter));

    public static MongoBulkModel DeleteMany(BsonDocument filter) =>
        new(new DeleteManyModel<BsonDocument>(filter));

    public static MongoBulkModel ReplaceOne(BsonDocument filter, BsonDocument replacement, bool upsert = false) =>
        new(new ReplaceOneModel<BsonDocument>(filter, replacement) { IsUpsert = upsert });
}

// ─────────────────────────────────────────────────────────────────────────────
//  MongoDbCommand – main command class
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>
/// Unified command object for ALL MongoDB operations.
/// Mirrors the hierarchy:  Database → Collection → Document(s).
/// <para>
/// Use the static factory methods to create the right command type;
/// they are self-documenting and prevent invalid combinations.
/// </para>
/// </summary>
public class MongoDbCommand : NpOnDbCommand
{
    // ── Shared properties ─────────────────────────────────────────────────────

    /// <summary>Operation type.</summary>
    public EMongoCommand CommandType { get; }

    public override EDbAccessMode AccessMode => CommandType switch
    {
        EMongoCommand.ListCollections
            or EMongoCommand.FindOne
            or EMongoCommand.FindMany
            or EMongoCommand.CountDocuments
            or EMongoCommand.Distinct
            or EMongoCommand.Exists
            or EMongoCommand.ListIndexes
            or EMongoCommand.Customize => base.AccessMode == EDbAccessMode.Write
                ? EDbAccessMode.Write
                : EDbAccessMode.Read,
        EMongoCommand.Aggregate => PipelineHasWriteStage(Pipeline)
            ? EDbAccessMode.Write
            : (base.AccessMode == EDbAccessMode.Write ? EDbAccessMode.Write : EDbAccessMode.Read),
        EMongoCommand.RunDbCommand => base.AccessMode == EDbAccessMode.Read
            ? EDbAccessMode.Read
            : EDbAccessMode.Write,
        _ => EDbAccessMode.Write
    };

    private static bool PipelineHasWriteStage(IReadOnlyList<BsonDocument>? pipeline)
    {
        if (pipeline == null)
            return false;

        for (int i = 0; i < pipeline.Count; i++)
        {
            BsonDocument stage = pipeline[i];
            if (stage.Contains("$out") || stage.Contains("$merge"))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Override for the target collection name.
    /// If <c>null</c> the driver uses the collection configured in
    /// <c>MongoNpOnDbConnectOption.CollectionName</c>.
    /// </summary>
    public string? CollectionName { get; private set; }

    // ── Filter / query ────────────────────────────────────────────────────────

    /// <summary>BSON filter document used in Find / Update / Delete operations.</summary>
    public BsonDocument? Filter { get; private set; }

    /// <summary>Projection document (optional on FindOne / FindMany).</summary>
    public BsonDocument? Projection { get; private set; }

    /// <summary>Sort document.</summary>
    public BsonDocument? Sort { get; private set; }

    /// <summary>Maximum number of documents to return.</summary>
    public int? Limit { get; private set; }

    /// <summary>Number of documents to skip.</summary>
    public int? Skip { get; private set; }

    // ── Write ─────────────────────────────────────────────────────────────────

    /// <summary>Single document for InsertOne / ReplaceOne / UpsertOne.</summary>
    public BsonDocument? Document { get; private set; }

    /// <summary>Documents for InsertMany.</summary>
    public IReadOnlyList<BsonDocument>? Documents { get; private set; }

    /// <summary>Update definition document (e.g. <c>{ "$set": { "name": "x" } }</c>).</summary>
    public BsonDocument? UpdateDefinition { get; private set; }

    /// <summary>Upsert flag for UpdateOne / UpdateMany.</summary>
    public bool IsUpsert { get; private set; }

    // ── Aggregation ───────────────────────────────────────────────────────────

    /// <summary>Pre-built pipeline for Aggregate commands.</summary>
    public IReadOnlyList<BsonDocument>? Pipeline { get; private set; }

    // ── Bulk write ────────────────────────────────────────────────────────────

    /// <summary>Models for BulkWrite commands.</summary>
    public IReadOnlyList<MongoBulkModel>? BulkModels { get; private set; }

    /// <summary>Whether the bulk write should be ordered (default = true).</summary>
    public bool IsOrderedBulk { get; private set; } = true;

    // ── Index management ──────────────────────────────────────────────────────

    /// <summary>Index keys for CreateIndex.</summary>
    public IReadOnlyList<MongoIndexKey>? IndexKeys { get; private set; }

    /// <summary>Name of the index (used in DropIndex).</summary>
    public string? IndexName { get; private set; }

    /// <summary>Whether the index should be unique.</summary>
    public bool IsUniqueIndex { get; private set; }

    // ── Database-level commands ───────────────────────────────────────────────

    /// <summary>Raw BSON command for RunDbCommand.</summary>
    public BsonDocument? RawDbCommand { get; private set; }

    // ── Distinct ─────────────────────────────────────────────────────────────

    /// <summary>Field name used in Distinct queries.</summary>
    public string? DistinctField { get; private set; }

    // ─────────────────────────────────────────────────────────────────────────
    //  Private base constructor
    // ─────────────────────────────────────────────────────────────────────────

    private MongoDbCommand(EMongoCommand commandType, string commandText)
        : base(EDb.MongoDb, commandText)
    {
        CommandType = commandType;
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Fluent modifiers (return self for chaining)
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>Overrides the target collection at runtime.</summary>
    public MongoDbCommand WithCollection(string collectionName)
    {
        CollectionName = collectionName;
        return this;
    }

    /// <summary>Adds a projection to FindOne / FindMany.</summary>
    public MongoDbCommand WithProjection(BsonDocument projection)
    {
        Projection = projection;
        return this;
    }

    /// <summary>Convenience: project specific field names (1 = include).</summary>
    public MongoDbCommand WithProjection(params string[] includeFields)
    {
        var doc = new BsonDocument();
        foreach (var f in includeFields) doc.Add(f, 1);
        Projection = doc;
        return this;
    }

    /// <summary>Adds a sort to FindMany.</summary>
    public MongoDbCommand WithSort(BsonDocument sort)
    {
        Sort = sort;
        return this;
    }

    /// <summary>Sort by a single field.</summary>
    public MongoDbCommand WithSort(string field, bool ascending = true)
        => WithSort(new BsonDocument(field, ascending ? 1 : -1));

    /// <summary>Limits results (FindMany / Aggregate).</summary>
    public MongoDbCommand WithLimit(int limit)
    {
        Limit = limit;
        return this;
    }

    /// <summary>Skips documents (FindMany / Aggregate).</summary>
    public MongoDbCommand WithSkip(int skip)
    {
        Skip = skip;
        return this;
    }

    /// <summary>Configures paging (skip = pageIndex * pageSize, limit = pageSize).</summary>
    public MongoDbCommand WithPage(int pageIndex, int pageSize)
        => WithSkip(pageIndex * pageSize).WithLimit(pageSize);

    // ─────────────────────────────────────────────────────────────────────────
    //  Static factories – Database level
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>Lists all collections in the connected database.</summary>
    public static MongoDbCommand ForListCollections()
        => new(EMongoCommand.ListCollections, "ListCollections");

    /// <summary>Creates a new collection in the database.</summary>
    public static MongoDbCommand ForCreateCollection(string collectionName)
        => new(EMongoCommand.CreateCollection, $"CreateCollection {collectionName}")
        {
            CollectionName = collectionName
        };

    /// <summary>Drops a collection from the database.</summary>
    public static MongoDbCommand ForDropCollection(string collectionName)
        => new(EMongoCommand.DropCollection, $"DropCollection {collectionName}")
        {
            CollectionName = collectionName
        };

    /// <summary>Runs a raw BSON command against the database (e.g. <c>{ ping: 1 }</c>).</summary>
    public static MongoDbCommand ForRunDbCommand(BsonDocument command)
        => new(EMongoCommand.RunDbCommand, $"RunDbCommand {command}")
        {
            RawDbCommand = command
        };

    // ─────────────────────────────────────────────────────────────────────────
    //  Static factories – Query (read) level
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Finds a single document matching <paramref name="filter"/>.
    /// Pass <c>"{}"</c> or <c>BsonDocument.Empty</c> to match any document.
    /// </summary>
    public static MongoDbCommand ForFindOne(BsonDocument filter)
        => new(EMongoCommand.FindOne, $"FindOne {filter}")
        {
            Filter = filter
        };

    /// <inheritdoc cref="ForFindOne(BsonDocument)"/>
    public static MongoDbCommand ForFindOne(string filterJson)
        => ForFindOne(BsonDocument.Parse(filterJson));

    /// <summary>Finds all documents matching <paramref name="filter"/>.</summary>
    public static MongoDbCommand ForFindMany(BsonDocument filter)
        => new(EMongoCommand.FindMany, $"FindMany {filter}")
        {
            Filter = filter
        };

    /// <inheritdoc cref="ForFindMany(BsonDocument)"/>
    public static MongoDbCommand ForFindMany(string filterJson = "{}")
        => ForFindMany(BsonDocument.Parse(filterJson));

    /// <summary>Counts documents matching <paramref name="filter"/>.</summary>
    public static MongoDbCommand ForCount(BsonDocument? filter = null)
        => new(EMongoCommand.CountDocuments, "CountDocuments")
        {
            Filter = filter ?? new BsonDocument()
        };

    /// <summary>Returns distinct values of <paramref name="field"/> matching <paramref name="filter"/>.</summary>
    public static MongoDbCommand ForDistinct(string field, BsonDocument? filter = null)
        => new(EMongoCommand.Distinct, $"Distinct {field}")
        {
            DistinctField = field,
            Filter        = filter ?? new BsonDocument()
        };

    /// <summary>Checks whether at least one document matches <paramref name="filter"/>.</summary>
    public static MongoDbCommand ForExists(BsonDocument filter)
        => new(EMongoCommand.Exists, $"Exists {filter}")
        {
            Filter = filter
        };

    // ─────────────────────────────────────────────────────────────────────────
    //  Static factories – Write level
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>Inserts a single document.</summary>
    public static MongoDbCommand ForInsertOne(BsonDocument document)
        => new(EMongoCommand.InsertOne, "InsertOne")
        {
            Document = document
        };

    /// <summary>Inserts multiple documents in one round-trip.</summary>
    public static MongoDbCommand ForInsertMany(IReadOnlyList<BsonDocument> documents)
        => new(EMongoCommand.InsertMany, $"InsertMany ({documents.Count} docs)")
        {
            Documents = documents
        };

    /// <summary>Updates the first document matching <paramref name="filter"/>.</summary>
    public static MongoDbCommand ForUpdateOne(BsonDocument filter, BsonDocument update, bool upsert = false)
        => new(EMongoCommand.UpdateOne, $"UpdateOne {filter}")
        {
            Filter           = filter,
            UpdateDefinition = update,
            IsUpsert         = upsert
        };

    /// <summary>Updates all documents matching <paramref name="filter"/>.</summary>
    public static MongoDbCommand ForUpdateMany(BsonDocument filter, BsonDocument update)
        => new(EMongoCommand.UpdateMany, $"UpdateMany {filter}")
        {
            Filter           = filter,
            UpdateDefinition = update
        };

    /// <summary>Replaces a single document matching <paramref name="filter"/>.</summary>
    public static MongoDbCommand ForReplaceOne(BsonDocument filter, BsonDocument replacement, bool upsert = false)
        => new(EMongoCommand.ReplaceOne, $"ReplaceOne {filter}")
        {
            Filter   = filter,
            Document = replacement,
            IsUpsert = upsert
        };

    /// <summary>Upserts a single document (insert-or-update).</summary>
    public static MongoDbCommand ForUpsertOne(BsonDocument filter, BsonDocument update)
        => new(EMongoCommand.UpsertOne, $"UpsertOne {filter}")
        {
            Filter           = filter,
            UpdateDefinition = update,
            IsUpsert         = true
        };

    /// <summary>Deletes the first document matching <paramref name="filter"/>.</summary>
    public static MongoDbCommand ForDeleteOne(BsonDocument filter)
        => new(EMongoCommand.DeleteOne, $"DeleteOne {filter}")
        {
            Filter = filter
        };

    /// <summary>Deletes all documents matching <paramref name="filter"/>.</summary>
    public static MongoDbCommand ForDeleteMany(BsonDocument filter)
        => new(EMongoCommand.DeleteMany, $"DeleteMany {filter}")
        {
            Filter = filter
        };

    // ─────────────────────────────────────────────────────────────────────────
    //  Static factories – Bulk write
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Executes multiple write operations as a single bulk request.
    /// Use <see cref="MongoBulkModel"/> static helpers to build each operation.
    /// </summary>
    public static MongoDbCommand ForBulkWrite(IReadOnlyList<MongoBulkModel> models, bool ordered = true)
        => new(EMongoCommand.BulkWrite, $"BulkWrite ({models.Count} ops)")
        {
            BulkModels    = models,
            IsOrderedBulk = ordered
        };

    // ─────────────────────────────────────────────────────────────────────────
    //  Static factories – Aggregation pipeline
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Runs the given aggregation pipeline against a collection.
    /// Build your pipeline with <see cref="MongoAggregateBuilder"/>.
    /// </summary>
    public static MongoDbCommand ForAggregate(IReadOnlyList<BsonDocument> pipeline)
        => new(EMongoCommand.Aggregate, $"Aggregate ({pipeline.Count} stages)")
        {
            Pipeline = pipeline
        };

    /// <summary>
    /// Convenience overload that accepts a <see cref="MongoAggregateBuilder"/> directly.
    /// </summary>
    public static MongoDbCommand ForAggregate(MongoAggregateBuilder builder)
        => ForAggregate(builder.Build());

    // ─────────────────────────────────────────────────────────────────────────
    //  Static factories – Index management
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>Creates an index on the collection.</summary>
    public static MongoDbCommand ForCreateIndex(
        IReadOnlyList<MongoIndexKey> keys,
        string? indexName   = null,
        bool    isUnique    = false)
        => new(EMongoCommand.CreateIndex, $"CreateIndex [{string.Join(",", keys.Select(k => k.Field))}]")
        {
            IndexKeys       = keys,
            IndexName       = indexName,
            IsUniqueIndex   = isUnique
        };

    /// <summary>Drops a named index from the collection.</summary>
    public static MongoDbCommand ForDropIndex(string indexName)
        => new(EMongoCommand.DropIndex, $"DropIndex {indexName}")
        {
            IndexName = indexName
        };

    /// <summary>Lists all indexes defined on the collection.</summary>
    public static MongoDbCommand ForListIndexes()
        => new(EMongoCommand.ListIndexes, "ListIndexes");

    // ─────────────────────────────────────────────────────────────────────────
    //  Static factories – Custom / Raw
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>Sends a raw command text (BSON JSON string) for special cases.</summary>
    public static MongoDbCommand ForCustomize(string rawCommandText)
        => new(EMongoCommand.Customize, rawCommandText);

    /// <summary>
    /// Parses a JSON command descriptor from <see cref="NpOnDbExecuteCommand"/> into a typed <see cref="MongoDbCommand"/>
    /// with safe AST parameter substitution and <see cref="EQueryAccessMode"/> propagation.
    /// </summary>
    public static MongoDbCommand FromExecuteCommand(NpOnDbExecuteCommand executeCommand)
    {
        ArgumentNullException.ThrowIfNull(executeCommand);

        var paramMap = BuildParameterMap(executeCommand.Parameters);
        string rawText = executeCommand.CommandText?.Trim() ?? string.Empty;

        if (rawText.StartsWith('{'))
        {
            JsonNode? parsed = null;
            try
            {
                parsed = JsonNode.Parse(rawText);
            }
            catch
            {
                parsed = null;
            }

            if (parsed is JsonObject rootObj && rootObj.TryGetPropertyValue("op", out JsonNode? opNode))
            {
                string op = opNode?.GetValue<string>()?.Trim() ?? string.Empty;
                string? collection = rootObj.TryGetPropertyValue("collection", out JsonNode? colNode)
                    ? colNode?.GetValue<string>()
                    : null;

                BsonDocument? filter = rootObj.TryGetPropertyValue("filter", out JsonNode? filterNode) && filterNode != null
                    ? ConvertNodeToBson(filterNode, paramMap) as BsonDocument
                    : null;
                BsonDocument? update = rootObj.TryGetPropertyValue("update", out JsonNode? updateNode) && updateNode != null
                    ? ConvertNodeToBson(updateNode, paramMap) as BsonDocument
                    : null;
                BsonDocument? document = rootObj.TryGetPropertyValue("document", out JsonNode? docNode) && docNode != null
                    ? ConvertNodeToBson(docNode, paramMap) as BsonDocument
                    : null;
                BsonDocument? projection = rootObj.TryGetPropertyValue("projection", out JsonNode? projNode) && projNode != null
                    ? ConvertNodeToBson(projNode, paramMap) as BsonDocument
                    : null;
                BsonDocument? sort = rootObj.TryGetPropertyValue("sort", out JsonNode? sortNode) && sortNode != null
                    ? ConvertNodeToBson(sortNode, paramMap) as BsonDocument
                    : null;
                int? limit = TryReadInt(rootObj, "limit", paramMap);
                int? skip = TryReadInt(rootObj, "skip", paramMap);
                bool upsert = TryReadBool(rootObj, "upsert", paramMap);

                MongoDbCommand cmd = op.ToLowerInvariant() switch
                {
                    "findone" => ForFindOne(filter ?? new BsonDocument()),
                    "findmany" => ForFindMany(filter ?? new BsonDocument()),
                    "insertone" => ForInsertOne(document ?? throw new ArgumentException("MongoDB insertOne descriptor requires 'document'.")),
                    "insertmany" => ForInsertMany(ReadBsonDocumentArray(rootObj, "documents", paramMap)),
                    "upsertone" => ForUpsertOne(
                        filter ?? throw new ArgumentException("MongoDB upsertOne descriptor requires 'filter'."),
                        update ?? (document != null
                            ? new BsonDocument("$set", document)
                            : throw new ArgumentException("MongoDB upsertOne descriptor requires 'update' or 'document'."))),
                    "updateone" => ForUpdateOne(
                        filter ?? throw new ArgumentException("MongoDB updateOne descriptor requires 'filter'."),
                        update ?? (document != null
                            ? new BsonDocument("$set", document)
                            : throw new ArgumentException("MongoDB updateOne descriptor requires 'update' or 'document'.")),
                        upsert),
                    "updatemany" => ForUpdateMany(
                        filter ?? throw new ArgumentException("MongoDB updateMany descriptor requires 'filter'."),
                        update ?? (document != null
                            ? new BsonDocument("$set", document)
                            : throw new ArgumentException("MongoDB updateMany descriptor requires 'update' or 'document'."))),
                    "replaceone" => ForReplaceOne(
                        filter ?? throw new ArgumentException("MongoDB replaceOne descriptor requires 'filter'."),
                        document ?? throw new ArgumentException("MongoDB replaceOne descriptor requires 'document'."),
                        upsert),
                    "deleteone" => ForDeleteOne(filter ?? new BsonDocument()),
                    "deletemany" => ForDeleteMany(filter ?? new BsonDocument()),
                    "count" or "countdocuments" => ForCount(filter),
                    "exists" => ForExists(filter ?? new BsonDocument()),
                    "aggregate" => ForAggregate(ReadBsonDocumentArray(rootObj, "pipeline", paramMap)),
                    _ => ForCustomize(rawText)
                };

                if (!string.IsNullOrWhiteSpace(collection))
                    cmd.WithCollection(collection);
                if (projection != null)
                    cmd.WithProjection(projection);
                if (sort != null)
                    cmd.WithSort(sort);
                if (limit.HasValue)
                    cmd.WithLimit(limit.Value);
                if (skip.HasValue)
                    cmd.WithSkip(skip.Value);

                cmd.WithQueryAccessMode(executeCommand.AccessMode);
                return cmd;
            }
        }

        var fallback = ForCustomize(rawText);
        fallback.WithQueryAccessMode(executeCommand.AccessMode);
        return fallback;
    }

    private static Dictionary<string, object?> BuildParameterMap(IEnumerable<INpOnDbCommandParam>? parameters)
    {
        var map = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (parameters == null)
            return map;

        foreach (var p in parameters)
        {
            if (string.IsNullOrWhiteSpace(p.ParamName))
                continue;
            string cleanName = p.ParamName.TrimStart('@', '$', ':');
            map[cleanName] = p.ParamValue;
        }
        return map;
    }

    private static IReadOnlyList<BsonDocument> ReadBsonDocumentArray(
        JsonObject root,
        string propertyName,
        IReadOnlyDictionary<string, object?> paramMap)
    {
        if (!root.TryGetPropertyValue(propertyName, out JsonNode? node) || node == null)
            return [];

        if (ConvertNodeToBson(node, paramMap) is BsonArray arr)
        {
            var docs = new List<BsonDocument>(arr.Count);
            foreach (var item in arr)
            {
                if (item is BsonDocument doc)
                    docs.Add(doc);
            }
            return docs;
        }
        return [];
    }

    private static int? TryReadInt(JsonObject root, string propertyName, IReadOnlyDictionary<string, object?> paramMap)
    {
        if (!root.TryGetPropertyValue(propertyName, out JsonNode? node) || node == null)
            return null;

        BsonValue bson = ConvertNodeToBson(node, paramMap);
        if (bson.IsInt32) return bson.AsInt32;
        if (bson.IsInt64) return (int)bson.AsInt64;
        if (bson.IsString && int.TryParse(bson.AsString, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            return parsed;
        return null;
    }

    private static bool TryReadBool(JsonObject root, string propertyName, IReadOnlyDictionary<string, object?> paramMap)
    {
        if (!root.TryGetPropertyValue(propertyName, out JsonNode? node) || node == null)
            return false;

        BsonValue bson = ConvertNodeToBson(node, paramMap);
        if (bson.IsBoolean) return bson.AsBoolean;
        if (bson.IsString && bool.TryParse(bson.AsString, out bool parsed))
            return parsed;
        return false;
    }

    private static BsonValue ConvertNodeToBson(JsonNode? node, IReadOnlyDictionary<string, object?> paramMap)
    {
        if (node == null)
            return BsonNull.Value;

        if (node is JsonObject obj)
        {
            var doc = new BsonDocument();
            foreach (var kvp in obj)
            {
                doc[kvp.Key] = ConvertNodeToBson(kvp.Value, paramMap);
            }
            return doc;
        }

        if (node is JsonArray arr)
        {
            var bsonArr = new BsonArray(arr.Count);
            foreach (var item in arr)
            {
                bsonArr.Add(ConvertNodeToBson(item, paramMap));
            }
            return bsonArr;
        }

        if (node is JsonValue val)
        {
            if (val.TryGetValue<string>(out string? strVal) && strVal != null)
            {
                if ((strVal.StartsWith('@') || strVal.StartsWith('$')) && strVal.Length > 1)
                {
                    string candidateKey = strVal[1..];
                    if (paramMap.TryGetValue(candidateKey, out object? paramValue))
                    {
                        return ToBsonValue(paramValue);
                    }
                }

                // Embedded @param placeholder fallback (e.g. regex pattern)
                if (strVal.Contains('@') && paramMap.Count > 0)
                {
                    string replaced = strVal;
                    foreach (var kvp in paramMap)
                    {
                        string token = "@" + kvp.Key;
                        if (replaced.Contains(token, StringComparison.OrdinalIgnoreCase))
                        {
                            string replacement = FormatInvariantString(kvp.Value);
                            replaced = replaced.Replace(token, replacement, StringComparison.OrdinalIgnoreCase);
                        }
                    }
                    return new BsonString(replaced);
                }

                return new BsonString(strVal);
            }

            if (val.TryGetValue<bool>(out bool b)) return new BsonBoolean(b);
            if (val.TryGetValue<int>(out int i)) return new BsonInt32(i);
            if (val.TryGetValue<long>(out long l)) return new BsonInt64(l);
            if (val.TryGetValue<double>(out double d)) return new BsonDouble(d);
            if (val.TryGetValue<decimal>(out decimal dec)) return new BsonDecimal128(dec);

            return BsonValue.Create(val.ToString());
        }

        return BsonNull.Value;
    }

    private static BsonValue ToBsonValue(object? value)
    {
        if (value == null || value is DBNull)
            return BsonNull.Value;

        if (value is BsonValue bv)
            return bv;

        if (value is Guid g)
            return new BsonString(g.ToString("D"));

        if (value is string s)
            return new BsonString(s);

        if (value is bool b)
            return new BsonBoolean(b);

        if (value is int i)
            return new BsonInt32(i);

        if (value is long l)
            return new BsonInt64(l);

        if (value is short sh)
            return new BsonInt32(sh);

        if (value is sbyte sb)
            return new BsonInt32(sb);

        if (value is byte bt)
            return new BsonInt32(bt);

        if (value is double d)
            return new BsonDouble(d);

        if (value is float f)
            return new BsonDouble(f);

        if (value is decimal dec)
            return new BsonDecimal128(dec);

        if (value is DateTime dt)
            return new BsonDateTime(dt.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(dt, DateTimeKind.Utc)
                : dt.ToUniversalTime());

        if (value is DateTimeOffset dto)
            return new BsonDateTime(dto.UtcDateTime);

        if (value is DateOnly dOnly)
            return new BsonString(dOnly.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

        if (value is TimeOnly tOnly)
            return new BsonString(tOnly.ToString("HH:mm:ss.fffffff", CultureInfo.InvariantCulture));

        if (value is TimeSpan ts)
            return new BsonInt64(ts.Ticks);

        if (value is byte[] bytes)
            return new BsonBinaryData(bytes);

        if (value is Enum e)
            return new BsonInt32(Convert.ToInt32(e, CultureInfo.InvariantCulture));

        if (value is IEnumerable enumerable)
        {
            var arr = new BsonArray();
            foreach (var item in enumerable)
                arr.Add(ToBsonValue(item));
            return arr;
        }

        return new BsonString(value.ToString() ?? string.Empty);
    }

    private static string FormatInvariantString(object? value) => value switch
    {
        null or DBNull => string.Empty,
        Guid g => g.ToString("D"),
        DateTime dt => (dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime())
            .ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty
    };
}