using System.Security.Cryptography;
using System.Text;
using Common.Applications.NpOn.CommonApplication.Services;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Extensions.NpOn.Saga;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Infrastructures.NpOn.ZeroMqExtCm.TwoWay;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Events;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries;
using MicroServices.Account.Contracts.NpOn.AccountServiceReadModel.ReadModels;
using MicroServices.Account.Definitions.NpOn.AccountEnum;
using MicroServices.Account.Definitions.NpOn.ShareAccountConstant;
using MicroServices.Account.Service.NpOn.AccountService.Services;
using MicroServices.Account.Service.NpOn.IAccountService;
using MicroServices.Account.StorageAdapter.NpOn.IAccountStorageAdapter;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpOn.Core.Tests.Infrastructure;
using Xunit;

namespace NpOn.Core.Tests;

[Collection("PostgresAndRabbitMqSagaSerial")]
public class AuthenticationFlowTests
{
    private const string TestJwtSecret =
        "NpOn-AuthFlow-Verification-Jwt-Key-Must-Exceed-512-Bits-For-HS512-Signing-2026!";

    private static string ComputePasswordHash(string password, bool isAddMd5 = true)
    {
        if (string.IsNullOrWhiteSpace(password))
            return string.Empty;

        if (isAddMd5)
        {
            var md5Bytes = MD5.HashData(Encoding.ASCII.GetBytes(password));
            password = Convert.ToHexString(md5Bytes).ToLower();
        }

        byte[] salt = Encoding.UTF8.GetBytes(ContextServiceCode.DefaultSaltPassword);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, 369, HashAlgorithmName.SHA1, 20);
        return Convert.ToBase64String(hash);
    }

    [Fact]
    public void KhaBanh_PasswordHash_ShouldMatchExpectedDatabaseHash()
    {
        // Arrange
        const string rawPassword = "Banhditusapve@1234";
        const string expectedHash = "jyGimGTAj2niJMgxijU7x7iR1RA=";

        // Act
        var computedHash = ComputePasswordHash(rawPassword);

        // Assert
        Assert.Equal(expectedHash, computedHash);
    }

    [Fact]
    public void AccountLoginQuery_ShouldSerializeAndValidateRequiredFields()
    {
        // Arrange
        var query = new AccountLoginQuery
        {
            UserName = "KhaBanh",
            Password = ComputePasswordHash("Banhditusapve@1234"),
            AuthType = EAuthentication.WebApp,
            ClientId = "WEB_TEST_CLIENT"
        };

        // Assert
        Assert.Equal("KhaBanh", query.UserName);
        Assert.Equal("jyGimGTAj2niJMgxijU7x7iR1RA=", query.Password);
        Assert.Equal(EAuthentication.WebApp, query.AuthType);
        Assert.Equal("WEB_TEST_CLIENT", query.ClientId);
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationPostgres")]
    public async Task Postgres_AccountQuery_ShouldSucceed100TimesWithoutFailure()
    {
        string connStr = LiveTestEndpoints.PostgresAccountConnStr;
        var factory = new PostgresFactoryWrapper(connStr);
        string sql = "SELECT * FROM acc_srv_account WHERE ((LOWER(username) = LOWER(@username)) OR (phone_number = @username)) AND password = @password";

        for (int i = 0; i < 100; i++)
        {
            var prms = new List<INpOnDbCommandParam>
            {
                new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommandParam("username", "KhaBanh"),
                new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommandParam("password", "jyGimGTAj2niJMgxijU7x7iR1RA=")
            };

            var result = await factory.ExecuteAsync(sql, prms);
            Assert.NotNull(result);
            Assert.True(result.Status);

            var account = result.ToFirstOrDefault<AccountRModel>();
            Assert.NotNull(account);
            Assert.Equal("KhaBanh", account.UserName);
            Assert.Equal(EAccountStatus.Active, account.Status);
            Assert.NotEqual(Guid.Empty, account.Id);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationPostgres")]
    public async Task Postgres_AccountQuery_Concurrent50Tasks_ShouldAllSucceed()
    {
        string connStr = LiveTestEndpoints.PostgresAccountConnStr;
        var factory = new PostgresFactoryWrapper(connStr, connectionNumber: 100);
        string sql = "SELECT * FROM acc_srv_account WHERE ((LOWER(username) = LOWER(@username)) OR (phone_number = @username)) AND password = @password";

        var tasks = Enumerable.Range(0, 50).Select(async _ =>
        {
            var prms = new List<INpOnDbCommandParam>
            {
                new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommandParam("username", "KhaBanh"),
                new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommandParam("password", "jyGimGTAj2niJMgxijU7x7iR1RA=")
            };

            var result = await factory.ExecuteAsync(sql, prms);
            Assert.NotNull(result);
            Assert.True(result.Status);

            var account = result.ToFirstOrDefault<AccountRModel>();
            Assert.NotNull(account);
            Assert.Equal("KhaBanh", account.UserName);
            Assert.Equal(EAccountStatus.Active, account.Status);
            Assert.NotEqual(Guid.Empty, account.Id);
        });

        await Task.WhenAll(tasks);
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationPostgres")]
    public async Task Postgres_AuthenticationService_WithSaga_FullAuthLifecycle_SignupLoginRefreshLogout_ShouldSucceed()
    {
        string connStr = LiveTestEndpoints.PostgresAccountConnStr;
        await LiveTestEndpoints.EnsurePostgresV001SchemaAsync(connStr);

        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JwtTokensKey"] = TestJwtSecret,
                ["LoginTokenExpiresTime"] = "60",
                ["RefreshTokenExpiredTime"] = "1440"
            })
            .Build();
        cfg.InitConfigs(typeof(EApplicationConfiguration));

        var factory = new PostgresFactoryWrapper(connStr, new ObjectPoolStore(), connectionNumber: 8, isUseCaching: false);
        var storageAdapter = new LivePgAuthStorageAdapter(factory);
        var authService = new AuthenticationService(
            factory,
            storageAdapter,
            new StubZeroMqFactory(),
            new StubPermissionService(),
            new StubRedisRepository(),
            rabbitMqProducer: null,
            NullLogger<CommonService>.Instance);

        string suffix = Guid.NewGuid().ToString("N")[..10];
        string userName = $"authflow_{suffix}";
        string rawPwd = "StrongAuth@2026!";
        string phone = $"09{Random.Shared.Next(10000000, 99999999)}";
        string email = $"{userName}@npon.vn";

        Guid? createdAccountId = null;
        var sessionIds = new List<string>();

        try
        {
            // 1. Signup (.WithSaga().Merge([account]).PublishOutboxEvent(AccountSaveLoginEvent))
            var signupRes = await authService.Signup(new AccountSignupCommand
            {
                UserName = userName,
                Password = rawPwd,
                FullName = "Auth Flow User",
                PhoneNumber = phone,
                Email = email,
                ClientId = "auth-flow-e2e",
                AuthType = EAuthentication.WebApp
            });
            Assert.True(signupRes.Status, signupRes.Message);
            Assert.NotNull(signupRes.Data);
            createdAccountId = signupRes.Data!.AccountId;
            sessionIds.Add(signupRes.Data.SessionId);
            Assert.Equal(userName, signupRes.Data.UserName);
            Assert.Equal(ETokenStatus.Active, signupRes.Data.TokenStatus);
            Assert.NotEmpty(signupRes.Data.Token!);
            Assert.NotEmpty(signupRes.Data.RefreshToken!);

            // Persist login row via SaveLogin (simulating Inbox consumer)
            var saveSignupLogin = await authService.SaveLogin(signupRes.Data.ToLoginEvent());
            Assert.True(saveSignupLogin.Status, saveSignupLogin.Message);

            // 2. Login (.WithSaga().PublishOutboxEvent(AccountSaveLoginEvent))
            var loginRes = await authService.Login(new AccountLoginQuery
            {
                UserName = userName,
                Password = rawPwd,
                AuthType = EAuthentication.WebApp,
                ClientId = "auth-flow-e2e"
            });
            Assert.True(loginRes.Status, loginRes.Message);
            Assert.NotNull(loginRes.Data);
            sessionIds.Add(loginRes.Data!.SessionId);
            Assert.Equal(createdAccountId, loginRes.Data.AccountId);
            Assert.Equal(userName, loginRes.Data.UserName);
            Assert.Equal("Auth Flow User", loginRes.Data.FullName);

            var saveLoginRes = await authService.SaveLogin(loginRes.Data.ToLoginEvent());
            Assert.True(saveLoginRes.Status, saveLoginRes.Message);

            // 3. RefreshToken (atomic dual outbox events: Logout old + Login new)
            var refreshRes = await authService.RefreshToken(new AccountRefreshTokenQuery
            {
                RefreshToken = loginRes.Data.RefreshToken!,
                SessionId = loginRes.Data.SessionId,
                AuthType = EAuthentication.WebApp
            });
            Assert.True(refreshRes.Status, refreshRes.Message);
            Assert.NotNull(refreshRes.Data);
            sessionIds.Add(refreshRes.Data!.SessionId);
            Assert.NotEqual(loginRes.Data.SessionId, refreshRes.Data.SessionId);

            // Persist Logout old + Login new via SaveLogout / SaveLogin
            var oldLoginRow = await storageAdapter.AccountLoginInfoGetBySessionId(loginRes.Data.SessionId);
            Assert.NotNull(oldLoginRow);
            var saveOldLogout = await authService.SaveLogout(oldLoginRow!.ToLogoutEvent());
            Assert.True(saveOldLogout.Status, saveOldLogout.Message);

            var saveNewLogin = await authService.SaveLogin(refreshRes.Data.ToLoginEvent());
            Assert.True(saveNewLogin.Status, saveNewLogin.Message);

            // 4. LogOut (.WithSaga().PublishOutboxEvent(AccountSaveLogoutEvent))
            var logoutRes = await authService.LogOut(new AccountLogoutQuery
            {
                SessionId = refreshRes.Data.SessionId
            });
            Assert.True(logoutRes.Status, logoutRes.Message);
            Assert.Equal("Logout successful", logoutRes.Data);

            var activeRow = await storageAdapter.AccountLoginInfoGetBySessionId(refreshRes.Data.SessionId);
            Assert.NotNull(activeRow);
            var saveFinalLogout = await authService.SaveLogout(activeRow!.ToLogoutEvent());
            Assert.True(saveFinalLogout.Status, saveFinalLogout.Message);

            // Verify outbox rows (1 signup + 1 login + 2 refresh + 1 logout = 5) in Postgres
            await using var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync();
            await using var outboxCmd = new NpgsqlCommand(
                "SELECT COUNT(*) FROM public.saga_outbox WHERE entity_key = ANY(@keys);", conn);
            outboxCmd.Parameters.AddWithValue("keys", sessionIds.ToArray());
            long outboxCount = Convert.ToInt64(await outboxCmd.ExecuteScalarAsync());
            Assert.Equal(5L, outboxCount);

            await using var loginCmd = new NpgsqlCommand(
                "SELECT COUNT(*) FROM public.acc_srv_account_login WHERE session_id = ANY(@keys);", conn);
            loginCmd.Parameters.AddWithValue("keys", sessionIds.ToArray());
            long loginRowCount = Convert.ToInt64(await loginCmd.ExecuteScalarAsync());
            Assert.Equal(3L, loginRowCount);
        }
        finally
        {
            await using var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync();
            await using var cleanup = new NpgsqlCommand("""
                DELETE FROM public.acc_srv_account_login WHERE session_id = ANY(@keys);
                DELETE FROM public.saga_outbox WHERE entity_key = ANY(@keys);
                DELETE FROM public.acc_srv_account WHERE id = @acc_id;
                """, conn);
            cleanup.Parameters.AddWithValue("keys", sessionIds.ToArray());
            cleanup.Parameters.AddWithValue("acc_id", createdAccountId ?? Guid.Empty);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    private sealed class LivePgAuthStorageAdapter(IPostgresFactoryWrapper pg) : IAuthenticationStorageAdapter
    {
        public async Task<List<AccountRModel>?> AccountGetByNumberPhoneOrEmailOrUsername(string phoneNumber, string email, string username)
        {
            var res = await pg.ExecuteAsync(
                "SELECT * FROM acc_srv_account WHERE username = @u OR email = @e OR phone_number = @p;",
                [
                    new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommandParam("u", username ?? string.Empty),
                    new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommandParam("e", email ?? string.Empty),
                    new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommandParam("p", phoneNumber ?? string.Empty)
                ]);
            return res.ToList<AccountRModel>();
        }

        public async Task<AccountRModel?> AccountGetByUsernameAndPassword(string username, string password)
        {
            var res = await pg.ExecuteAsync(
                "SELECT * FROM acc_srv_account WHERE username = @u AND password = @p LIMIT 1;",
                [
                    new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommandParam("u", username),
                    new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommandParam("p", password)
                ]);
            return res.ToFirstOrDefault<AccountRModel>();
        }

        public async Task<List<AccountLoginRModel>?> AccountLoginInfoGetByRefreshToken(string refreshToken)
        {
            var res = await pg.ExecuteAsync(
                "SELECT * FROM acc_srv_account_login WHERE refresh_token = @rt;",
                [new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommandParam("rt", refreshToken)]);
            return res.ToList<AccountLoginRModel>();
        }

        public async Task<AccountRModel?> AccountGetById(string accountId)
        {
            if (!Guid.TryParse(accountId, out var id)) return null;
            var res = await pg.ExecuteAsync(
                "SELECT * FROM acc_srv_account WHERE id = @id LIMIT 1;",
                [new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommandParam("id", id)]);
            return res.ToFirstOrDefault<AccountRModel>();
        }

        public async Task<List<AccountRModel>?> AccountGetByIds(string[]? accountIds) => [];

        public async Task<AccountLoginRModel?> AccountLoginInfoGetBySessionId(string sessionId)
        {
            var res = await pg.ExecuteAsync(
                "SELECT * FROM acc_srv_account_login WHERE session_id = @sid LIMIT 1;",
                [new Common.Extensions.NpOn.CommonDb.DbCommands.NpOnDbCommandParam("sid", sessionId)]);
            return res.ToFirstOrDefault<AccountLoginRModel>();
        }
    }

    private sealed class StubPermissionService : IAccountPermissionInternalService
    {
        public Task<CommonResponse<AccountPermissionExceptionRModel[]?>> AccountPermissionExceptionQuickGetByAccountId(
            AccountPermissionExceptionGetByAccountIdQuery exceptionGetByAccountIdQuery) => throw new NotImplementedException();
        public Task<CommonResponse<bool>> SyncPermissionWithController(AccountPermissionControllerAddOrChangeCommand[] command) => throw new NotImplementedException();
        public Task<CommonResponse<bool>> ClearOldControllersVersion(AccountPermissionControllerDeleteByHostCodeAndVersionIdCommand command) => throw new NotImplementedException();
        public Task<CommonResponse<bool>> AddOrChangeAccountPermissionException(AccountPermissionExceptionAddOrChangeCommand[] commands) => throw new NotImplementedException();
        public Task<CommonResponse<bool>> AddOrChangeManyAccountPermissionException(AccountPermissionExceptionAddOrChangeManyCommand command) => throw new NotImplementedException();
        public Task<CommonResponse<AccountPermissionExceptionCacheState?>> HealAndRefreshPermissionState(string accountId)
        {
            var r = new CommonResponse<AccountPermissionExceptionCacheState?>();
            r.SetSuccess();
            return Task.FromResult(r);
        }
        public Task<CommonResponse<AccountPermissionControllerRModel?>> GetPermissionControllerByCode(string controllerCode) => throw new NotImplementedException();
    }

    private sealed class StubRedisRepository : IAccountTokenAndPermissionRedisRepository
    {
        public Task<bool> AddCachingPermissionException(string accountId, AccountPermissionExceptionRModel[]? accountPermissions) => Task.FromResult(true);
        public Task<string[]?> GetCachingPermissionException(string accountId) => Task.FromResult<string[]?>(null);
        public Task<bool> SetAccountPermissionState(string accountId, AccountPermissionExceptionCacheState state) => Task.FromResult(true);
        public Task<AccountPermissionExceptionCacheState?> GetAccountPermissionState(string accountId) => Task.FromResult<AccountPermissionExceptionCacheState?>(null);
        public Task<long> GetPermissionCatalogVersion() => Task.FromResult(1L);
        public Task<long> BumpPermissionCatalogVersion() => Task.FromResult(1L);
        public Task<bool> DeleteCachingPermissionExceptionsByAccountId(string accountId) => Task.FromResult(true);
        public Task<bool> DeleteCachingPermissionExceptionsByAccountIds(string[] accountIds) => Task.FromResult(true);
    }

    private sealed class StubZeroMqFactory : IZeroMqTwoWayFactory
    {
        public Task<IZeroMqTwoWayProvider> CreateClientAsync(EUrlConfiguration urlConfig) => throw new NotImplementedException();
        public IZeroMqTwoWayProvider? TryGet(EUrlConfiguration urlConfiguration) => null;
        public Task<bool> TrySendTo<TRequest>(IEnumerable<EUrlConfiguration>? configurations, TRequest request) => Task.FromResult(true);
    }
}
