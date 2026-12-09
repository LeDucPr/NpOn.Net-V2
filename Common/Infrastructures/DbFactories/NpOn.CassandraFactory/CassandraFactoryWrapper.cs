using System.Globalization;
using Cassandra;
using Common.Extensions.NpOn.BaseDbFactory.Bulk;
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
using Common.Infrastructures.DbFactories.NpOn.CassandraFactory.FactoryResults;
using Common.Infrastructures.NpOn.CassandraExtCm.Connections;
using Common.Infrastructures.NpOn.CassandraExtCm.Cql;

namespace Common.Infrastructures.DbFactories.NpOn.CassandraFactory;

public class CassandraFactoryWrapper : BaseDbFactoryWrapper, ICassandraFactoryWrapper, IActionGenerator, ISagaMergeCapableWrapper
{
    public SagaEngineCapabilities SagaCapabilities => new()
    {
        Engine = DbType,
        SupportsAcidOcc = true,
        SupportsReturningDelta = false,
        SupportsMultiDocAcidTransactions = false,
        SupportsAdvisoryLocks = false,
        SupportsTransactionalOutbox = false,
        MergeSemantics = ESagaMergeSemantics.LightweightTransactionCas,
        DiagnosticReason = "Cassandra/ScyllaDB supports single-partition Paxos LWT CAS (IF version = ? / IF NOT EXISTS) with LocalSerial, but does not support multi-partition ACID transactions or atomic Outbox."
    };
    public CassandraFactoryWrapper(string connectString,
        string keyspace, string[] contactAddresses, IObjectPoolStore? poolStore = null, int connectionNumber = 1, bool isUseCaching = true)
    {
        DbType = EDb.Cassandra;
        Factory = new CassandraDriverFactory(
#pragma warning disable CS0618 // Type or member is obsolete
            option: new CassandraConnectOption()
                .SetKeyspace(keyspace)
#pragma warning restore CS0618 // Type or member is obsolete
                .SetConnectionString(connectString)
                .SetContactAddresses(contactAddresses),
            poolStore: poolStore,
            connectionNumber: connectionNumber);
        if (isUseCaching)
            this.AddToDbFactoryWrapperCache();
    }

    public CassandraFactoryWrapper(
        INpOnConnectOption connectOption, IObjectPoolStore? poolStore = null, int connectionNumber = 1, bool isUseCaching = true)
    {
        DbType = EDb.Cassandra;
        if (connectOption is not CassandraConnectOption)
            throw new ArgumentException("connectOption must be a CassandraConnectOption");
        Factory = new CassandraDriverFactory(option: connectOption, poolStore: poolStore, connectionNumber: connectionNumber);
        if (isUseCaching)
            this.AddToDbFactoryWrapperCache();
    }

    #region Implement

    private const int BulkCopyAutoThreshold = 10;

    public async Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count >= BulkCopyAutoThreshold)
        {
            return await BulkCopy(list, isUseDefaultWhenNull).ConfigureAwait(false);
        }

        (string commandText, List<INpOnDbCommandParam> parameters) =
            GetParams(list, ERepositoryAction.Add, isUseDefaultWhenNull);

        INpOnDbCommand dbCommand =
            new NpOnDbCommand(DbType, commandText, parameters);
        INpOnWrapperResult? wrapperResult = await ExecuteAsync(dbCommand);
        return wrapperResult;
    }

    public async Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        (string commandText, List<INpOnDbCommandParam> parameters) =
            GetParams(domains, ERepositoryAction.Update, isUseDefaultWhenNull);

        INpOnDbCommand dbCommand =
            new NpOnDbCommand(DbType, commandText, parameters);
        INpOnWrapperResult? wrapperResult = await ExecuteAsync(dbCommand);
        return wrapperResult;
    }

    public async Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count >= BulkCopyAutoThreshold)
        {
            // In CQL (Cassandra/ScyllaDB), INSERT is natively an UPSERT (MERGE).
            return await BulkMerge(list, isUseDefaultWhenNull).ConfigureAwait(false);
        }

        (string commandText, List<INpOnDbCommandParam> parameters) =
            GetParams(list, ERepositoryAction.Merge, isUseDefaultWhenNull);

        INpOnDbCommand dbCommand =
            new NpOnDbCommand(DbType, commandText, parameters);
        INpOnWrapperResult? wrapperResult = await ExecuteAsync(dbCommand);
        return wrapperResult;
    }

    public async Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain
    {
        (string commandText, List<INpOnDbCommandParam> parameters) = GetParams(domains, ERepositoryAction.Delete);

        INpOnDbCommand dbCommand =
            new NpOnDbCommand(DbType, commandText, parameters);
        INpOnWrapperResult? wrapperResult = await ExecuteAsync(dbCommand);
        return wrapperResult;
    }

    private (string commandText, List<INpOnDbCommandParam> parameters) GetParams<T>(
        IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain
    {
        (string commandText, List<INpOnDbCommandParam> parameters) = actionType switch
        {
            ERepositoryAction.Add => domains.Cast<BaseDomain>().ToList()
                .ToCassandraParamsInsert(isUseDefaultWhenNull),
            ERepositoryAction.Update => domains.Cast<BaseDomain>().ToList()
                .ToCassandraParamsUpdate(isUseDefaultWhenNull),
            ERepositoryAction.Delete => domains.Cast<BaseDomain>().ToList()
                .ToCassandraParamsDelete(isUseDefaultWhenNull),
            ERepositoryAction.Merge => domains.Cast<BaseDomain>().ToList()
                .ToCassandraParamsMerge(isUseDefaultWhenNull),
            _ => throw new ArgumentOutOfRangeException(nameof(actionType), actionType, null)
        };

        return (commandText, parameters);
    }

    public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnRepositoryCommand)
    {
        if (npOnRepositoryCommand.ExecType == EExecType.ExecFunc)
        {
            var typedParameters =
                npOnRepositoryCommand.Parameters?.OfType<INpOnDbCommandParam>().ToList();
            return ExecuteFuncParams(npOnRepositoryCommand.CommandText, typedParameters);
        }

        return ExecuteAsync(npOnRepositoryCommand.CommandText, npOnRepositoryCommand.Parameters?.ToList() ?? []);
    }

    #endregion Implement

    public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType,
        bool isUseDefaultWhenNull = false) where T : BaseDomain
    {
        (string commandText, List<INpOnDbCommandParam> parameters) =
            GetParams(domains, actionType, isUseDefaultWhenNull);
        INpOnDbCommand dbCommand =
            new NpOnDbCommand(DbType, commandText, parameters);
        return dbCommand;
    }

    public IBaseNpOnDbCommand TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName)
    {
        table.CheckBuildTableActionCommand(action, tableName);
        
        var tableWrapper = (INpOnTableWrapper)table;
        
        (string commandText, List<INpOnDbCommandParam> parameters) = action switch
        {
            ERepositoryAction.Add => tableWrapper.ToCassandraParamsInsert(tableName),
            ERepositoryAction.Update => tableWrapper.ToCassandraParamsUpdate(tableName),
            ERepositoryAction.Merge => tableWrapper.ToCassandraParamsMerge(tableName),
            ERepositoryAction.Delete => tableWrapper.ToCassandraParamsDelete(tableName),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
        };

        return new NpOnDbCommand(DbType, commandText, parameters);
    }

    public async Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName)
    {
        if (table.NameToIndexMap == null || table.RawData == null)
            throw new ArgumentException("Table must provide fast-path NameToIndexMap and RawData for BulkCopy.");

        var columns = table.NameToIndexMap.OrderBy(k => k.Value).Select(k => k.Key).ToList();
        var rawData = table.RawData;

        return await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is CassandraDriver cassDriver)
            {
                return await cassDriver.BulkInsertAsync(tableName, columns, rawData).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid Cassandra/ScyllaDB connection.");
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);
    }

    public async Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        List<T> list = domains is List<T> existing ? existing : domains.ToList();
        if (list.Count == 0)
            return null;

        var (tableName, columnNames, rows) = BulkDomainRowExtractor.Extract(
            list,
            isUseDefaultWhenNull: isUseDefaultWhenNull,
            coalesceNullStringsToEmpty: false,
            pruneAllDefaultColumns: !isUseDefaultWhenNull);

        return await ExecuteWithConnectionAsync(async connection =>
        {
            if (connection.Driver is CassandraDriver cassDriver)
            {
                return await cassDriver.BulkInsertAsync(tableName, columnNames, rows).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Connection is not a valid Cassandra/ScyllaDB connection.");
        }, isReadOnlyOrIdempotent: false).ConfigureAwait(false);
    }

    public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false)
        where T : BaseDomain
    {
        // In CQL (Cassandra/ScyllaDB), INSERT is natively an UPSERT (MERGE).
        return BulkCopy(domains, isUseDefaultWhenNull);
    }

    public async Task<long?> ReadVersionAsync(
        string qualifiedTable,
        string pkColumn,
        object pkValue,
        string versionColumn = "version_id",
        CancellationToken cancellationToken = default)
    {
        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(qualifiedTable);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(qualifiedTable));
        SqlIdentifierValidator.EnsureValidIdentifier(pkColumn, nameof(pkColumn));
        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));
        ArgumentNullException.ThrowIfNull(pkValue);
        cancellationToken.ThrowIfCancellationRequested();

        var cmd = CassandraCommand.Create(
            $"SELECT {versionColumn} FROM {cleanTable} WHERE {pkColumn} = ?",
            [new NpOnDbCommandParam("__ver_pk", pkValue)],
            ConsistencyLevel.LocalQuorum,
            ConsistencyLevel.LocalSerial);

        using var result = await ExecuteAsync(cmd).ConfigureAwait(false);
        if (result == null || !result.Status || result is not INpOnTableWrapper table || table.RawData is not { Count: > 0 } rows)
            return null;

        object? raw = rows[0].Length > 0 ? SagaAdapterHelpers.NormalizeDbCell(rows[0][0]) : null;
        return raw == null ? null : Convert.ToInt64(raw, CultureInfo.InvariantCulture);
    }

    public async Task<Dictionary<Guid, long>> ReadVersionsAsync(
        string qualifiedTable,
        string pkColumn,
        IEnumerable<Guid> pkValues,
        string versionColumn = "version_id",
        CancellationToken cancellationToken = default)
    {
        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(qualifiedTable);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(qualifiedTable));
        SqlIdentifierValidator.EnsureValidIdentifier(pkColumn, nameof(pkColumn));
        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));
        ArgumentNullException.ThrowIfNull(pkValues);
        cancellationToken.ThrowIfCancellationRequested();

        var distinctIds = pkValues.Where(id => id != Guid.Empty).Distinct().ToArray();
        var map = new Dictionary<Guid, long>(distinctIds.Length);
        if (distinctIds.Length == 0)
            return map;

        var parameters = new List<INpOnDbCommandParam>(distinctIds.Length);
        var placeholders = new List<string>(distinctIds.Length);
        for (int i = 0; i < distinctIds.Length; i++)
        {
            placeholders.Add("?");
            parameters.Add(new NpOnDbCommandParam($"__ver_pk_{i}", distinctIds[i]));
        }

        var cmd = CassandraCommand.Create(
            $"SELECT {pkColumn}, {versionColumn} FROM {cleanTable} WHERE {pkColumn} IN ({string.Join(", ", placeholders)})",
            parameters,
            ConsistencyLevel.LocalQuorum,
            ConsistencyLevel.LocalSerial);

        using var result = await ExecuteAsync(cmd).ConfigureAwait(false);
        if (result == null || !result.Status || result is not INpOnTableWrapper table || table.RawData is not { Count: > 0 } rows)
            return map;

        foreach (var row in rows)
        {
            if (row.Length < 2 || row[0] == null || row[0] == DBNull.Value || row[1] == null || row[1] == DBNull.Value)
                continue;
            Guid id = row[0] is Guid g ? g : Guid.Parse(row[0]!.ToString()!);
            long ver = Convert.ToInt64(row[1], CultureInfo.InvariantCulture);
            map[id] = ver;
        }
        return map;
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
        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(qualifiedTable);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(qualifiedTable));
        SqlIdentifierValidator.EnsureValidIdentifier(pkColumn, nameof(pkColumn));
        SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, nameof(versionColumn));
        cancellationToken.ThrowIfCancellationRequested();

        string cql = $"SELECT {pkColumn}, {versionColumn} FROM {cleanTable}";
        if (!string.IsNullOrWhiteSpace(whereClause))
            cql += $" WHERE {whereClause}";

        var cmd = CassandraCommand.Create(cql, consistencyLevel: ConsistencyLevel.LocalQuorum);
        using var result = await ExecuteAsync(cmd).ConfigureAwait(false);
        if (result == null || !result.Status)
            throw result?.LastException ?? new InvalidOperationException(result?.ErrorMessage ?? "Cassandra snapshot read failed.");

        var pairs = new List<(string Key, long Version)>();
        if (result is INpOnTableWrapper table && table.RawData is { Count: > 0 } rows)
        {
            for (int r = 0; r < rows.Count; r++)
            {
                if (rows[r].Length < 2) continue;
                object? k = SagaAdapterHelpers.NormalizeDbCell(rows[r][0]);
                object? v = SagaAdapterHelpers.NormalizeDbCell(rows[r][1]);
                if (k == null || v == null) continue;
                string keyStr = k is Guid g ? g.ToString("D") : k.ToString() ?? string.Empty;
                long ver = Convert.ToInt64(v, CultureInfo.InvariantCulture);
                pairs.Add((keyStr, ver));
            }
        }
        return pairs;
    }

    public async Task<SagaMergeBatchResult> ExecuteSagaMergeAsync(
        SagaMergeExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.EmitOutbox || request.ExplicitOutboxItems.Count > 0)
            SagaCapabilities.EnsureMultiDocAcidSupported($"{request.TableName} + Transactional Outbox");

        if (request.LockKeys.Count > 0)
            SagaCapabilities.EnsureAdvisoryLockSupported(request.TableName);

        if (request.Entities.Count == 0)
            return new SagaMergeBatchResult();

        string cleanTable = SagaAdapterHelpers.StripDefaultPostgresSchema(request.QualifiedTableName);
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(cleanTable, nameof(request.QualifiedTableName));
        SqlIdentifierValidator.EnsureValidIdentifier(request.PrimaryKeyColumn, nameof(request.PrimaryKeyColumn));
        if (!string.IsNullOrWhiteSpace(request.VersionColumn))
            SqlIdentifierValidator.EnsureValidIdentifier(request.VersionColumn, nameof(request.VersionColumn));

        bool hasLastSagaIdCol = !string.IsNullOrWhiteSpace(request.LastSagaIdColumn) &&
            request.Columns.Any(c => string.Equals(c.ColumnName, request.LastSagaIdColumn, StringComparison.OrdinalIgnoreCase));

        int insertedCount = 0;
        int updatedCount = 0;
        int noOpCount = 0;
        var audits = new List<SagaMergeAuditRecord>(request.Entities.Count);

        for (int r = 0; r < request.Entities.Count; r++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entity = request.Entities[r];

            if (!request.UseOcc || !request.HasNumericVersion)
            {
                var cols = new List<string>(request.Columns.Count);
                var placeholders = new List<string>(request.Columns.Count);
                var parms = new List<INpOnDbCommandParam>(request.Columns.Count);
                for (int c = 0; c < request.Columns.Count; c++)
                {
                    var spec = request.Columns[c];
                    object? val = entity.ColumnValues[c];
                    if (val == null && !request.IsUseDefaultWhenNull && !spec.IsPrimaryKey)
                        continue;
                    cols.Add(spec.ColumnName);
                    placeholders.Add("?");
                    parms.Add(new NpOnDbCommandParam($"p{c}", val ?? DBNull.Value));
                }

                var insCmd = CassandraCommand.Create(
                    $"INSERT INTO {cleanTable} ({string.Join(", ", cols)}) VALUES ({string.Join(", ", placeholders)})",
                    parms,
                    ConsistencyLevel.LocalQuorum);
                using var insRes = await ExecuteAsync(insCmd).ConfigureAwait(false);
                if (insRes == null || !insRes.Status)
                    throw insRes?.LastException ?? new InvalidOperationException(insRes?.ErrorMessage ?? "Cassandra/ScyllaDB insert failed.");

                insertedCount++;
                audits.Add(new SagaMergeAuditRecord(
                    request.TableName, entity.EntityKey, EMergeClassification.Inserted,
                    0L, 1L, [], null, false));
                continue;
            }

            long expectedVer = entity.ExpectedVersion ?? 0L;
            CassandraCommand lwtCmd;
            if (expectedVer <= 0)
            {
                var cols = new List<string>(request.Columns.Count);
                var placeholders = new List<string>(request.Columns.Count);
                var parms = new List<INpOnDbCommandParam>(request.Columns.Count);
                for (int c = 0; c < request.Columns.Count; c++)
                {
                    var spec = request.Columns[c];
                    object? val = entity.ColumnValues[c];
                    if (spec.IsVersion)
                        val = 1L;
                    else if (hasLastSagaIdCol && string.Equals(spec.ColumnName, request.LastSagaIdColumn, StringComparison.OrdinalIgnoreCase))
                        val = entity.SagaId;
                    else if (val == null && !request.IsUseDefaultWhenNull && !spec.IsPrimaryKey)
                        continue;

                    cols.Add(spec.ColumnName);
                    placeholders.Add("?");
                    parms.Add(new NpOnDbCommandParam($"p{c}", val ?? DBNull.Value));
                }

                lwtCmd = CassandraCommand.Create(
                    $"INSERT INTO {cleanTable} ({string.Join(", ", cols)}) VALUES ({string.Join(", ", placeholders)}) IF NOT EXISTS",
                    parms,
                    ConsistencyLevel.LocalQuorum,
                    ConsistencyLevel.LocalSerial);
            }
            else
            {
                long nextVer = expectedVer + 1;
                var setClauses = new List<string>(request.Columns.Count);
                var parms = new List<INpOnDbCommandParam>(request.Columns.Count + 2);
                for (int c = 0; c < request.Columns.Count; c++)
                {
                    var spec = request.Columns[c];
                    if (spec.IsPrimaryKey)
                        continue;

                    if (spec.IsVersion)
                    {
                        setClauses.Add($"{spec.ColumnName} = ?");
                        parms.Add(new NpOnDbCommandParam($"p{c}", nextVer));
                        continue;
                    }

                    if (hasLastSagaIdCol && string.Equals(spec.ColumnName, request.LastSagaIdColumn, StringComparison.OrdinalIgnoreCase))
                    {
                        setClauses.Add($"{spec.ColumnName} = ?");
                        parms.Add(new NpOnDbCommandParam($"p{c}", entity.SagaId));
                        continue;
                    }

                    if (spec.MergeRule == ESagaMergeRule.ImmutableOnUpdate)
                        continue;

                    object? val = entity.ColumnValues[c];
                    if (val == null && (spec.MergeRule == ESagaMergeRule.PreserveExistingWhenNull || !request.IsUseDefaultWhenNull))
                        continue;

                    setClauses.Add($"{spec.ColumnName} = ?");
                    parms.Add(new NpOnDbCommandParam($"p{c}", val ?? DBNull.Value));
                }

                parms.Add(new NpOnDbCommandParam("__pk", entity.PrimaryKeyValue));
                parms.Add(new NpOnDbCommandParam("__exp_ver", expectedVer));

                lwtCmd = CassandraCommand.Create(
                    $"UPDATE {cleanTable} SET {string.Join(", ", setClauses)} WHERE {request.PrimaryKeyColumn} = ? IF {request.VersionColumn} = ?",
                    parms,
                    ConsistencyLevel.LocalQuorum,
                    ConsistencyLevel.LocalSerial);
            }

            using var lwtRes = await ExecuteAsync(lwtCmd).ConfigureAwait(false);
            if (lwtRes == null)
                throw new InvalidOperationException("Cassandra/ScyllaDB LWT command returned null result.");

            if (!lwtRes.Status)
            {
                if (lwtRes.LastException is WriteTimeoutException)
                {
                    var outcome = await ResolveWriteTimeoutIdempotencyAsync(
                        cleanTable,
                        request.TableName,
                        request.PrimaryKeyColumn,
                        entity.PrimaryKeyValue,
                        entity.EntityKey,
                        request.VersionColumn,
                        hasLastSagaIdCol ? request.LastSagaIdColumn : null,
                        entity.SagaId,
                        expectedVer,
                        lwtRes.LastException).ConfigureAwait(false);

                    if (outcome == EMergeClassification.Inserted)
                    {
                        insertedCount++;
                        audits.Add(new SagaMergeAuditRecord(
                            request.TableName, entity.EntityKey, EMergeClassification.Inserted,
                            0L, 1L, [], null, false));
                        continue;
                    }

                    if (outcome == EMergeClassification.Updated)
                    {
                        updatedCount++;
                        audits.Add(new SagaMergeAuditRecord(
                            request.TableName, entity.EntityKey, EMergeClassification.Updated,
                            expectedVer, expectedVer + 1, [], null, false));
                        continue;
                    }
                }

                throw lwtRes.LastException ?? new InvalidOperationException(lwtRes.ErrorMessage ?? "Cassandra/ScyllaDB LWT failed.");
            }

            bool applied = ReadLwtAppliedFlag(
                lwtRes,
                request.VersionColumn,
                hasLastSagaIdCol ? request.LastSagaIdColumn : null,
                out long? existingVerFromLwt,
                out Guid? existingSagaIdFromLwt);
            if (applied)
            {
                if (expectedVer <= 0)
                {
                    insertedCount++;
                    audits.Add(new SagaMergeAuditRecord(
                        request.TableName, entity.EntityKey, EMergeClassification.Inserted,
                        0L, 1L, [], null, false));
                }
                else
                {
                    updatedCount++;
                    audits.Add(new SagaMergeAuditRecord(
                        request.TableName, entity.EntityKey, EMergeClassification.Updated,
                        expectedVer, expectedVer + 1, [], null, false));
                }
                continue;
            }

            if (hasLastSagaIdCol && existingSagaIdFromLwt.HasValue && existingSagaIdFromLwt.Value == entity.SagaId)
            {
                noOpCount++;
                audits.Add(new SagaMergeAuditRecord(
                    request.TableName, entity.EntityKey, EMergeClassification.NoOp,
                    existingVerFromLwt ?? expectedVer, existingVerFromLwt ?? expectedVer, [], null, false));
                continue;
            }

            throw new SagaAdapterConflictException(
                request.TableName,
                entity.EntityKey,
                expectedVer,
                existingVerFromLwt);
        }

        return new SagaMergeBatchResult
        {
            InsertedCount = insertedCount,
            UpdatedCount = updatedCount,
            NoOpCount = noOpCount,
            AuditRecords = audits
        };
    }

    public async Task<EMergeClassification> ResolveWriteTimeoutIdempotencyAsync(
        string cleanTable,
        string entityTypeName,
        string pkColumn,
        object pkValue,
        string entityKey,
        string versionColumn,
        string? lastSagaIdColumn,
        Guid writerSagaId,
        long expectedVersion,
        Exception? writeTimeoutException = null)
    {
        bool checkSagaId = !string.IsNullOrWhiteSpace(lastSagaIdColumn);
        string selectCols = checkSagaId ? $"{versionColumn}, {lastSagaIdColumn}" : versionColumn;

        var lookupCmd = CassandraCommand.Create(
            $"SELECT {selectCols} FROM {cleanTable} WHERE {pkColumn} = ?",
            [new NpOnDbCommandParam("__pk", pkValue)],
            ConsistencyLevel.LocalSerial,
            ConsistencyLevel.LocalSerial);

        using var lookupRes = await ExecuteAsync(lookupCmd).ConfigureAwait(false);
        if (lookupRes == null || !lookupRes.Status || lookupRes is not INpOnTableWrapper tbl || tbl.RawData is not { Count: > 0 } rows)
        {
            throw new SagaAdapterConflictException(
                entityTypeName, entityKey, expectedVersion, null, writeTimeoutException);
        }

        object? rawVer = rows[0].Length > 0 ? SagaAdapterHelpers.NormalizeDbCell(rows[0][0]) : null;
        long? actualVer = rawVer == null ? null : Convert.ToInt64(rawVer, CultureInfo.InvariantCulture);

        if (checkSagaId && rows[0].Length > 1)
        {
            object? rawSaga = SagaAdapterHelpers.NormalizeDbCell(rows[0][1]);
            Guid? actualSagaId = rawSaga switch
            {
                Guid g => g,
                string s when Guid.TryParse(s, out var parsed) => parsed,
                _ => null
            };

            if (actualSagaId.HasValue && actualSagaId.Value == writerSagaId)
            {
                return expectedVersion <= 0 ? EMergeClassification.Inserted : EMergeClassification.Updated;
            }
        }

        throw new SagaAdapterConflictException(
            entityTypeName, entityKey, expectedVersion, actualVer, writeTimeoutException);
    }

    private static bool ReadLwtAppliedFlag(
        INpOnWrapperResult result,
        string? versionColumn,
        string? lastSagaIdColumn,
        out long? existingVersion,
        out Guid? existingLastSagaId)
    {
        existingVersion = null;
        existingLastSagaId = null;

        if (result is not INpOnTableWrapper table || table.RawData is not { Count: > 0 } rows || table.NameToIndexMap == null)
            return false;

        var row = rows[0];
        bool applied = false;
        if (table.NameToIndexMap.TryGetValue("[applied]", out int appIdx) && appIdx < row.Length)
            applied = row[appIdx] is bool b && b;

        int verIdx = -1;
        if (!string.IsNullOrWhiteSpace(versionColumn) && table.NameToIndexMap.TryGetValue(versionColumn, out int customVerIdx))
            verIdx = customVerIdx;
        else if (table.NameToIndexMap.TryGetValue("version", out int vIdx))
            verIdx = vIdx;
        else if (table.NameToIndexMap.TryGetValue("version_id", out int vidIdx))
            verIdx = vidIdx;

        if (verIdx >= 0 && verIdx < row.Length &&
            SagaAdapterHelpers.NormalizeDbCell(row[verIdx]) is { } vObj)
        {
            existingVersion = Convert.ToInt64(vObj, CultureInfo.InvariantCulture);
        }

        int sidIdx = -1;
        if (!string.IsNullOrWhiteSpace(lastSagaIdColumn) && table.NameToIndexMap.TryGetValue(lastSagaIdColumn, out int customSidIdx))
            sidIdx = customSidIdx;
        else if (table.NameToIndexMap.TryGetValue("last_saga_id", out int defaultSidIdx))
            sidIdx = defaultSidIdx;

        if (sidIdx >= 0 && sidIdx < row.Length &&
            SagaAdapterHelpers.NormalizeDbCell(row[sidIdx]) is { } sidObj)
        {
            existingLastSagaId = sidObj switch
            {
                Guid g => g,
                string s when Guid.TryParse(s, out var p) => p,
                _ => null
            };
        }

        return applied;
    }
}
