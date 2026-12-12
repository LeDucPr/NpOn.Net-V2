using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using MicroServices.Account.StorageAdapter.NpOn.AccountStorageAdapter.QueryProtoClient;

namespace MicroServices.Account.StorageAdapter.NpOn.AccountStorageAdapter;

/// <summary>
/// Multi-EDb execution seam for Account operations.
/// Resolves (Code, EDb) strictly from QueryService via <see cref="IQueryCommandClient"/>,
/// executes through <see cref="IDbFactoryWrapper.Execute(NpOnDbExecuteCommand)"/>,
/// and maps tabular rows via Dynamic IL Emit (<c>.ToList&lt;T&gt;()</c> / <c>.ToFirstOrDefault&lt;T&gt;()</c>).
/// </summary>
public interface IAccountDbQueryExecutor
{
    Task<CommonResponse<INpOnWrapperResult?>> ExecuteAsync(
        IDbFactoryWrapper factoryWrapper,
        string queryCode,
        Action<NpOnDbExecuteCommand>? configureParameters = null,
        CancellationToken cancellationToken = default);

    Task<CommonResponse<List<T>?>> QueryListAsync<T>(
        IDbFactoryWrapper factoryWrapper,
        string queryCode,
        Action<NpOnDbExecuteCommand>? configureParameters = null,
        CancellationToken cancellationToken = default) where T : class;

    Task<CommonResponse<T?>> QueryFirstOrDefaultAsync<T>(
        IDbFactoryWrapper factoryWrapper,
        string queryCode,
        Action<NpOnDbExecuteCommand>? configureParameters = null,
        CancellationToken cancellationToken = default) where T : class;
}

public sealed class AccountDbQueryExecutor(
    IQueryCommandClient queryCommandClient
) : IAccountDbQueryExecutor
{
    public async Task<CommonResponse<INpOnWrapperResult?>> ExecuteAsync(
        IDbFactoryWrapper factoryWrapper,
        string queryCode,
        Action<NpOnDbExecuteCommand>? configureParameters = null,
        CancellationToken cancellationToken = default)
    {
        var response = new CommonResponse<INpOnWrapperResult?>();
        if (factoryWrapper == null)
        {
            response.SetFail("Database factory wrapper must not be null.", EErrorCode.NullRequestExceptions);
            return response;
        }

        EDb dbType = factoryWrapper.GetDbType();
        CommonResponse<NpOnDbExecuteCommand?> lookup =
            await queryCommandClient.GetExecCommandResultAsync(queryCode, dbType, cancellationToken);

        if (!lookup.Status || lookup.Data == null)
        {
            if (lookup.ErrorMessages is { Count: > 0 })
                response.SetFail(lookup.ErrorMessages, lookup.ErrorCode ?? EErrorCode.NotFound);
            else
                response.SetFail($"Query '{queryCode}' for database '{dbType}' could not be resolved.", EErrorCode.NotFound);
            return response;
        }

        NpOnDbExecuteCommand command = lookup.Data;
        configureParameters?.Invoke(command);

        INpOnWrapperResult? result = await factoryWrapper.Execute(command);
        if (result == null || !result.Status)
        {
            response.SetFail(
                result?.ErrorMessage ?? $"Query '{queryCode}' execution failed on database '{dbType}'.",
                EErrorCode.DataProcessingError);
            return response;
        }

        response.Data = result;
        response.SetSuccess();
        return response;
    }

    public async Task<CommonResponse<List<T>?>> QueryListAsync<T>(
        IDbFactoryWrapper factoryWrapper,
        string queryCode,
        Action<NpOnDbExecuteCommand>? configureParameters = null,
        CancellationToken cancellationToken = default) where T : class
    {
        var response = new CommonResponse<List<T>?>();
        CommonResponse<INpOnWrapperResult?> execResponse =
            await ExecuteAsync(factoryWrapper, queryCode, configureParameters, cancellationToken);

        if (!execResponse.Status || execResponse.Data == null)
        {
            if (execResponse.ErrorMessages is { Count: > 0 })
                response.SetFail(execResponse.ErrorMessages, execResponse.ErrorCode ?? EErrorCode.DataProcessingError);
            else
                response.SetFail($"Query '{queryCode}' failed.", EErrorCode.DataProcessingError);
            return response;
        }

        response.Data = execResponse.Data.ToList<T>();
        response.SetSuccess();
        return response;
    }

    public async Task<CommonResponse<T?>> QueryFirstOrDefaultAsync<T>(
        IDbFactoryWrapper factoryWrapper,
        string queryCode,
        Action<NpOnDbExecuteCommand>? configureParameters = null,
        CancellationToken cancellationToken = default) where T : class
    {
        var response = new CommonResponse<T?>();
        CommonResponse<INpOnWrapperResult?> execResponse =
            await ExecuteAsync(factoryWrapper, queryCode, configureParameters, cancellationToken);

        if (!execResponse.Status || execResponse.Data == null)
        {
            if (execResponse.ErrorMessages is { Count: > 0 })
                response.SetFail(execResponse.ErrorMessages, execResponse.ErrorCode ?? EErrorCode.DataProcessingError);
            else
                response.SetFail($"Query '{queryCode}' failed.", EErrorCode.DataProcessingError);
            return response;
        }

        response.Data = execResponse.Data.ToFirstOrDefault<T>();
        response.SetSuccess();
        return response;
    }
}
