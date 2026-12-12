using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using MicroServices.Account.Contracts.NpOn.AccountServiceReadModel.ReadModels;
using MicroServices.Account.Definitions.NpOn.AccountConstant;
using MicroServices.Account.StorageAdapter.NpOn.AccountStorageAdapter.QueryProtoClient;
using MicroServices.Account.StorageAdapter.NpOn.IAccountStorageAdapter;

namespace MicroServices.Account.StorageAdapter.NpOn.AccountStorageAdapter;

public class AccountInfoStorageAdapter(
    IPostgresFactoryWrapper postgresFactoryWrapper,
    IQueryCommandClient queryCommandClient
) : IAccountInfoStorageAdapter
{
    // info
    public async Task<AccountInfoRModel?> AccountInfoActiveGetByAccountId(string accountId)
    {
        var command = await queryCommandClient.GetExecCommandAsync(
            AccountServiceQueryCode.AccountInfoActiveGetByAccountId,
            EDb.Postgres);
        if (command == null)
            return null;
        var result = await postgresFactoryWrapper.Execute(command
            .AddParameterValue("account_id", accountId));
        return result.ToFirstOrDefault<AccountInfoRModel>();
    }

    public async Task<List<AccountInfoRModel>?> AccountInfoActiveGetByAccountIds(string[] accountIds)
    {
        var command = await queryCommandClient.GetExecCommandAsync(
            AccountServiceQueryCode.AccountInfoActiveGetByAccountIds,
            EDb.Postgres);
        if (command == null)
            return null;
        var result = await postgresFactoryWrapper.Execute(command
            .AddParameterValue("account_ids", accountIds.AsArrayJoin()));
        return result.ToList<AccountInfoRModel>();
    }


    // address
    public async Task<List<AccountAddressRModel>?> AccountAddressesGetByIds(string[] accountIds)
    {
        var command = await queryCommandClient.GetExecCommandAsync(
            AccountServiceQueryCode.AccountAddressesGetByIds,
            EDb.Postgres);
        if (command == null)
            return null;
        var result = await postgresFactoryWrapper.Execute(command
            .AddParameterValue("ids", accountIds.AsArrayJoin()));
        return result.ToList<AccountAddressRModel>();
    }

    public async Task<List<AccountAddressRModel>?> AccountAddressesDefaultGetByAccountIds(string[] accountIds)
    {
        var command = await queryCommandClient.GetExecCommandAsync(
            AccountServiceQueryCode.AccountAddressesDefaultGetByAccountIds,
            EDb.Postgres);
        if (command == null)
            return null;
        var result = await postgresFactoryWrapper.Execute(command
            .AddParameterValue("account_ids", accountIds.AsArrayJoin()));
        return result.ToList<AccountAddressRModel>();
    }
}