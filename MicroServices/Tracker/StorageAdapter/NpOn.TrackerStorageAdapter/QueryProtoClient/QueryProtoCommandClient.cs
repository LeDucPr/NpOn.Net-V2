using System.Collections.Concurrent;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Infrastructures.DbFactories.NpOn.RedisFactory.Broadcasts;
using MicroServices.Query.Contract.NpOn.QueryServiceCommand.Queries;
using MicroServices.Query.Contract.NpOn.QueryServiceReadModel.ReadModels;
using MicroServices.Query.Service.NpOn.IQueryService;
using MicroServices.Tracker.Definitions.NpOn.TrackerEnum;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NpOn.CommonGrpcCall;

namespace MicroServices.Tracker.StorageAdapter.NpOn.TrackerStorageAdapter.QueryProtoClient;

/// <summary>
/// Local Code-First gRPC adapter interface for TrackerStorageAdapter.
/// Resolves per-engine queries strictly by composite (Code, EDb) via QueryService (zero hardcoded SQL).
/// </summary>
public interface ITrackerQueryCommandClient
{
    Task<NpOnDbExecuteCommand?> GetExecCommandAsync(
        ETrackerQueryCode queryCode,
        EDb dbType,
        CancellationToken cancellationToken = default);

    Task<NpOnDbExecuteCommand?> GetExecCommandAsync(
        string code,
        EDb dbType,
        CancellationToken cancellationToken = default);

    Task<CommonResponse<NpOnDbExecuteCommand?>> GetExecCommandResultAsync(
        ETrackerQueryCode queryCode,
        EDb dbType,
        CancellationToken cancellationToken = default);

    Task<CommonResponse<NpOnDbExecuteCommand?>> GetExecCommandResultAsync(
        string code,
        EDb dbType,
        CancellationToken cancellationToken = default);

    Task<int> RefreshCodesAsync(
        QuerySyncItem[]? items,
        string[]? legacyCodes = null,
        bool isFullReload = false,
        CancellationToken cancellationToken = default);
}

public interface ITrackerQueryCommandCache
{
    bool TryGet(string code, EDb dbType, out CommandRModel? spec);
    void AddOrUpdate(string code, EDb dbType, CommandRModel spec);
    QuerySyncItem[] GetCachedEntries();
    string[] GetCachedCodes();
}

public sealed class TrackerQueryCommandL1Cache : ITrackerQueryCommandCache
{
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new(StringComparer.Ordinal);

    public static string BuildCacheKey(string code, EDb dbType) => $"{code}:{(int)dbType}";

    public bool TryGet(string code, EDb dbType, out CommandRModel? spec)
    {
        if (_cache.TryGetValue(BuildCacheKey(code, dbType), out var entry))
        {
            spec = entry.Spec;
            return true;
        }

        spec = null;
        return false;
    }

    public void AddOrUpdate(string code, EDb dbType, CommandRModel spec)
    {
        _cache[BuildCacheKey(code, dbType)] = new CacheEntry(new QuerySyncItem(code, dbType), spec);
    }

    public QuerySyncItem[] GetCachedEntries() => _cache.Values.Select(v => v.Key).ToArray();

    public string[] GetCachedCodes() =>
        _cache.Values.Select(v => v.Key.Code).Distinct(StringComparer.Ordinal).ToArray();

    private sealed record CacheEntry(QuerySyncItem Key, CommandRModel Spec);
}

public sealed class TrackerQueryProtoCommandClient(
    IFldMasterService fldMasterService,
    ITrackerQueryCommandCache? l1Cache = null
) : ITrackerQueryCommandClient
{
    private readonly ITrackerQueryCommandCache _cache = l1Cache ?? new TrackerQueryCommandL1Cache();

    public Task<NpOnDbExecuteCommand?> GetExecCommandAsync(
        ETrackerQueryCode queryCode,
        EDb dbType,
        CancellationToken cancellationToken = default)
    {
        return GetExecCommandAsync(queryCode.ToQueryCode(), dbType, cancellationToken);
    }

    public async Task<NpOnDbExecuteCommand?> GetExecCommandAsync(
        string code,
        EDb dbType,
        CancellationToken cancellationToken = default)
    {
        CommonResponse<NpOnDbExecuteCommand?> result = await GetExecCommandResultAsync(code, dbType, cancellationToken);
        return result.Status ? result.Data : null;
    }

    public Task<CommonResponse<NpOnDbExecuteCommand?>> GetExecCommandResultAsync(
        ETrackerQueryCode queryCode,
        EDb dbType,
        CancellationToken cancellationToken = default)
    {
        return GetExecCommandResultAsync(queryCode.ToQueryCode(), dbType, cancellationToken);
    }

    public async Task<CommonResponse<NpOnDbExecuteCommand?>> GetExecCommandResultAsync(
        string code,
        EDb dbType,
        CancellationToken cancellationToken = default)
    {
        var response = new CommonResponse<NpOnDbExecuteCommand?>();

        if (string.IsNullOrWhiteSpace(code))
        {
            response.SetFail("Query code must be specified.", EErrorCode.NullRequestExceptions);
            return response;
        }

        if (dbType == EDb.Unknown || !dbType.IsValid())
        {
            response.SetFail(
                $"DbType (EDb) must be explicitly specified and valid for query '{code}', got '{dbType}' ({(int)dbType}).",
                EErrorCode.NullRequestExceptions);
            return response;
        }

        if (_cache.TryGet(code, dbType, out var cachedSpec) && cachedSpec != null)
        {
            response.Data = CloneExecuteCommand(cachedSpec);
            response.SetSuccess();
            return response;
        }

        cancellationToken.ThrowIfCancellationRequested();

        CommonResponse<CommandRModel?> reply = await fldMasterService.GetExecCommand(
            new TblFldExecutionCommand(code, dbType));

        if (reply == null || !reply.Status || reply.Data == null)
        {
            EErrorCode errorCode = reply?.ErrorCode ?? EErrorCode.NotFound;
            if (reply?.ErrorMessages is { Count: > 0 })
            {
                response.SetFail(reply.ErrorMessages, errorCode);
            }
            else
            {
                response.SetFail(
                    $"Query '{code}' for database '{dbType}' not found or failed in QueryService.",
                    errorCode);
            }

            return response;
        }

        CommandRModel spec = reply.Data;
        _cache.AddOrUpdate(code, dbType, spec);
        response.Data = CloneExecuteCommand(spec);
        response.SetSuccess();
        return response;
    }

    public async Task<int> RefreshCodesAsync(
        QuerySyncItem[]? items,
        string[]? legacyCodes = null,
        bool isFullReload = false,
        CancellationToken cancellationToken = default)
    {
        var targets = new HashSet<QuerySyncItem>();

        if (items is { Length: > 0 })
        {
            foreach (QuerySyncItem item in items)
            {
                if (!string.IsNullOrWhiteSpace(item.Code) && item.DbType != EDb.Unknown && item.DbType.IsValid())
                {
                    targets.Add(item);
                }
            }
        }

        QuerySyncItem[] cachedEntries = _cache.GetCachedEntries();

        if (legacyCodes is { Length: > 0 })
        {
            var codeSet = new HashSet<string>(
                legacyCodes.Where(c => !string.IsNullOrWhiteSpace(c)),
                StringComparer.Ordinal);
            foreach (QuerySyncItem entry in cachedEntries)
            {
                if (codeSet.Contains(entry.Code))
                {
                    targets.Add(entry);
                }
            }
        }

        if (isFullReload)
        {
            foreach (QuerySyncItem entry in cachedEntries)
            {
                targets.Add(entry);
            }
        }

        int refreshed = 0;
        foreach (QuerySyncItem target in targets)
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            if (!isFullReload && !_cache.TryGet(target.Code, target.DbType, out _))
                continue;

            try
            {
                CommonResponse<CommandRModel?> reply = await fldMasterService.GetExecCommand(
                    new TblFldExecutionCommand(target.Code, target.DbType));

                if (reply is { Status: true, Data: not null })
                {
                    _cache.AddOrUpdate(target.Code, target.DbType, reply.Data);
                    refreshed++;
                }
            }
            catch
            {
                // Preserve previous valid cached spec on fetch failure for zero-downtime reads.
            }
        }

        return refreshed;
    }

    public static NpOnDbExecuteCommand CloneExecuteCommand(CommandRModel spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        NpOnDbCommandParam[]? templateParams = spec.Parameters;
        INpOnDbCommandParam[] parameters;
        if (templateParams is { Length: > 0 })
        {
            parameters = new INpOnDbCommandParam[templateParams.Length];
            for (int i = 0; i < templateParams.Length; i++)
            {
                parameters[i] = CloneDbParam(spec.DatabaseType, templateParams[i]);
            }
        }
        else
        {
            parameters = [];
        }

        return new NpOnDbExecuteCommand
        {
            CommandText = spec.CommandText,
            ExecType = spec.ExecType,
            Parameters = parameters,
            AccessMode = spec.AccessMode
        };
    }

    private static INpOnDbCommandParam CloneDbParam(EDb databaseType, NpOnDbCommandParam source)
    {
        if (source is NpOnDbCommandParam<EClickHouseDbType> chParam)
        {
            return new NpOnDbCommandParam<EClickHouseDbType>(chParam.ParamName, chParam.ParamValue, chParam.ParamType);
        }

        if (source.ParamType is EClickHouseDbType chType)
        {
            return new NpOnDbCommandParam<EClickHouseDbType>(source.ParamName, source.ParamValue, chType);
        }

        if (source.ParamType is int rawInt && databaseType == EDb.ClickHouse)
        {
            return new NpOnDbCommandParam<EClickHouseDbType>(source.ParamName, source.ParamValue, (EClickHouseDbType)rawInt);
        }

        if (source.ParamType is Enum typedEnum)
        {
            Type concreteType = source.GetType();
            if (concreteType.IsGenericType &&
                concreteType.GetGenericTypeDefinition() == typeof(NpOnDbCommandParam<>))
            {
                return (INpOnDbCommandParam)Activator.CreateInstance(
                    concreteType,
                    source.ParamName,
                    source.ParamValue,
                    typedEnum)!;
            }
        }

        return new NpOnDbCommandParam(source.ParamName, source.ParamValue, source.ParamType);
    }
}

public sealed class TrackerQueryProtoClientResolver : SharedGrpcClientResolver
{
    protected override Func<IServiceCollection, string, Task> RegistrationAction =>
        (services, url) =>
        {
            services.RegisterGrpcClientLoadBalancing<IFldMasterService>(url);
            services.TryAddSingleton<ITrackerQueryCommandCache, TrackerQueryCommandL1Cache>();
            services.TryAddTransient<ITrackerQueryCommandClient, TrackerQueryProtoCommandClient>();
            return Task.CompletedTask;
        };
}
