using System.ServiceModel;
using Common.Applications.ApplicationsExtensions.NpOn.AddGrpcAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Attributes;
using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;
using Common.Applications.ApplicationsExtensions.NpOn.ZeroMqAppExtUse;
using Common.Applications.NpOn.CommonApplication.Extensions;
using Common.Extensions.NpOn.BaseDbFactory.Generics;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.HeaderConfig;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.Messaging;
using Common.Infrastructures.NpOn.CassandraExtCm.Connections;
using Common.Infrastructures.NpOn.ZeroMqExtCm.TwoWay;
using Grpc.Net.ClientFactory;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Events;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries;
using MicroServices.Account.Contracts.NpOn.AccountServiceReadModel.ReadModels;
using MicroServices.Account.Definitions.NpOn.AccountEnum;
using MicroServices.Account.Service.NpOn.IAccountService;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NpOn.CommonGrpcCall;
using ProtoBuf;
using ProtoBuf.Meta;
using AccountHostingApp = MicroServices.Account.Service.NpOn.AccountService.Services.HostingApp;
using SsoHostingApp = Controllers.NpOn.SSO.Controllers.HostingApp;
using TrackerHostingApp = MicroServices.Tracker.Service.NpOn.TrackerService.Services.HostingApp;

namespace NpOn.Core.Tests;

public sealed class DiContainerValidationRegressionTests
{
    [Fact]
    public void ZeroMqMessaging_AddMultiClientsAndTwoWay_PassesValidateScopesAndSharesHandlerInstance()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);

        services.AddNpOnMessaging()
            .AddZeroMqMultiClients([EUrlConfiguration.TrackerServiceUrl])
            .AddZeroMqTwoWay(
                "inproc://regression-zeromq-twoway",
                typeof(SampleZeroMqHandler),
                typeof(SampleZeroMqHandler));

        using var sp = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        Assert.NotNull(sp.GetRequiredService<IZeroMqTwoWayFactory>());

        var baseHandlers = sp.GetServices<BaseZeroMqTwoWayHandler>().ToArray();
        var singleBase = Assert.Single(baseHandlers);
        var typedHandler = sp.GetRequiredService<SampleZeroMqHandler>();
        Assert.Same(singleBase, typedHandler);

        var hostedServices = sp.GetServices<IHostedService>().ToArray();
        Assert.Contains(hostedServices, static h => h is ZeroMqWarmupHostedService);
        Assert.Contains(hostedServices, static h => h is ZeroMqTwoWayWakeupService);
    }

    [Fact]
    public async Task TrackerHostingApp_WithoutClickHouseOrRedis_PassesValidateOnBuildAndStartsCleanly()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddHostedService<TrackerHostingApp>();

        await using var sp = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        var hosted = Assert.Single(sp.GetServices<IHostedService>());
        Assert.IsType<TrackerHostingApp>(hosted);

        await hosted.StartAsync(CancellationToken.None);
        await hosted.StopAsync(CancellationToken.None);
    }

    [Fact]
    public void SsoHostingApp_WithScopedGrpcHeaderConfig_PassesValidateScopesAndValidateOnBuild()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddHttpContextAccessor();
        services.AddSingleton<IActionDescriptorCollectionProvider, EmptyActionDescriptorCollectionProvider>();
        services.AddNpOnGrpc();
        services.AddSingleton<IInterServiceTokenService>(new InterServiceTokenService(
            "NpOn-Regression-InterService-Secret-Key-At-Least-32-Chars!",
            TimeSpan.FromHours(1),
            TimeSpan.FromHours(2)));
        services.AddScoped<GrpcHeaderConfig>(sp => new GrpcHeaderConfig(
            EGrpcEndUseType.InternalServer,
            null,
            sp.GetRequiredService<IInterServiceTokenService>(),
            "NpOn.SSO"));

        services.AddNpOnJwtSecurity()
            .AddSessionClient<StubSessionClient>()
            .AddPermissionSyncClient<StubPermissionSyncClient>();

        services.AddHostedService<SsoHostingApp>();

        using var sp = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        var hosted = Assert.Single(sp.GetServices<IHostedService>());
        Assert.IsType<SsoHostingApp>(hosted);
    }

    [Fact]
    public async Task AccountHostingApp_WithScopedGrpcHeaderConfig_PassesValidateScopesAndActivatesCleanly()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddHttpContextAccessor();
        services.AddNpOnGrpc();
        services.AddSingleton<IInterServiceTokenService>(new InterServiceTokenService(
            "NpOn-Regression-InterService-Secret-Key-At-Least-32-Chars!",
            TimeSpan.FromHours(1),
            TimeSpan.FromHours(2)));
        services.AddScoped<GrpcHeaderConfig>(sp => new GrpcHeaderConfig(
            EGrpcEndUseType.InternalServer,
            null,
            sp.GetRequiredService<IInterServiceTokenService>(),
            "NpOn.AccountService"));
        services.AddScoped<IAuthenticationService, StubAuthenticationService>();
        services.AddHostedService<AccountHostingApp>();

        await using var sp = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        var hosted = Assert.Single(sp.GetServices<IHostedService>());
        Assert.IsType<AccountHostingApp>(hosted);

        await hosted.StartAsync(CancellationToken.None);
        await hosted.StopAsync(CancellationToken.None);
    }

    [Fact]
    public void PermissionControllerAttribute_StringCodeOverload_CompilesUnambiguouslyAndChecksCodes()
    {
        var codeOnlyAttr = new PermissionControllerAttribute("USER_READ");
        Assert.Equal(0L, codeOnlyAttr.PermissionMask);
        Assert.False(codeOnlyAttr.IsHasPermission(1L, "USER_READ"));

        var codeWithMaskAttr = new PermissionControllerAttribute("USER_READ", 1L | 2L);
        Assert.Equal(3L, codeWithMaskAttr.PermissionMask);
        Assert.True(codeWithMaskAttr.IsHasPermission(1L, "USER_READ"));
        Assert.False(codeWithMaskAttr.IsHasPermission(1L, "ADMIN_WRITE"));
        Assert.False(codeWithMaskAttr.IsHasPermission(0L, "USER_READ"));
    }

    [Fact]
    public void GrpcQuery_CommonQueryAndCommonAbsQuery_RoundTripThroughProtobufNetDeepClone()
    {
        DateTime utcNow = new(2026, 12, 11, 19, 30, 0, DateTimeKind.Utc);
        GrpcQuery common = new CommonQuery
        {
            Status = true,
            ErrorCode = EErrorCode.NoErrorCode,
            Object = "payload-1",
            QueryUtcTime = utcNow
        };

        var clonedCommon = Assert.IsType<CommonQuery>(Serializer.DeepClone(common));
        Assert.True(clonedCommon.Status);
        Assert.Equal(EErrorCode.NoErrorCode, clonedCommon.ErrorCode);
        Assert.Equal("payload-1", clonedCommon.Object);
        Assert.Equal(utcNow, clonedCommon.QueryUtcTime);

        var isolatedModel = RuntimeTypeModel.Create();
        isolatedModel.Add(typeof(GrpcQuery), applyDefaultBehaviour: true);
        isolatedModel.Add(typeof(CommonAbsQuery), applyDefaultBehaviour: true)
            .AddSubType(150, typeof(RegressionAbsQuery));
        isolatedModel.Add(typeof(RegressionAbsQuery), applyDefaultBehaviour: true);

        GrpcQuery abs = new RegressionAbsQuery
        {
            Status = true,
            ErrorCode = EErrorCode.NoErrorCode,
            Object = "abs-payload",
            QueryUtcTime = utcNow,
            CorrelationTag = "corr-42"
        };

        var clonedAbs = Assert.IsType<RegressionAbsQuery>(isolatedModel.DeepClone(abs));
        Assert.True(clonedAbs.Status);
        Assert.Equal("abs-payload", clonedAbs.Object);
        Assert.Equal("corr-42", clonedAbs.CorrelationTag);
        Assert.Equal(utcNow, clonedAbs.QueryUtcTime);

        var login = new AccountLoginQuery
        {
            UserName = "alice",
            AuthType = EAuthentication.WebApp,
            ClientId = "sso-regression",
            QueryUtcTime = utcNow
        };

        var clonedLogin = Assert.IsType<AccountLoginQuery>(Serializer.DeepClone<BaseAccountCommand>(login));
        Assert.Equal("alice", clonedLogin.UserName);
        Assert.Equal("sso-regression", clonedLogin.ClientId);
    }

    [Fact]
    public void ILogAction_RegisteredAsSingletonAcrossJwtSecurityAndLoggerMode()
    {
        var jwtServices = new ServiceCollection();
        jwtServices.AddNpOnJwtSecurity();
        var jwtDescriptor = Assert.Single(jwtServices, d => d.ServiceType == typeof(ILogAction));
        Assert.Equal(ServiceLifetime.Singleton, jwtDescriptor.Lifetime);

        var compatServices = new ServiceCollection();
#pragma warning disable CS0618
        compatServices.UseTokenValidatorDefaultMode();
#pragma warning restore CS0618
        var compatDescriptor = Assert.Single(compatServices, d => d.ServiceType == typeof(ILogAction));
        Assert.Equal(ServiceLifetime.Singleton, compatDescriptor.Lifetime);

        var loggerServices = new ServiceCollection();
        loggerServices.AddNpOnLogging();
        var loggerDescriptor = Assert.Single(loggerServices, d => d.ServiceType == typeof(ILogAction));
        Assert.Equal(ServiceLifetime.Singleton, loggerDescriptor.Lifetime);

        var combinedServices = new ServiceCollection();
        combinedServices.AddNpOnJwtSecurity();
        combinedServices.AddNpOnLogging();
        var combinedDescriptor = Assert.Single(combinedServices, d => d.ServiceType == typeof(ILogAction));
        Assert.Equal(ServiceLifetime.Singleton, combinedDescriptor.Lifetime);
    }

    [Fact]
    public void PermissionRequiredAttribute_NonZeroMask_DeniesZeroPermissionMask()
    {
        var restricted = new PermissionRequiredAttribute("Manage", 2L);
        Assert.False(restricted.IsHasPermission(0L));
        Assert.True(restricted.IsHasPermission(2L));
        Assert.False(restricted.IsHasPermission(1L));

        var unrestricted = new PermissionRequiredAttribute("Open");
        Assert.True(unrestricted.IsHasPermission(0L));
        Assert.True(unrestricted.IsHasPermission(2L));
    }

    [Fact]
    public void LoggerMode_AddNpOnLogging_DoesNotMutateGlobalStaticLogLogger()
    {
        Serilog.ILogger previous = Serilog.Log.Logger;
        Serilog.ILogger sentinel = new Serilog.LoggerConfiguration().CreateLogger();
        Serilog.Log.Logger = sentinel;
        try
        {
            var services = new ServiceCollection();
            services.AddNpOnLogging();

            Assert.True(ReferenceEquals(sentinel, Serilog.Log.Logger));

            using var sp = services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true
            });

            Assert.True(ReferenceEquals(sentinel, Serilog.Log.Logger));
            Assert.NotNull(sp.GetRequiredService<ILogger<DiContainerValidationRegressionTests>>());
        }
        finally
        {
            Serilog.Log.Logger = previous;
            (sentinel as IDisposable)?.Dispose();
        }
    }

    [Fact]
    public void SharedGrpcClientResolver_AddConnectService_PreservesExplicitUrlOverEnumFallback()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddHttpContextAccessor();
        services.AddNpOnGrpc();
        services.AddScoped<GrpcHeaderConfig>(_ => new GrpcHeaderConfig(
            EGrpcEndUseType.InternalServer,
            null,
            null,
            "NpOn.Test"));

        services.AddConnectService(
            new ActionGrpcClientResolver((s, resolvedUrl) =>
                s.RegisterGrpcClientLoadBalancing<IExplicitUrlProbeGrpcClient>(resolvedUrl)),
            url: "http://127.0.0.1:45123",
            eUrlConfiguration: EUrlConfiguration.AccountServiceUrl);

        using var sp = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        var optionsMonitor = sp.GetRequiredService<IOptionsMonitor<GrpcClientFactoryOptions>>();
        GrpcClientFactoryOptions clientOptions = optionsMonitor.Get(nameof(IExplicitUrlProbeGrpcClient));
        Assert.NotNull(clientOptions.Address);
        Assert.Equal("127.0.0.1", clientOptions.Address!.Host);
        Assert.Equal(45123, clientOptions.Address.Port);
    }

    [Fact]
    public async Task ZeroMqTwoWayFactory_IsolatedPerContainer_DoesNotShareStaticCache()
    {
        static ServiceProvider BuildIsolatedProvider(string endpoint)
        {
            var services = new ServiceCollection();
            services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
            services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
            services.AddNpOnMessaging()
                .AddZeroMqMultiClients([EUrlConfiguration.TrackerServiceUrl])
                .AddZeroMqTwoWay(endpoint, typeof(SampleZeroMqHandler));

            return services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true
            });
        }

        await using ServiceProvider sp1 = BuildIsolatedProvider($"inproc://zeromq-isolated-1-{Guid.NewGuid():N}");
        await using ServiceProvider sp2 = BuildIsolatedProvider($"inproc://zeromq-isolated-2-{Guid.NewGuid():N}");

        IZeroMqTwoWayFactory factory1 = sp1.GetRequiredService<IZeroMqTwoWayFactory>();
        IZeroMqTwoWayFactory factory2 = sp2.GetRequiredService<IZeroMqTwoWayFactory>();
        Assert.NotSame(factory1, factory2);

        IZeroMqTwoWayProvider provider1 = sp1.GetRequiredService<IZeroMqTwoWayProvider>();
        IZeroMqTwoWayProvider provider2 = sp2.GetRequiredService<IZeroMqTwoWayProvider>();
        Assert.NotSame(provider1, provider2);

        Assert.Null(factory1.TryGet(EUrlConfiguration.TrackerServiceUrl));
        Assert.Null(factory2.TryGet(EUrlConfiguration.TrackerServiceUrl));

        var wakeup1 = Assert.IsType<ZeroMqTwoWayWakeupService>(
            Assert.Single(sp1.GetServices<IHostedService>(), static h => h is ZeroMqTwoWayWakeupService));
        var wakeup2 = Assert.IsType<ZeroMqTwoWayWakeupService>(
            Assert.Single(sp2.GetServices<IHostedService>(), static h => h is ZeroMqTwoWayWakeupService));

        await wakeup1.StartAsync(CancellationToken.None);
        await wakeup2.StartAsync(CancellationToken.None);
        await wakeup1.StopAsync(CancellationToken.None);
        await wakeup2.StopAsync(CancellationToken.None);

        ZeroMqTwoWayProvider concrete1 = Assert.IsType<ZeroMqTwoWayProvider>(provider1);
        var (rebuilt, rebuildError) = await concrete1.BuildFactoryAsync(CancellationToken.None);
        Assert.True(rebuilt, rebuildError);
        await concrete1.DestroyInternalAsync();
    }

    [Fact]
    public async Task CassandraProviderRegistration_RegistryCreateFactoryWrapper_PreservesScyllaDbType()
    {
        var services = new ServiceCollection();
        services.AddNpOnData().AddCassandra();

        await using var sp = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        INpOnDbFactoryRegistry registry = sp.GetRequiredService<INpOnDbFactoryRegistry>();
        var scyllaOption = new CassandraConnectOption();
        scyllaOption.SetConnectionString("127.0.0.1");
        scyllaOption.SetKeyspace("npon_account");

        var cassandraOption = new CassandraConnectOption();
        cassandraOption.SetConnectionString("127.0.0.1");
        cassandraOption.SetKeyspace("npon_account");

        IDbFactoryWrapper scyllaFactory = registry.CreateFactoryWrapper(
            EDb.ScyllaDb,
            scyllaOption,
            connectionNumber: 1,
            isUseCaching: false);
        IDbFactoryWrapper cassandraFactory = registry.CreateFactoryWrapper(
            EDb.Cassandra,
            cassandraOption,
            connectionNumber: 1,
            isUseCaching: false);

        try
        {
            Assert.Equal(EDb.ScyllaDb, scyllaFactory.GetDbType());
            Assert.Equal(EDb.Cassandra, cassandraFactory.GetDbType());
        }
        finally
        {
            if (scyllaFactory is IAsyncDisposable scyllaDisposable)
                await scyllaDisposable.DisposeAsync();
            if (cassandraFactory is IAsyncDisposable cassandraDisposable)
                await cassandraDisposable.DisposeAsync();
        }
    }

    [ServiceContract]
    public interface IExplicitUrlProbeGrpcClient
    {
        [OperationContract]
        Task<CommonResponse<bool>> Ping();
    }

    [ProtoContract]
    public sealed record RegressionAbsQuery : CommonAbsQuery
    {
        [ProtoMember(1)] public override bool Status { get; set; }
        [ProtoMember(2)] public override EErrorCode? ErrorCode { get; set; }
        [ProtoMember(3)] public override string? Object { get; set; }
        [ProtoMember(4)] public override DateTime QueryUtcTime { get; init; }
        [ProtoMember(5)] public string? CorrelationTag { get; set; }
    }

    private sealed class SamplePingTrigger() : BaseZeroMqTwoWayTrigger<string, string>("regression.ping")
    {
        protected override Task<string> ProcessLogicAsync(string request) => Task.FromResult(request);
    }

    private sealed class SampleZeroMqHandler() : BaseZeroMqTwoWayHandler<string, string>(new SamplePingTrigger());

    private sealed class EmptyActionDescriptorCollectionProvider : IActionDescriptorCollectionProvider
    {
        public ActionDescriptorCollection ActionDescriptors { get; } = new(Array.Empty<ActionDescriptor>(), 1);
    }

    private sealed class StubSessionClient : IAuthenticationSessionClient
    {
        public Task<AuthenticatedUserInfo?> GetLogonInfoBySessionIdAsync(string sessionId, CancellationToken cancellationToken = default)
            => Task.FromResult<AuthenticatedUserInfo?>(null);

        public Task<bool> CheckLogonPermissionExceptionControllersAsync(string accountId, string controllerCode, bool isHasBasePermission, CancellationToken cancellationToken = default)
            => Task.FromResult(isHasBasePermission);
    }

    private sealed class StubPermissionSyncClient : IPermissionControllerSyncClient
    {
        public Task<PermissionSyncResult> SyncPermissionWithControllerAsync(IReadOnlyList<ControllerPermissionDescriptor> items, CancellationToken cancellationToken = default)
            => Task.FromResult(new PermissionSyncResult(true, []));

        public Task<PermissionSyncResult> ClearOldControllersVersionAsync(string hostCode, string versionId, CancellationToken cancellationToken = default)
            => Task.FromResult(new PermissionSyncResult(true, []));
    }

    private sealed class StubAuthenticationService : IAuthenticationService
    {
        public Task<CommonResponse<AccountLoginRModel>> Signup(AccountSignupCommand command) => throw new NotImplementedException();
        public Task<CommonResponse<bool>> ChangeAccountStatus(AccountSetStatusCommand command) => throw new NotImplementedException();
        public Task<CommonResponse<bool>> ChangeAccountPassword(AccountChangePasswordCommand command) => throw new NotImplementedException();
        public Task<CommonResponse<AccountLoginRModel>> Login(AccountLoginQuery query) => throw new NotImplementedException();
        public Task<CommonResponse<AccountLoginRModel>> RefreshToken(AccountRefreshTokenQuery query) => throw new NotImplementedException();
        public Task<CommonResponse<AccountLoginRModel>> GetLogonTokenBySessionId(AccountGetLogonInfoBySessionIdQuery query) => throw new NotImplementedException();
        public Task<CommonResponse<bool>> IsValidLogonPermissionExceptionControllers(AccountPermissionExceptionCachingCheckValidQuery query) => throw new NotImplementedException();
        public Task<CommonResponse<string>> LogOut(AccountLogoutQuery query) => throw new NotImplementedException();
        public Task<CommonResponse> SaveLogin(AccountSaveLoginEvent @event) => throw new NotImplementedException();
        public Task<CommonResponse> SaveLogout(AccountSaveLogoutEvent @event) => throw new NotImplementedException();
    }
}
