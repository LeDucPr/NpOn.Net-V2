using System.Collections;
using System.Collections.Frozen;
using System.Data;
using System.Text;
using Common.Applications.NpOn.CommonApplication.Services;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonInternalCache.ObjectCachings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HandleFlow;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Infrastructures.DbFactories.NpOn.RedisFactory.Broadcasts;
using Common.Infrastructures.NpOn.RedisExtCm.Results;
using MicroServices.Query.Contract.NpOn.QueryServiceCommand.Commands;
using MicroServices.Query.Contract.NpOn.QueryServiceCommand.Queries;
using MicroServices.Query.Contract.NpOn.QueryServiceReadModel.ReadModels;
using MicroServices.Query.Definitions.NpOn.QueryConstant;
using MicroServices.Query.Service.NpOn.IQueryService;
using Npgsql;
using NpgsqlTypes;

namespace MicroServices.Query.Service.NpOn.QueryService.Services;

public class FldMasterService(
    IWrapperCacheStore<string, List<TblFldRModel>> internalCache,
    IPostgresFactoryWrapper postgresFactoryWrapper,
    ILogger<CommonService> logger,
    IRedisBroadcastFactoryWrapper? redisBroadcastFactoryWrapper = null
) : CommonService(logger), IFldMasterService
{
    private static readonly TimeSpan QueryCacheTtl = TimeSpan.FromSeconds(600);
    private static readonly FrozenDictionary<string, int> MySqlDbTypeNameMap =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Bool"] = -1,
            ["Decimal"] = 0,
            ["Byte"] = 1,
            ["Int16"] = 2,
            ["Int32"] = 3,
            ["Float"] = 4,
            ["Double"] = 5,
            ["Null"] = 6,
            ["Timestamp"] = 7,
            ["Int64"] = 8,
            ["Int24"] = 9,
            ["Date"] = 10,
            ["Time"] = 11,
            ["DateTime"] = 12,
            ["Year"] = 13,
            ["Newdate"] = 14,
            ["VarString"] = 15,
            ["Bit"] = 16,
            ["JSON"] = 245,
            ["NewDecimal"] = 246,
            ["Enum"] = 247,
            ["Set"] = 248,
            ["TinyBlob"] = 249,
            ["MediumBlob"] = 250,
            ["LongBlob"] = 251,
            ["Blob"] = 252,
            ["VarChar"] = 253,
            ["String"] = 254,
            ["Geometry"] = 255,
            ["UByte"] = 501,
            ["UInt16"] = 502,
            ["UInt32"] = 503,
            ["UInt64"] = 508,
            ["UInt24"] = 509,
            ["Binary"] = 600,
            ["VarBinary"] = 601,
            ["TinyText"] = 749,
            ["MediumText"] = 750,
            ["LongText"] = 751,
            ["Text"] = 752,
            ["Guid"] = 800
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private readonly ILogger<CommonService> _serviceLogger = logger;

    public static string BuildCacheKey(TblFldExecutionCommand executionCommand) =>
        !string.IsNullOrWhiteSpace(executionCommand.Code)
            ? $"code:{executionCommand.Code}:db:{(int)(executionCommand.DbType ?? EDb.Unknown)}"
            : $"id:{executionCommand.TblMaterId ?? string.Empty}";

    private static bool ValidateLookupCommand(TblFldExecutionCommand executionCommand, out string errorMessage)
    {
        if (string.IsNullOrWhiteSpace(executionCommand.Code) &&
            string.IsNullOrWhiteSpace(executionCommand.TblMaterId))
        {
            errorMessage = "Code or TblMasterId must be provided.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(executionCommand.Code))
        {
            if (!executionCommand.DbType.HasValue ||
                executionCommand.DbType.Value == EDb.Unknown ||
                !executionCommand.DbType.Value.IsValid())
            {
                errorMessage =
                    $"DbType (EDb) must be explicitly specified and cannot be Unknown (0) for query '{executionCommand.Code}'.";
                return false;
            }

            errorMessage = string.Empty;
            return true;
        }

        if (!Guid.TryParse(executionCommand.TblMaterId, out Guid parsedId) || parsedId == Guid.Empty)
        {
            errorMessage = $"TblMasterId '{executionCommand.TblMaterId}' is not a valid non-empty Guid.";
            return false;
        }

        errorMessage = string.Empty;
        return true;
    }

    private static int? ResolveParamTypeInt(TblFldRModel fld, EDb databaseType)
    {
        if (fld.FieldType.HasValue)
            return fld.FieldType.Value;

        if (string.IsNullOrWhiteSpace(fld.FieldTypeString))
            return null;

        string raw = fld.FieldTypeString.Trim();
        int dotIdx = raw.LastIndexOf('.');
        string enumMember = dotIdx >= 0 && dotIdx < raw.Length - 1
            ? raw[(dotIdx + 1)..]
            : raw;

        return databaseType switch
        {
            EDb.Postgres or EDb.YugaBytePg when Enum.TryParse<NpgsqlDbType>(enumMember, true, out var pgType)
                => (int)pgType,
            EDb.Mssql when Enum.TryParse<SqlDbType>(enumMember, true, out var sqlType)
                => (int)sqlType,
            EDb.MySql when MySqlDbTypeNameMap.TryGetValue(enumMember, out int mySqlType)
                => mySqlType,
            EDb.ClickHouse when Enum.TryParse<EClickHouseDbType>(enumMember, true, out var chType)
                => (int)chType,
            EDb.Cassandra or EDb.ScyllaDb when Enum.TryParse<ECassandraDbType>(enumMember, true, out var cassType)
                => (int)cassType,
            EDb.Redis when Enum.TryParse<ERedisCommand>(enumMember, true, out var redisType)
                => (int)redisType,
            EDb.ElasticSearch when Enum.TryParse<EElasticSearchCommand>(enumMember, true, out var esType)
                => (int)esType,
            EDb.Sqlite or EDb.DuckDb or EDb.MongoDb or EDb.Neo4J
                when Enum.TryParse<DbType>(enumMember, true, out var adoDbType)
                => (int)adoDbType,
            _ => null
        };
    }

    public async Task<CommonResponse> ExecuteDomainAction(DomainActionCommand command)
    {
        return await CommonProcess(async response =>
        {
            byte[]? body = command.Payload;
            if (body == null)
            {
                response.SetFail("Payload not null.");
                return;
            }

            Type domainType = command.DomainType;
            var domains = ProtoBufMode.ProtoBufDeserialize(body, domainType);
            List<BaseDomain> domainList;
            if (domains is IEnumerable enumerable)
            {
                domainList = enumerable.Cast<BaseDomain>().ToList();
            }
            else if (domains is BaseDomain single)
            {
                domainList = [single];
            }
            else
            {
                response.SetFail("ProtoBufDeserialize Payload error.");
                return;
            }

            (string commandText, IEnumerable<NpgsqlParameter> npgsqlParameters) = command.ActionType switch
            {
                ERepositoryAction.Add => domainList.ToPostgresParamsInsert(),
                ERepositoryAction.Update => domainList.ToPostgresParamsUpdate(),
                ERepositoryAction.Delete => domainList.ToPostgresParamsDelete(),
                ERepositoryAction.Merge => domainList.ToPostgresParamsMerge(),
                _ => throw new ArgumentOutOfRangeException(nameof(command.ActionType))
            };

            List<INpOnDbCommandParam> parameters = npgsqlParameters
                .Select(p => (INpOnDbCommandParam)new NpOnDbCommandParam<NpgsqlDbType>(
                    p.ParameterName,
                    p.Value ?? DBNull.Value,
                    p.NpgsqlDbType))
                .ToList();

            INpOnDbCommand dbCommand =
                new NpOnDbCommand(postgresFactoryWrapper.GetDbType(), commandText, parameters);
            INpOnWrapperResult? wrapperResult = await postgresFactoryWrapper.ExecuteAsync(dbCommand);
            if (wrapperResult == null || !wrapperResult.Status)
            {
                response.SetFail(wrapperResult?.ErrorMessage ?? $"Failed to {command.ActionType} domains.");
                return;
            }

            response.SetSuccess();
        });
    }

    public async Task<CommonResponse<List<TblFldRModel>>> GetExecution(TblFldExecutionCommand executionCommand)
    {
        return await CommonProcess<List<TblFldRModel>>(async response =>
        {
            if (!ValidateLookupCommand(executionCommand, out string validationError))
            {
                response.SetFail(validationError, EErrorCode.NullRequestExceptions);
                return;
            }

            List<INpOnDbCommandParam> parameters = [];
            var queryBuilder = new TblFldMasterQueryBuilder();
            if (!string.IsNullOrWhiteSpace(executionCommand.Code))
            {
                EDb dbType = executionCommand.DbType!.Value;
                queryBuilder = queryBuilder.WhereCode(executionCommand.Code).WhereDbType(dbType);
                parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>("code", executionCommand.Code, NpgsqlDbType.Varchar));
                parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>("db_type", (int)dbType, NpgsqlDbType.Integer));
            }
            else
            {
                Guid tblMasterGuid = Guid.Parse(executionCommand.TblMaterId!);
                queryBuilder = queryBuilder.WhereTblMasterId(executionCommand.TblMaterId!);
                parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>("id", tblMasterGuid, NpgsqlDbType.Uuid));
            }

            var (queryBuilderString, _) = queryBuilder.Build();

            INpOnWrapperResult? wrapperResult =
                await postgresFactoryWrapper.ExecuteAsync(queryBuilderString, parameters);
            if (wrapperResult == null)
            {
                _serviceLogger.LogError(
                    "Query metadata lookup returned null for Code='{Code}', DbType='{DbType}', TblMasterId='{TblMasterId}'.",
                    executionCommand.Code,
                    executionCommand.DbType,
                    executionCommand.TblMaterId);
                response.SetFail("Query metadata lookup returned null result.", EErrorCode.DataProcessingError);
                return;
            }

            if (!wrapperResult.Status)
            {
                _serviceLogger.LogError(
                    "Query metadata lookup failed for Code='{Code}', DbType='{DbType}', TblMasterId='{TblMasterId}': {ErrorMessage}",
                    executionCommand.Code,
                    executionCommand.DbType,
                    executionCommand.TblMaterId,
                    wrapperResult.ErrorMessage);
                response.SetFail(
                    string.IsNullOrWhiteSpace(wrapperResult.ErrorMessage)
                        ? "Query metadata lookup failed."
                        : wrapperResult.ErrorMessage,
                    EErrorCode.DataProcessingError);
                return;
            }

            List<TblFldRModel>? tblFldObjects = wrapperResult
                .GenericConverter(typeof(TblFldRModel))?
                .Cast<TblFldRModel>()
                .ToList();

            if (tblFldObjects is not { Count: > 0 })
            {
                string notFoundMessage = !string.IsNullOrWhiteSpace(executionCommand.Code)
                    ? $"Query '{executionCommand.Code}' for database '{executionCommand.DbType}' not found in tblmaster."
                    : $"Query id '{executionCommand.TblMaterId}' not found in tblmaster.";
                response.SetFail(notFoundMessage, EErrorCode.NotFound);
                return;
            }

            response.Data = tblFldObjects;
            response.SetSuccess();
        });
    }

    public async Task<CommonResponse<CommandRModel?>> GetExecCommand(TblFldExecutionCommand executionCommand)
    {
        return await CommonProcess<CommandRModel?>(async response =>
        {
            if (!ValidateLookupCommand(executionCommand, out string validationError))
            {
                response.SetFail(validationError, EErrorCode.NullRequestExceptions);
                return;
            }

            List<TblFldRModel> tblFldObjects;
            CommonResponse<List<TblFldRModel>>? fetchResponse = null;

            if (EApplicationConfiguration.IsUseCachingExecutionQueryService.GetAppSettingConfig().AsDefaultBool())
            {
                string cacheKey = BuildCacheKey(executionCommand);
                tblFldObjects = await internalCache.GetOrAddAsync(
                    cacheKey,
                    async _ =>
                    {
                        fetchResponse = await GetExecution(executionCommand);
                        return fetchResponse.Status && fetchResponse.Data != null
                            ? fetchResponse.Data
                            : [];
                    },
                    QueryCacheTtl);

                // Do not keep negative/empty lookups pinned for 600s when the query has not been deployed yet.
                if (tblFldObjects.Count == 0)
                {
                    internalCache.Remove(cacheKey);
                }
            }
            else
            {
                fetchResponse = await GetExecution(executionCommand);
                tblFldObjects = fetchResponse.Status && fetchResponse.Data != null
                    ? fetchResponse.Data
                    : [];
            }

            if (tblFldObjects is not { Count: > 0 })
            {
                if (fetchResponse is { Status: false, ErrorMessages: { Count: > 0 } })
                {
                    response.SetFail(fetchResponse.ErrorMessages, fetchResponse.ErrorCode ?? EErrorCode.DataProcessingError);
                }
                else
                {
                    string notFoundMessage = !string.IsNullOrWhiteSpace(executionCommand.Code)
                        ? $"Query '{executionCommand.Code}' for database '{executionCommand.DbType}' not found in tblmaster."
                        : $"Query id '{executionCommand.TblMaterId}' not found in tblmaster.";
                    response.SetFail(notFoundMessage, EErrorCode.NotFound);
                }

                return;
            }

            TblFldRModel tblFldRModelFirst = tblFldObjects.First();
            if (string.IsNullOrWhiteSpace(tblFldRModelFirst.Query) &&
                string.IsNullOrWhiteSpace(tblFldRModelFirst.ExecFunc))
            {
                response.SetFail("Query and ExecFunc are both null.", EErrorCode.DataProcessingError);
                return;
            }

            if (tblFldRModelFirst.ExecType == null)
            {
                response.SetFail("ExecType is null.", EErrorCode.DataProcessingError);
                return;
            }

            if (tblFldRModelFirst.DataBaseType == null || tblFldRModelFirst.DataBaseType == EDb.Unknown)
            {
                response.SetFail("DataBaseType is null or Unknown.", EErrorCode.DataProcessingError);
                return;
            }

            EDb databaseType = tblFldRModelFirst.DataBaseType.Value;
            Type? deserializeParamType = databaseType switch
            {
                EDb.Postgres or EDb.YugaBytePg => typeof(NpgsqlDbType),
                EDb.ClickHouse => typeof(EClickHouseDbType),
                EDb.MySql => Type.GetType("MySqlConnector.MySqlDbType, MySqlConnector", throwOnError: false),
                EDb.Mssql => typeof(SqlDbType),
                EDb.Cassandra or EDb.ScyllaDb => typeof(ECassandraDbType),
                EDb.Redis => typeof(ERedisCommand),
                EDb.ElasticSearch => typeof(EElasticSearchCommand),
                _ => null
            };

            List<NpOnDbCommandParamGrpc> parameters = [];
            foreach (var paramObj in tblFldObjects)
            {
                if (string.IsNullOrWhiteSpace(paramObj.FieldName))
                    continue;

                parameters.Add(new NpOnDbCommandParamGrpc
                {
                    ParamName = paramObj.FieldName,
                    ParamType = ResolveParamTypeInt(paramObj, databaseType)
                });
            }

            EExecType execType = tblFldRModelFirst.ExecType.Value;
            string commandText =
                (execType == EExecType.Query ? tblFldRModelFirst.Query : tblFldRModelFirst.ExecFunc)!;
            var paramsList = new NpOnDbCommandParamGrpcList { Items = parameters };
            byte[] payload = ProtoBufMode.ProtoBufSerialize(paramsList);
            CommandRModel commandModel = new CommandRModel
            {
                CommandText = commandText,
                ParamsPayload = payload,
                ExecType = execType,
                DatabaseType = databaseType,
                DeserializeParamType = deserializeParamType ?? typeof(NpOnDbCommandParam),
                AccessMode = tblFldRModelFirst.AccessMode ?? EQueryAccessMode.Unspecified,
            };
            response.Data = commandModel;
            response.SetSuccess();
        });
    }

    public async Task<CommonResponse<INpOnGrpcObject>> Execute(TblFldExecutionCommand executionCommand)
    {
        return await CommonProcess<INpOnGrpcObject>(async response =>
        {
            var execResult = await GetExecution(executionCommand);
            if (!execResult.Status)
            {
                response.SetFail(execResult.ErrorMessages, execResult.ErrorCode ?? EErrorCode.DataProcessingError);
                return;
            }

            List<TblFldRModel>? tblFldObjects = execResult.Data;
            if (tblFldObjects is not { Count: > 0 })
            {
                response.SetFail("FldMasterObject not found.", EErrorCode.NotFound);
                return;
            }

            TblFldRModel tblFldRModelFirst = tblFldObjects.First();
            INpOnWrapperResult? wrapperResult = null;
            if (tblFldRModelFirst is { ExecFunc: not null, ExecType: EExecType.ExecFunc })
            {
                string funcName = tblFldRModelFirst.ExecFunc;
                List<INpOnDbCommandParam> parameters = [];

                foreach (var paramObj in tblFldObjects)
                {
                    if (string.IsNullOrWhiteSpace(paramObj.FieldName))
                        continue;

                    int? resolvedInt = ResolveParamTypeInt(paramObj, EDb.Postgres);
                    NpgsqlDbType pgType = resolvedInt.HasValue ? (NpgsqlDbType)resolvedInt.Value : NpgsqlDbType.Unknown;
                    parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>(paramObj.FieldName, null, pgType));
                }

                try
                {
                    EDbAccessMode execAccessMode =
                        (tblFldRModelFirst.AccessMode ?? EQueryAccessMode.Unspecified).ToDbAccessMode();
                    INpOnDbExecFuncCommand funcCommand =
                        new NpOnDbExecFuncCommand(postgresFactoryWrapper.GetDbType(), funcName, parameters)
                            .WithAccessMode(execAccessMode);
                    wrapperResult = await postgresFactoryWrapper.ExecuteAsync(funcCommand);
                }
                catch (Exception ex)
                {
                    _serviceLogger.LogError(ex, "Execute failed for Code='{Code}'.", executionCommand.Code);
                    response.SetFail($"Execute Error: {ex.Message}");
                    return;
                }
            }
            else if (tblFldRModelFirst is { Query: not null, ExecType: EExecType.Query })
            {
                string execString = tblFldRModelFirst.Query;
                List<INpOnDbCommandParam> parameters = [];
                foreach (var paramObj in tblFldObjects)
                {
                    if (string.IsNullOrWhiteSpace(paramObj.FieldName))
                        continue;

                    int? resolvedInt = ResolveParamTypeInt(paramObj, EDb.Postgres);
                    NpgsqlDbType pgType = resolvedInt.HasValue ? (NpgsqlDbType)resolvedInt.Value : NpgsqlDbType.Unknown;
                    parameters.Add(new NpOnDbCommandParam<NpgsqlDbType>(paramObj.FieldName, null, pgType));
                }

                try
                {
                    EDbAccessMode execAccessMode =
                        (tblFldRModelFirst.AccessMode ?? EQueryAccessMode.Unspecified).ToDbAccessMode();
                    INpOnDbCommand queryCommand =
                        new NpOnDbCommand(postgresFactoryWrapper.GetDbType(), execString, parameters)
                            .WithAccessMode(execAccessMode);
                    wrapperResult = await postgresFactoryWrapper.ExecuteAsync(queryCommand);
                }
                catch (Exception ex)
                {
                    _serviceLogger.LogError(ex, "Query failed for Code='{Code}'.", executionCommand.Code);
                    response.SetFail($"Query Error: {ex.Message}");
                    return;
                }
            }

            if (wrapperResult == null)
            {
                response.SetFail("Execution returned null result.");
                return;
            }

            if (!wrapperResult.Status)
            {
                response.SetFail(wrapperResult.ErrorMessage ?? "Query execution failed.");
                return;
            }

            if (wrapperResult is not INpOnTableWrapper tableWrapperResult)
            {
                response.SetFail("ValueFormat not found");
                return;
            }

            if (tableWrapperResult.RowWrappers.Count == 0)
                response.Data = null;
            else
            {
                INpOnGrpcObject grpcObject = tableWrapperResult.ToGrpcTable();
                response.Data = grpcObject;
            }

            response.SetSuccess();
        });
    }

    public async Task<CommonResponse<BulkSyncQueriesRModel?>> BulkSyncQueries(BulkSyncQueriesCommand command)
    {
        return await CommonProcess<BulkSyncQueriesRModel?>(async response =>
        {
            if (command.Queries is not { Count: > 0 })
            {
                response.SetFail("Queries payload cannot be empty.", EErrorCode.NullRequestExceptions);
                return;
            }

            var seenKeys = new HashSet<(string Code, int DbType)>();
            foreach (var q in command.Queries)
            {
                if (string.IsNullOrWhiteSpace(q.Code))
                {
                    response.SetFail("Every query item must define a non-empty Code.", EErrorCode.NullRequestExceptions);
                    return;
                }

                if (!q.DbType.HasValue || (EDb)q.DbType.Value == EDb.Unknown || !((EDb)q.DbType.Value).IsValid())
                {
                    response.SetFail(
                        $"Every query item must define a valid non-Unknown DbType (EDb). Invalid DbType on '{q.Code}'.",
                        EErrorCode.NullRequestExceptions);
                    return;
                }

                if (!seenKeys.Add((q.Code, q.DbType.Value)))
                {
                    response.SetFail(
                        $"Duplicate (Code, DbType) detected in BulkSyncQueries batch: ({q.Code}, {(EDb)q.DbType.Value}).",
                        EErrorCode.DataProcessingError);
                    return;
                }
            }

            string deployVersion = string.IsNullOrWhiteSpace(command.DeployVersion)
                ? IndexerMode.CreateShortGuid()
                : command.DeployVersion;

            var postgresDbType = postgresFactoryWrapper.GetDbType();
            var txCommands = new List<IBaseNpOnDbCommand>(command.Queries.Count * 3);
            var syntheticFallback = new Dictionary<(string Code, int DbType), List<TblFldRModel>>();
            var syncKeys = new List<(string Code, int DbType)>(command.Queries.Count);

            foreach (var item in command.Queries)
            {
                int targetDbInt = item.DbType!.Value;
                EDb targetDb = (EDb)targetDbInt;
                syncKeys.Add((item.Code, targetDbInt));

                Guid tblId = Guid.TryParse(item.Id, out var parsedTblId) && parsedTblId != Guid.Empty
                    ? parsedTblId
                    : IndexerMode.CreateGuid();

                const string upsertTblMasterSql = """
                    INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
                    VALUES (@id, @code, @description, @execfunc, @query, @exectype, @service_name, @db_type, COALESCE(@access_mode, 0))
                    ON CONFLICT (code, db_type) DO UPDATE SET
                        description = EXCLUDED.description,
                        execfunc = EXCLUDED.execfunc,
                        query = EXCLUDED.query,
                        exectype = EXCLUDED.exectype,
                        service_name = EXCLUDED.service_name,
                        access_mode = COALESCE(@access_mode, public.tblmaster.access_mode);
                    """;

                txCommands.Add(new NpOnDbCommand(postgresDbType, upsertTblMasterSql,
                [
                    new NpOnDbCommandParam<NpgsqlDbType>("id", tblId, NpgsqlDbType.Uuid),
                    new NpOnDbCommandParam<NpgsqlDbType>("code", item.Code, NpgsqlDbType.Varchar),
                    new NpOnDbCommandParam<NpgsqlDbType>("description", (object?)item.Description ?? DBNull.Value, NpgsqlDbType.Varchar),
                    new NpOnDbCommandParam<NpgsqlDbType>("execfunc", string.IsNullOrWhiteSpace(item.ExecFunc) ? DBNull.Value : item.ExecFunc, NpgsqlDbType.Varchar),
                    new NpOnDbCommandParam<NpgsqlDbType>("query", (object?)item.Query ?? DBNull.Value, NpgsqlDbType.Text),
                    new NpOnDbCommandParam<NpgsqlDbType>("exectype", item.ExecType, NpgsqlDbType.Integer),
                    new NpOnDbCommandParam<NpgsqlDbType>("service_name", (object?)item.ServiceName ?? DBNull.Value, NpgsqlDbType.Varchar),
                    new NpOnDbCommandParam<NpgsqlDbType>("db_type", targetDbInt, NpgsqlDbType.Integer),
                    new NpOnDbCommandParam<NpgsqlDbType>("access_mode", item.AccessMode.HasValue ? item.AccessMode.Value : DBNull.Value, NpgsqlDbType.Integer),
                ]));

                const string deleteFieldsSql = """
                    DELETE FROM public.fld_query_master
                    WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = @code AND db_type = @db_type);
                    """;

                txCommands.Add(new NpOnDbCommand(postgresDbType, deleteFieldsSql,
                [
                    new NpOnDbCommandParam<NpgsqlDbType>("code", item.Code, NpgsqlDbType.Varchar),
                    new NpOnDbCommandParam<NpgsqlDbType>("db_type", targetDbInt, NpgsqlDbType.Integer),
                ]));

                EQueryAccessMode fallbackAccessMode = item.AccessMode.HasValue
                    ? (EQueryAccessMode)item.AccessMode.Value
                    : EQueryAccessMode.Unspecified;

                var itemModels = new List<TblFldRModel>();
                if (item.Fields is { Count: > 0 })
                {
                    var insertSql = new StringBuilder(
                        "INSERT INTO public.fld_query_master (id, tblmaster_id, field_name, field_type, field_type_string, order_sort, description) " +
                        "SELECT v.id, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort, v.description " +
                        "FROM public.tblmaster t CROSS JOIN (VALUES ");

                    var fieldParams = new List<INpOnDbCommandParam>(2 + item.Fields.Count * 6)
                    {
                        new NpOnDbCommandParam<NpgsqlDbType>("code", item.Code, NpgsqlDbType.Varchar),
                        new NpOnDbCommandParam<NpgsqlDbType>("db_type", targetDbInt, NpgsqlDbType.Integer),
                    };

                    var orderedFields = item.Fields.OrderBy(f => f.OrderSort).ToList();
                    for (int idx = 0; idx < orderedFields.Count; idx++)
                    {
                        var f = orderedFields[idx];
                        Guid fldId = Guid.TryParse(f.Id, out var parsedFldId) && parsedFldId != Guid.Empty
                            ? parsedFldId
                            : IndexerMode.CreateGuid();

                        if (idx > 0) insertSql.Append(", ");
                        insertSql.Append($"(@f_id_{idx}, @f_name_{idx}, @f_type_{idx}, @f_type_str_{idx}, @f_sort_{idx}, @f_desc_{idx})");

                        fieldParams.Add(new NpOnDbCommandParam<NpgsqlDbType>($"f_id_{idx}", fldId, NpgsqlDbType.Uuid));
                        fieldParams.Add(new NpOnDbCommandParam<NpgsqlDbType>($"f_name_{idx}", f.FieldName, NpgsqlDbType.Varchar));
                        fieldParams.Add(new NpOnDbCommandParam<NpgsqlDbType>($"f_type_{idx}", f.FieldType.HasValue ? f.FieldType.Value : DBNull.Value, NpgsqlDbType.Integer));
                        fieldParams.Add(new NpOnDbCommandParam<NpgsqlDbType>($"f_type_str_{idx}", (object?)f.FieldTypeString ?? DBNull.Value, NpgsqlDbType.Varchar));
                        fieldParams.Add(new NpOnDbCommandParam<NpgsqlDbType>($"f_sort_{idx}", f.OrderSort, NpgsqlDbType.Integer));
                        fieldParams.Add(new NpOnDbCommandParam<NpgsqlDbType>($"f_desc_{idx}", (object?)f.Description ?? DBNull.Value, NpgsqlDbType.Varchar));

                        itemModels.Add(new TblFldRModel
                        {
                            TblMaterId = tblId,
                            TblMaterCode = item.Code,
                            QueryDesc = item.Description,
                            ExecFunc = item.ExecFunc,
                            Query = item.Query,
                            FldMasterId = fldId,
                            FieldName = f.FieldName,
                            FieldType = f.FieldType,
                            FieldTypeString = f.FieldTypeString,
                            ExecType = (EExecType)item.ExecType,
                            ServiceName = item.ServiceName,
                            DataBaseType = targetDb,
                            OrderSort = f.OrderSort,
                            AccessMode = fallbackAccessMode,
                        });
                    }

                    insertSql.Append(") AS v(id, field_name, field_type, field_type_string, order_sort, description) WHERE t.code = @code AND t.db_type = @db_type;");
                    txCommands.Add(new NpOnDbCommand(postgresDbType, insertSql.ToString(), fieldParams));
                }
                else
                {
                    itemModels.Add(new TblFldRModel
                    {
                        TblMaterId = tblId,
                        TblMaterCode = item.Code,
                        QueryDesc = item.Description,
                        ExecFunc = item.ExecFunc,
                        Query = item.Query,
                        ExecType = (EExecType)item.ExecType,
                        ServiceName = item.ServiceName,
                        DataBaseType = targetDb,
                        AccessMode = fallbackAccessMode,
                    });
                }

                syntheticFallback[(item.Code, targetDbInt)] = itemModels;
            }

            // Single Postgres ACID transaction guarantees active readers never observe half-written parameters.
            var txResults = await postgresFactoryWrapper.ExecuteWithTransaction(txCommands);
            if (txResults == null || txResults.Count != txCommands.Count || txResults.Values.Any(v => !v.Status))
            {
                string? txError = txResults?.Values.FirstOrDefault(v => !v.Status)?.ErrorMessage;
                _serviceLogger.LogError("BulkSyncQueries transaction failed: {ErrorMessage}", txError);
                response.SetFail(string.IsNullOrWhiteSpace(txError)
                    ? "BulkSyncQueries transaction failed and rolled back cleanly."
                    : $"BulkSyncQueries transaction failed: {txError}");
                return;
            }

            // Reload newly committed view rows and swap L2 cache atomically via AddOrUpdate (NO Clear()).
            var committedGroups = new Dictionary<(string Code, int DbType), List<TblFldRModel>>();
            const string reloadSql = """
                SELECT
                    vw.tbl_id       AS tbl_id,
                    vw.tbl_code     AS tbl_code,
                    vw.query_desc   AS query_desc,
                    vw.exec_func    AS exec_func,
                    vw.query        AS query,
                    vw.exec_type    AS exec_type,
                    vw.service_name AS service_name,
                    vw.db_type      AS db_type,
                    vw.access_mode  AS access_mode,
                    vw.fld_id       AS fld_id,
                    vw.order_sort   AS order_sort,
                    vw.field_name   AS field_name,
                    vw.field_type   AS field_type,
                    vw.field_type_string AS field_type_string
                FROM vw_query_master vw
                JOIN UNNEST(@codes::varchar[], @db_types::int4[]) AS req(code, db_type)
                    ON vw.tbl_code = req.code AND vw.db_type = req.db_type
                ORDER BY vw.order_sort;
                """;

            try
            {
                string[] reloadCodes = syncKeys.Select(k => k.Code).ToArray();
                int[] reloadDbTypes = syncKeys.Select(k => k.DbType).ToArray();

                // Must read Primary immediately after commit to avoid 600s L2/L1 cache poisoning from lagging replicas.
                var reloadCommand = new NpOnDbCommand(
                    postgresDbType,
                    reloadSql,
                    [
                        new NpOnDbCommandParam<NpgsqlDbType>("codes", reloadCodes, NpgsqlDbType.Array | NpgsqlDbType.Varchar),
                        new NpOnDbCommandParam<NpgsqlDbType>("db_types", reloadDbTypes, NpgsqlDbType.Array | NpgsqlDbType.Integer),
                    ])
                    .WithAccessMode(EDbAccessMode.Write);
                var reloadResult = await postgresFactoryWrapper.ExecuteAsync(reloadCommand);

                var loadedRows = reloadResult?
                    .GenericConverter(typeof(TblFldRModel))?
                    .Cast<TblFldRModel>()
                    .ToList();

                if (loadedRows is { Count: > 0 })
                {
                    foreach (var grp in loadedRows
                        .Where(r => !string.IsNullOrEmpty(r.TblMaterCode) && r.DataBaseType.HasValue)
                        .GroupBy(r => (r.TblMaterCode!, (int)r.DataBaseType!.Value)))
                    {
                        committedGroups[grp.Key] = grp.ToList();
                    }
                }
            }
            catch (Exception ex)
            {
                _serviceLogger.LogWarning(ex, "BulkSyncQueries view reload fell back to synthesized post-commit cache entries.");
            }

            foreach (var key in syncKeys)
            {
                List<TblFldRModel> rows = committedGroups.TryGetValue(key, out var dbRows)
                    ? dbRows
                    : syntheticFallback[key];

                internalCache.AddOrUpdate($"code:{key.Code}:db:{key.DbType}", rows, QueryCacheTtl);
                Guid? rowTblId = rows.FirstOrDefault()?.TblMaterId;
                if (rowTblId.HasValue && rowTblId.Value != Guid.Empty)
                {
                    internalCache.AddOrUpdate($"id:{rowTblId.Value}", rows, QueryCacheTtl);
                }
            }

            // Publish single batch invalidation/sync event over Redis Pub/Sub.
            int broadcastReceivers = 0;
            if (redisBroadcastFactoryWrapper != null)
            {
                try
                {
                    var syncItems = syncKeys
                        .Select(k => new QuerySyncItem(k.Code, (EDb)k.DbType))
                        .ToArray();
                    var distinctCodes = syncKeys
                        .Select(k => k.Code)
                        .Distinct(StringComparer.Ordinal)
                        .ToArray();

                    var syncEvent = new RedisBroadcastMessage<QuerySyncBroadcastMessage>
                    {
                        Channel = QuerySyncBroadcastConstant.QuerySyncChannel,
                        Value = new QuerySyncBroadcastMessage
                        {
                            Items = syncItems,
                            Codes = distinctCodes,
                            DeployVersion = deployVersion,
                            IsFullReload = command.IsFullReload,
                            PublishedAtUtc = DateTime.UtcNow,
                        }
                    };
                    var pubResult = await redisBroadcastFactoryWrapper.PublishAsync(syncEvent);
                    if (pubResult is RedisValueWrapper rw && rw.Status && rw.Parent.SingleValue.TryParse(out long count))
                    {
                        broadcastReceivers = (int)count;
                    }
                }
                catch
                {
                    // DB + L2 write-through succeeded; Redis unavailability does not fail query deployment.
                }
            }

            response.Data = new BulkSyncQueriesRModel
            {
                SyncedCount = syncKeys.Count,
                DeployVersion = deployVersion,
                BroadcastReceivers = broadcastReceivers,
            };
            response.SetSuccess();
        });
    }
}
