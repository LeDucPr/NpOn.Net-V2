using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Middlewares;
using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;
using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.Saga;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Infrastructures.DbFactories.NpOn.RedisFactory;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Events;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Senders;
using Common.Infrastructures.NpOn.RedisExtCm.Results;
using Common.Infrastructures.NpOn.ZeroMqExtCm.TwoWay;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Events;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries;
using MicroServices.Account.Contracts.NpOn.AccountServiceDomain.Domains;
using MicroServices.Account.Contracts.NpOn.AccountServiceReadModel.ReadModels;
using MicroServices.Account.Definitions.NpOn.AccountEnum;
using MicroServices.Account.Definitions.NpOn.ShareAccountConstant;
using MicroServices.Account.Service.NpOn.AccountService.Services;
using MicroServices.Account.Service.NpOn.IAccountService;
using MicroServices.Account.StorageAdapter.NpOn.AccountStorageAdapter;
using MicroServices.Account.StorageAdapter.NpOn.IAccountStorageAdapter;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using StackExchange.Redis;
using AccountDomain = MicroServices.Account.Contracts.NpOn.AccountServiceDomain.Domains.Account;

namespace NpOn.Core.Tests;

/// <summary>
/// Regression tests for synchronous post-logout session/refresh-token revocation
/// across both the SSO gateway <see cref="TokenValidationMiddleware"/> and
/// <see cref="AuthenticationService"/>.
/// </summary>
public class SessionRevocationTests
{
    private const string TestJwtSecret = "NpOn-Session-Revocation-Regression-Test-Jwt-Key-At-Least-64-Bytes-2026!";

    [Fact]
    public async Task TokenValidationMiddleware_ShouldRejectInactiveSessionWith401_AndAllowActiveOrInFlightUnrevokedSession()
    {
        EnsureJwtConfigInitialized();

        Guid accountId = Guid.CreateVersion7();
        string revokedSessionId = $"sid-revoked-{Guid.NewGuid():N}";
        string activeSessionId = $"sid-active-{Guid.NewGuid():N}";
        string inFlightSessionId = $"sid-inflight-{Guid.NewGuid():N}";

        var sessionClient = new StubSessionClient(new Dictionary<string, AuthenticatedUserInfo?>(StringComparer.Ordinal)
        {
            [revokedSessionId] = new AuthenticatedUserInfo
            {
                AccountId = accountId.ToString(),
                UserName = "revoked-user",
                SessionId = revokedSessionId,
                TokenStatus = 0 // Inactive
            },
            [activeSessionId] = new AuthenticatedUserInfo
            {
                AccountId = accountId.ToString(),
                UserName = "active-user",
                SessionId = activeSessionId,
                TokenStatus = SecurityClaimConstants.ActiveTokenStatus
            },
            [inFlightSessionId] = null
        });

        var services = new ServiceCollection();
        services.AddSingleton<IAuthenticationSessionClient>(sessionClient);
        await using ServiceProvider sp = services.BuildServiceProvider();

        // 1. Revoked session -> 401 Unauthorized, next NOT called
        bool nextCalled = false;
        var middleware = new TokenValidationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        DefaultHttpContext revokedCtx = CreateAuthenticatedContext(sp, accountId, revokedSessionId);
        await middleware.InvokeAsync(revokedCtx, CreateContextService(revokedCtx));
        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status401Unauthorized, revokedCtx.Response.StatusCode);

        // 2. Active session -> 200 OK, next called
        nextCalled = false;
        DefaultHttpContext activeCtx = CreateAuthenticatedContext(sp, accountId, activeSessionId);
        await middleware.InvokeAsync(activeCtx, CreateContextService(activeCtx));
        Assert.True(nextCalled);
        Assert.Equal(StatusCodes.Status200OK, activeCtx.Response.StatusCode);

        // 3. In-flight Outbox session (null from DB, not revoked) -> 200 OK, next called
        nextCalled = false;
        DefaultHttpContext inFlightCtx = CreateAuthenticatedContext(sp, accountId, inFlightSessionId);
        await middleware.InvokeAsync(inFlightCtx, CreateContextService(inFlightCtx));
        Assert.True(nextCalled);
        Assert.Equal(StatusCodes.Status200OK, inFlightCtx.Response.StatusCode);
    }

    [Fact]
    public async Task AuthenticationService_LogOut_ShouldImmediatelyRevokeSessionForGetLogonInfo_RefreshToken_AndLateSaveLogin()
    {
        EnsureJwtConfigInitialized();

        Guid accountId = Guid.CreateVersion7();
        string activeSessionId = $"sid-live-{Guid.NewGuid():N}";
        string refreshToken = $"rt-{Guid.NewGuid():N}";
        string inFlightSessionId = $"sid-fast-logout-{Guid.NewGuid():N}";

        var redisWrapper = new InMemoryRedisFactoryWrapper();
        var redisRepo = new AccountTokenAndPermissionRedisRepository(redisWrapper);
        var postgres = new InMemoryPostgresFactoryWrapper();
        var storage = new InMemoryAuthStorageAdapter();

        storage.SeedAccount(new AccountRModel
        {
            Id = accountId,
            UserName = "revocation_user",
            Password = "hashed-password",
            FullName = "Revocation User",
            PhoneNumber = "0900000001",
            Email = "revocation@npon.vn",
            Status = EAccountStatus.Active,
            Permission = EPermission.User
        });

        // Seed an Active login row in Postgres (simulating a session not yet updated by async SaveLogout consumer)
        storage.SeedLogin(new AccountLoginRModel
        {
            Id = Guid.CreateVersion7(),
            AccountId = accountId,
            UserName = "revocation_user",
            Password = "hashed-password",
            AuthType = EAuthentication.WebApp,
            LoginType = ELoginType.Default,
            SessionId = activeSessionId,
            RefreshToken = refreshToken,
            Token = "jwt-placeholder",
            MinuteExpire = 60,
            TokenStatus = ETokenStatus.Active
        });

        var runtimeCtx = new SagaRuntimeContext(
            executor: null,
            auditChannel: null,
            loggerFactory: null,
            fieldPlugins: null,
            coreOptions: new NpOnSagaCoreOptions(),
            telemetryObserver: null,
            postgresMergeStrategy: new StubSagaPostgresMergeStrategy());

        var authService = new AuthenticationService(
            postgres,
            storage,
            new StubZeroMqFactory(),
            new StubPermissionInternalService(),
            redisRepo,
            NullLogger<AuthenticationService>.Instance,
            new NoOpRabbitMqProducer(),
            new SagaRuntimeAccessor(runtimeCtx));

        // 1. LogOut succeeds and marks session revoked in Redis synchronously
        var logoutRes = await authService.LogOut(new AccountLogoutQuery
        {
            SessionId = activeSessionId,
            ProcessUId = accountId.ToString()
        });
        Assert.True(logoutRes.Status, logoutRes.Message);
        Assert.Equal("Logout successful", logoutRes.Data);

        // 2. GetLogonTokenBySessionId immediately sees Inactive (even while DB row still has Active)
        var sessionRes = await authService.GetLogonTokenBySessionId(
            new AccountGetLogonInfoBySessionIdQuery { SessionId = activeSessionId });
        Assert.True(sessionRes.Status, sessionRes.Message);
        Assert.NotNull(sessionRes.Data);
        Assert.Equal(ETokenStatus.Inactive, sessionRes.Data!.TokenStatus);

        // 3. RefreshToken with the revoked session fails immediately
        var refreshRes = await authService.RefreshToken(new AccountRefreshTokenQuery
        {
            RefreshToken = refreshToken,
            SessionId = activeSessionId,
            AuthType = EAuthentication.WebApp,
            LoginType = ELoginType.Default
        });
        Assert.False(refreshRes.Status);

        // 4. Late SaveLogin arrival for a revoked session must persist as Inactive (never resurrect Active)
        var lateSaveRes = await authService.SaveLogin(new AccountSaveLoginEvent
        {
            Id = Guid.CreateVersion7(),
            AccountId = accountId,
            UserName = "revocation_user",
            Password = "hashed-password",
            AuthType = EAuthentication.WebApp,
            LoginType = ELoginType.Default,
            SessionId = activeSessionId,
            RefreshToken = $"rt-late-{Guid.NewGuid():N}",
            Token = "jwt-late",
            MinuteExpire = 60,
            TokenStatus = ETokenStatus.Active
        });
        Assert.True(lateSaveRes.Status, lateSaveRes.Message);
        AccountLogin persistedDomain = Assert.Single(postgres.AddedLogins);
        Assert.Equal(ETokenStatus.Inactive, persistedDomain.TokenStatus);

        // 5. Fast LogOut before SaveLogin wrote the DB row (null in DB, ProcessUId present) revokes via tombstone
        var fastLogoutRes = await authService.LogOut(new AccountLogoutQuery
        {
            SessionId = inFlightSessionId,
            ProcessUId = accountId.ToString()
        });
        Assert.True(fastLogoutRes.Status, fastLogoutRes.Message);

        var fastSessionRes = await authService.GetLogonTokenBySessionId(
            new AccountGetLogonInfoBySessionIdQuery { SessionId = inFlightSessionId });
        Assert.True(fastSessionRes.Status, fastSessionRes.Message);
        Assert.NotNull(fastSessionRes.Data);
        Assert.Equal(ETokenStatus.Inactive, fastSessionRes.Data!.TokenStatus);
    }

    private static void EnsureJwtConfigInitialized()
    {
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:Jwt:SigningKey"] = TestJwtSecret,
                ["Auth:Jwt:LoginTokenExpiresMinutes"] = "60",
                ["Auth:Jwt:RefreshTokenExpiresMinutes"] = "1440",
            })
            .Build();
        cfg.InitConfigs(typeof(EApplicationConfiguration));
    }

    private static DefaultHttpContext CreateAuthenticatedContext(
        IServiceProvider sp,
        Guid accountId,
        string sessionId)
    {
        string activeSecret = EApplicationConfiguration.JwtTokensKey.GetAppSettingConfig().AsDefaultString();
        if (string.IsNullOrWhiteSpace(activeSecret))
            activeSecret = TestJwtSecret;

        byte[] key = Encoding.UTF8.GetBytes(activeSecret);
        List<Claim> claims =
        [
            new(ContextServiceCode.SessionCode, sessionId),
            new(ContextServiceCode.TokenCreatedUtc, DateTime.UtcNow.AddMinutes(30).ToIso8601()),
            new(ContextServiceCode.Permission, EPermission.User.EnumAsInt().AsDefaultString()),
            new(ContextServiceCode.MinuteExpirePrefix, "60"),
            new(JwtRegisteredClaimNames.UniqueName, "test-user"),
            new(JwtRegisteredClaimNames.Sid, accountId.ToString())
        ];

        var handler = new JwtSecurityTokenHandler();
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddMinutes(60),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha512)
        };
        string token = handler.WriteToken(handler.CreateToken(descriptor));

        var ctx = new DefaultHttpContext { RequestServices = sp };
        ctx.Request.Headers.Authorization = $"Bearer {token}";
        return ctx;
    }

    private static ContextService CreateContextService(HttpContext ctx) =>
        new(NullLogger<ContextService>.Instance, new HttpContextAccessor { HttpContext = ctx }, new NoOpLogAction());

    private sealed class StubSessionClient(IReadOnlyDictionary<string, AuthenticatedUserInfo?> sessions)
        : IAuthenticationSessionClient
    {
        public Task<AuthenticatedUserInfo?> GetLogonInfoBySessionIdAsync(
            string sessionId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(sessions.GetValueOrDefault(sessionId));

        public Task<bool> CheckLogonPermissionExceptionControllersAsync(
            string accountId,
            string controllerCode,
            bool isHasBasePermission,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(isHasBasePermission);
    }

    private sealed class InMemoryAuthStorageAdapter : IAuthenticationStorageAdapter
    {
        private readonly ConcurrentDictionary<Guid, AccountRModel> _accounts = new();
        private readonly ConcurrentDictionary<string, AccountLoginRModel> _loginsBySession = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, AccountLoginRModel> _loginsByRefresh = new(StringComparer.Ordinal);

        public void SeedAccount(AccountRModel account) => _accounts[account.Id] = account;

        public void SeedLogin(AccountLoginRModel login)
        {
            _loginsBySession[login.SessionId] = login;
            if (!string.IsNullOrWhiteSpace(login.RefreshToken))
                _loginsByRefresh[login.RefreshToken] = login;
        }

        public Task<List<AccountRModel>?> AccountGetByNumberPhoneOrEmailOrUsername(
            string phoneNumber, string email, string username) =>
            Task.FromResult<List<AccountRModel>?>([]);

        public Task<AccountRModel?> AccountGetByUsernameAndPassword(string username, string password) =>
            Task.FromResult<AccountRModel?>(null);

        public Task<List<AccountLoginRModel>?> AccountLoginInfoGetByRefreshToken(string refreshToken) =>
            Task.FromResult<List<AccountLoginRModel>?>(
                _loginsByRefresh.TryGetValue(refreshToken, out var login) ? [login] : []);

        public Task<AccountRModel?> AccountGetById(string accountId) =>
            Task.FromResult(Guid.TryParse(accountId, out Guid id) ? _accounts.GetValueOrDefault(id) : null);

        public Task<List<AccountRModel>?> AccountGetByIds(string[]? accountIds) =>
            Task.FromResult<List<AccountRModel>?>([]);

        public Task<AccountLoginRModel?> AccountLoginInfoGetBySessionId(string sessionId) =>
            Task.FromResult(_loginsBySession.GetValueOrDefault(sessionId));
    }

    private sealed class InMemoryRedisFactoryWrapper : IRedisFactoryWrapper
    {
        private readonly ConcurrentDictionary<string, string> _kv = new(StringComparer.Ordinal);

        public string? FactoryOptionCode => "in-memory-redis";
        public EDb GetDbType() => EDb.Redis;

        public Task<INpOnWrapperResult?> SetAsBaseResult(string key, string value, TimeSpan? expiry = null)
        {
            _kv[key] = value;
            var res = new NpOnWrapperResult();
            res.SetSuccess();
            return Task.FromResult<INpOnWrapperResult?>(res);
        }

        public Task<RedisValueWrapper?> Get(string key) =>
            Task.FromResult(_kv.TryGetValue(key, out string? val)
                ? new RedisValueWrapper(new RedisValueContainer(new RedisValue(val)))
                : null);

        public Task<INpOnWrapperResult?> DeleteManyAsBaseResult(params string[] keys)
        {
            foreach (string k in keys) _kv.TryRemove(k, out _);
            var res = new NpOnWrapperResult();
            res.SetSuccess();
            return Task.FromResult<INpOnWrapperResult?>(res);
        }

        public Task<INpOnWrapperResult?> GetAsBaseResult(string key) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> DeleteAsBaseResult(string key) => DeleteManyAsBaseResult(key);
        public Task<RedisValueWrapper?> Set(string key, string value, TimeSpan? expiry = null) => throw new NotImplementedException();
        public Task<RedisValueWrapper?> Delete(string key) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> GetManyAsBaseResult(params string[] keys) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> SetManyAsBaseResult(Dictionary<string, string> keyValues, TimeSpan? expiry = null) => throw new NotImplementedException();
        public Task<RedisValueWrapper?> GetMany(params string[] keys) => throw new NotImplementedException();
        public Task<RedisValueWrapper?> SetMany(Dictionary<string, string> keyValues, TimeSpan? expiry = null) => throw new NotImplementedException();
        public Task<RedisValueWrapper?> DeleteMany(params string[] keys) => throw new NotImplementedException();
        public Task<RedisValueWrapper?> CustomizeString(string commandText) => throw new NotImplementedException();
        public Task<RedisValueWrapper?> CustomizeCommand(INpOnDbCommand command) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> CustomizeStringAsBaseResult(string commandText) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> CustomizeCommandAsBaseResult(INpOnDbCommand command) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Publish(string channel) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Subscribe(Common.Extensions.NpOn.BaseDbFactory.Broadcasts.BaseBroadcastMessage message) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters) => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters) => throw new NotImplementedException();
        public Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(IEnumerable<IBaseNpOnDbCommand> commands) => throw new NotImplementedException();
    }

    private sealed class InMemoryPostgresFactoryWrapper : IPostgresFactoryWrapper
    {
        public List<AccountLogin> AddedLogins { get; } = [];

        public string? FactoryOptionCode => "in-memory-postgres";
        public EDb GetDbType() => EDb.Postgres;

        public Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain
        {
            foreach (T item in domains)
            {
                if (item is AccountLogin login)
                    AddedLogins.Add(login);
            }

            var res = new NpOnWrapperResult();
            res.SetSuccess();
            return Task.FromResult<INpOnWrapperResult?>(res);
        }

        private static Task<INpOnWrapperResult?> SuccessResult()
        {
            var res = new NpOnWrapperResult();
            res.SetSuccess();
            return Task.FromResult<INpOnWrapperResult?>(res);
        }

        public Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => Add(domains, isUseDefaultWhenNull);
        public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => Merge(domains, isUseDefaultWhenNull);
        public Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => SuccessResult();
        public Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => SuccessResult();
        public Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain => SuccessResult();
        public Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand) => SuccessResult();
        public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain =>
            new NpOnDbCommand(EDb.Postgres, "INMEMORY");
        public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters) => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters) => throw new NotImplementedException();
        public Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(IEnumerable<IBaseNpOnDbCommand> commands) => throw new NotImplementedException();
    }

    private sealed class StubSagaPostgresMergeStrategy : ISagaPostgresMergeStrategy
    {
        public bool CanHandle(IBulkCapableFactoryWrapper repository) => true;

        public Task<SagaCommitResult> CommitAsync(SagaTransactionExecutionPlan plan, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SagaCommitResult
            {
                Succeeded = true,
                OutboxInsertedCount = plan.ExplicitOutboxEvents.Count
            });
    }

    private sealed class StubPermissionInternalService : IAccountPermissionInternalService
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

    private sealed class StubZeroMqFactory : IZeroMqTwoWayFactory
    {
        public Task<IZeroMqTwoWayProvider> CreateClientAsync(EUrlConfiguration urlConfig) => throw new NotImplementedException();
        public IZeroMqTwoWayProvider? TryGet(EUrlConfiguration urlConfiguration) => null;
        public Task<bool> TrySendTo<TRequest>(IEnumerable<EUrlConfiguration>? configurations, TRequest request) => Task.FromResult(true);
    }

    private sealed class NoOpRabbitMqProducer : IRabbitMqProducer
    {
        public void AddEvent(IRabbitMqEvent @event, bool isCompress = false) { }
    }

    private sealed class NoOpLogAction : ILogAction
    {
        public Task Push(string serviceName, string action, object? request, object? response, object? userInfo,
            TimeSpan executeTime, string requestUrl = "", string connectionId = "", string requestId = "",
            object? trackingProcessTime = null) => Task.CompletedTask;
        public Task PushError(string serviceName, string action, object? request, Exception exception, object? userInfo,
            TimeSpan executeTime, string requestUrl = "", string connectionId = "", string requestId = "",
            object? trackingProcessTime = null) => Task.CompletedTask;
        public Task PushError(string serviceName, string action, object? request, object? response, Exception exception,
            object? userInfo, TimeSpan executeTime, string requestUrl = "", string connectionId = "", string requestId = "",
            object? trackingProcessTime = null) => Task.CompletedTask;
        public void Tracking((string Key, string Value)[]? parameters, int minuteCacheExpire, TimeSpan executeTime,
            Exception? exception, string? keyCache, string requestUrl, string requestPath, string connectionId,
            string requestId, object? tracking) { }
        public void Tracking(string componentId, int pageIndex, int pageSize, (string Key, string Value)[]? parameters,
            int minuteCacheExpire, TimeSpan executeTime, Exception? exception, string? keyCache, string requestUrl,
            string requestPath, string connectionId, string requestId, object? tracking) { }
        public void Tracking(string pageId, int deviceType, Dictionary<string, string>? conditions, long? minuteCacheExpire,
            TimeSpan executeTime, Exception? exception, int httpStatusCode, string? keyCache, string requestUrl,
            string requestId, string connectionId) { }
    }
}
