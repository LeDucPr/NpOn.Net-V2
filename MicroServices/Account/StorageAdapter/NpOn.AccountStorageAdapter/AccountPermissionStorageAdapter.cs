using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using MicroServices.Account.Contracts.NpOn.AccountServiceReadModel.ReadModels;
using MicroServices.Account.Definitions.NpOn.AccountConstant;
using MicroServices.Account.Definitions.NpOn.AccountEnum;
using MicroServices.Account.StorageAdapter.NpOn.AccountStorageAdapter.QueryProtoClient;
using MicroServices.Account.StorageAdapter.NpOn.IAccountStorageAdapter;
using NpgsqlTypes;

namespace MicroServices.Account.StorageAdapter.NpOn.AccountStorageAdapter;

public class AccountPermissionStorageAdapter(
    IPostgresFactoryWrapper postgresFactoryWrapper,
    IQueryCommandClient queryCommandClient
) : IAccountPermissionStorageAdapter
{
    public async Task<List<AccountPermissionExceptionRModel>?> AccountPermissionExceptionGetByAccountId(
        string accountId)
    {
        var command = await queryCommandClient.GetExecCommandAsync(
            AccountPermissionServiceQueryCode.AccountExceptionControllersGetByAccountId,
            EDb.Postgres);
        if (command == null)
            return null;
        var result = await postgresFactoryWrapper.Execute(command
            .AddParameterValue("account_id", accountId));
        return result.ToList<AccountPermissionExceptionRModel>();
    }

    public async Task<bool> AccountPermissionExceptionDeleteOldVersionByHostCode(string hostCode, string versionId)
    {
        if (string.IsNullOrWhiteSpace(hostCode) || string.IsNullOrWhiteSpace(versionId))
            return false;

        try
        {
            var command = await queryCommandClient.GetExecCommandAsync(
                AccountPermissionServiceQueryCode.AccountExceptionControllersDeleteOldVersionByHostCode,
                EDb.Postgres);
            if (command != null)
            {
                var result = await postgresFactoryWrapper.Execute(command
                    .AddParameterValue("host_code", hostCode)
                    .AddParameterValue("version_id", versionId));
                if (result?.Status == true)
                    return true;
            }
        }
        catch
        {
            // Fall through to parameterized SQL fallback when QueryService lookup is unavailable/unseeded.
        }

        const string fallbackSql = """
                                   DELETE FROM acc_srv_account_permission_controller
                                   WHERE host_code = @host_code
                                     AND version_id <> @version_id;
                                   """;
        INpOnDbCommandParam versionParam = Guid.TryParse(versionId, out var parsedVersionId)
            ? new NpOnDbCommandParam<NpgsqlDbType>("version_id", parsedVersionId, NpgsqlDbType.Uuid)
            : new NpOnDbCommandParam("version_id", versionId);

        var fallbackResult = await postgresFactoryWrapper.ExecuteAsync(
            fallbackSql,
            [new NpOnDbCommandParam("host_code", hostCode), versionParam]);
        return fallbackResult?.Status ?? false;
    }

    public async Task<List<AccountPermissionExceptionRModel>?>
        AccountPermissionExceptionGetByAccountIdAndControllerCodes(
            string accountId, string[] controllerCodes)
    {
        var command = await queryCommandClient.GetExecCommandAsync(
            AccountPermissionServiceQueryCode.AccountExceptionControllersGetByAccountIdAndControllerCodes,
            EDb.Postgres);
        if (command == null)
            return null;
        var result = await postgresFactoryWrapper.Execute(command
            .AddParameterValue("account_id", accountId)
            .AddParameterValue("controller_codes", controllerCodes.AsArrayJoin()));
        return result.ToList<AccountPermissionExceptionRModel>();
    }

    public async Task<List<AccountPermissionControllerRModel>?> AccountPermissionControllerGetByCodes(string[]? codes)
    {
        if (codes is not { Length: > 0 })
            return null;
        var command = await queryCommandClient.GetExecCommandAsync(
            AccountPermissionServiceQueryCode.AccountPermissionControllerGetByCodes,
            EDb.Postgres);
        if (command == null)
            return null;
        var result = await postgresFactoryWrapper.Execute(command
            .AddParameterValue("codes", codes.AsArrayJoin()));
        if (result is not { Status: true })
            return null;
        return result.ToList<AccountPermissionControllerRModel>() ?? [];
    }

    public async Task<bool> AccountPermissionExceptionDeleteOrphaned()
    {
        var lookup = await queryCommandClient.GetExecCommandResultAsync(
            AccountPermissionServiceQueryCode.AccountPermissionExceptionDeleteOrphaned,
            EDb.Postgres);
        if (!lookup.Status || lookup.Data == null)
            return false;

        var result = await postgresFactoryWrapper.Execute(lookup.Data);
        return result?.Status ?? false;
    }

    public async Task<bool> AccountPermissionExceptionsReconcileByControllerCodes(string[] controllerCodes)
    {
        if (controllerCodes is not { Length: > 0 })
            return true;

        var lookup = await queryCommandClient.GetExecCommandResultAsync(
            AccountPermissionServiceQueryCode.AccountPermissionExceptionsReconcile,
            EDb.Postgres);
        if (!lookup.Status || lookup.Data == null)
            return false;

        var result = await postgresFactoryWrapper.Execute(lookup.Data
            .AddParameterValue("controller_codes", controllerCodes.AsArrayJoin())
            .AddParameterValue("enable_access", (int)EPermissionAccessController.Enable)
            .AddParameterValue("disable_access", (int)EPermissionAccessController.Disable));
        return result?.Status ?? false;
    }
}
