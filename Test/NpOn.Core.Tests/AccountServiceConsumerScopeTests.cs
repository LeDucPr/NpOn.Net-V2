using System.Collections.Concurrent;
using System.Reflection;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums.MarkerAttributes;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.NpOn.KafkaExtCm.Topics;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;
using Confluent.Kafka;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Events;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries;
using MicroServices.Account.Contracts.NpOn.AccountServiceReadModel.ReadModels;
using MicroServices.Account.Definitions.NpOn.AccountEnum;
using MicroServices.Account.Service.NpOn.AccountService.KafkaConsumers;
using MicroServices.Account.Service.NpOn.AccountService.RabbitMqConsumers;
using MicroServices.Account.Service.NpOn.IAccountService;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RabbitMQ.Client;

namespace NpOn.Core.Tests;

public class AccountServiceConsumerScopeTests
{
    [Fact]
    public void AccountConsumers_RegisteredAsSingletonWithScopedAuthService_PassValidateScopesAndValidateOnBuild()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<IRabbitMqConnection>(new DummyRabbitConnection());
        services.AddScoped<ScopedDependencyMarker>();
        services.AddTransient<IAuthenticationService, ScopeTrackingAuthenticationService>();
        services.AddSingleton(new TrackerState());
        services.AddSingleton<AccountSaveLoginRabbitMqConsumer>();
        services.AddSingleton<AccountSaveLogoutRabbitMqConsumer>();

        using var sp = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        var loginConsumer = sp.GetRequiredService<AccountSaveLoginRabbitMqConsumer>();
        var logoutConsumer = sp.GetRequiredService<AccountSaveLogoutRabbitMqConsumer>();
        Assert.NotNull(loginConsumer);
        Assert.NotNull(logoutConsumer);
    }

    [Fact]
    public async Task AccountSaveLoginAndLogoutConsumers_CreateFreshAsyncScopePerMessage_AndThrowOnFailResponse()
    {
        var tracker = new TrackerState();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<IRabbitMqConnection>(new DummyRabbitConnection());
        services.AddSingleton(tracker);
        services.AddScoped<ScopedDependencyMarker>();
        services.AddTransient<IAuthenticationService, ScopeTrackingAuthenticationService>();
        services.AddSingleton<TestableSaveLoginConsumer>();
        services.AddSingleton<TestableSaveLogoutConsumer>();

        await using var sp = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        var loginConsumer = sp.GetRequiredService<TestableSaveLoginConsumer>();
        var logoutConsumer = sp.GetRequiredService<TestableSaveLogoutConsumer>();

        await loginConsumer.InvokeAsync(CreateLoginEvent());
        await loginConsumer.InvokeAsync(CreateLoginEvent());

        await logoutConsumer.InvokeAsync(CreateLogoutEvent());
        await logoutConsumer.InvokeAsync(CreateLogoutEvent());

        Assert.Equal(4, tracker.SeenScopeIds.Distinct().Count());
        Assert.Equal(4, tracker.DisposedScopeIds.Distinct().Count());
        Assert.Equal(2, tracker.SaveLoginCalls);
        Assert.Equal(2, tracker.SaveLogoutCalls);

        // Failure envelope (Status = false) must throw so RabbitMqConsumer triggers retry / DLQ instead of silent ACK.
        tracker.ShouldFail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            loginConsumer.InvokeAsync(CreateLoginEvent()));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            logoutConsumer.InvokeAsync(CreateLogoutEvent()));
    }

    [Fact]
    public async Task AccountSaveLoginKafkaConsumer_RegisteredAsSingletonWithScopedAuthService_CreatesFreshAsyncScopePerMessage()
    {
        if (string.IsNullOrWhiteSpace(EApplicationConfiguration.KafkaTopicName.GetAppSettingConfig()))
        {
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["KafkaTopicName"] = "account-save-login-scope-test"
                })
                .Build()
                .InitConfigs(typeof(EApplicationConfiguration));
        }

        var tracker = new TrackerState();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<IKafkaTopic>(new DummyKafkaTopic());
        services.AddSingleton(tracker);
        services.AddScoped<ScopedDependencyMarker>();
        services.AddTransient<IAuthenticationService, ScopeTrackingAuthenticationService>();
        services.AddSingleton<TestableSaveLoginKafkaConsumer>();

        await using var sp = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        var kafkaConsumer = sp.GetRequiredService<TestableSaveLoginKafkaConsumer>();
        await kafkaConsumer.InvokeAsync(CreateLoginEvent());
        await kafkaConsumer.InvokeAsync(CreateLoginEvent());

        Assert.Equal(2, tracker.SeenScopeIds.Distinct().Count());
        Assert.Equal(2, tracker.DisposedScopeIds.Distinct().Count());
        Assert.Equal(2, tracker.SaveLoginCalls);

        tracker.ShouldFail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            kafkaConsumer.InvokeAsync(CreateLoginEvent()));
    }

    [AppConfig]
    private enum EIsolatedConfigProbe
    {
        [System.ComponentModel.DataAnnotations.Display(Name = "Probe:Present")]
        PresentKey = 1,
        [System.ComponentModel.DataAnnotations.Display(Name = "Probe:Omitted")]
        OmittedKey = 2
    }

    [Fact]
    public void ApplicationConfigMode_OmittedKeysReturnNull_InitDoesNotClobber_ReloadOverwritesAndClears()
    {
        // 1. Omitted key must return null (never ""), while present key is populated
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Probe:Present"] = "initial-value"
            })
            .Build()
            .InitConfigs(typeof(EIsolatedConfigProbe));

        Assert.Equal("initial-value", EIsolatedConfigProbe.PresentKey.GetAppSettingConfig());
        Assert.Null(EIsolatedConfigProbe.OmittedKey.GetAppSettingConfig());

        // 2. Subsequent InitConfigs with different values must NOT clobber already-initialized PresentKey
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Probe:Present"] = "should-not-overwrite",
                ["Probe:Omitted"] = "late-fill"
            })
            .Build()
            .InitConfigs(typeof(EIsolatedConfigProbe));

        Assert.Equal("initial-value", EIsolatedConfigProbe.PresentKey.GetAppSettingConfig());
        Assert.Equal("late-fill", EIsolatedConfigProbe.OmittedKey.GetAppSettingConfig());

        // 3. ReloadConfigs overwrites existing values AND removes keys omitted/empty in the new configuration
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Probe:Present"] = "reloaded-value"
            })
            .Build()
            .ReloadConfigs(typeof(EIsolatedConfigProbe));

        Assert.Equal("reloaded-value", EIsolatedConfigProbe.PresentKey.GetAppSettingConfig());
        Assert.Null(EIsolatedConfigProbe.OmittedKey.GetAppSettingConfig());
    }

    private static AccountSaveLoginEvent CreateLoginEvent() => new()
    {
        AccountId = Guid.NewGuid(),
        UserName = "testuser",
        Password = "hashed-password",
        AuthType = EAuthentication.WebApp,
        LoginType = ELoginType.Default,
        SessionId = Guid.NewGuid().ToString("N")
    };

    private static AccountSaveLogoutEvent CreateLogoutEvent() => new()
    {
        AccountId = Guid.NewGuid(),
        UserName = "testuser",
        Password = "hashed-password",
        AuthType = EAuthentication.WebApp,
        LoginType = ELoginType.Default,
        SessionId = Guid.NewGuid().ToString("N")
    };

    private sealed class TrackerState
    {
        public ConcurrentBag<Guid> SeenScopeIds { get; } = [];
        public ConcurrentBag<Guid> DisposedScopeIds { get; } = [];
        public int SaveLoginCalls;
        public int SaveLogoutCalls;
        public bool ShouldFail { get; set; }
    }

    private sealed class ScopedDependencyMarker(TrackerState tracker) : IAsyncDisposable
    {
        public Guid ScopeId { get; } = Guid.NewGuid();

        public ValueTask DisposeAsync()
        {
            tracker.DisposedScopeIds.Add(ScopeId);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class ScopeTrackingAuthenticationService(
        ScopedDependencyMarker scopeMarker,
        TrackerState tracker) : IAuthenticationService
    {
        public Task<CommonResponse> SaveLogin(AccountSaveLoginEvent @event)
        {
            tracker.SeenScopeIds.Add(scopeMarker.ScopeId);
            Interlocked.Increment(ref tracker.SaveLoginCalls);
            var response = new CommonResponse();
            if (tracker.ShouldFail)
                response.SetFail("Simulated SaveLogin DB failure");
            else
                response.SetSuccess();
            return Task.FromResult(response);
        }

        public Task<CommonResponse> SaveLogout(AccountSaveLogoutEvent @event)
        {
            tracker.SeenScopeIds.Add(scopeMarker.ScopeId);
            Interlocked.Increment(ref tracker.SaveLogoutCalls);
            var response = new CommonResponse();
            if (tracker.ShouldFail)
                response.SetFail("Simulated SaveLogout DB failure");
            else
                response.SetSuccess();
            return Task.FromResult(response);
        }

        public Task<CommonResponse<AccountLoginRModel>> Signup(AccountSignupCommand command) => throw new NotImplementedException();
        public Task<CommonResponse<bool>> ChangeAccountStatus(AccountSetStatusCommand command) => throw new NotImplementedException();
        public Task<CommonResponse<bool>> ChangeAccountPassword(AccountChangePasswordCommand command) => throw new NotImplementedException();
        public Task<CommonResponse<AccountLoginRModel>> Login(AccountLoginQuery query) => throw new NotImplementedException();
        public Task<CommonResponse<AccountLoginRModel>> RefreshToken(AccountRefreshTokenQuery query) => throw new NotImplementedException();
        public Task<CommonResponse<AccountLoginRModel>> GetLogonTokenBySessionId(AccountGetLogonInfoBySessionIdQuery query) => throw new NotImplementedException();
        public Task<CommonResponse<bool>> IsValidLogonPermissionExceptionControllers(AccountPermissionExceptionCachingCheckValidQuery query) => throw new NotImplementedException();
        public Task<CommonResponse<string>> LogOut(AccountLogoutQuery query) => throw new NotImplementedException();
    }

    private sealed class TestableSaveLoginConsumer(
        IServiceScopeFactory scopeFactory,
        IRabbitMqConnection rabbitMqConnection,
        ILogger<AccountSaveLoginRabbitMqConsumer> logger)
        : AccountSaveLoginRabbitMqConsumer(scopeFactory, rabbitMqConnection, logger)
    {
        public Task InvokeAsync(AccountSaveLoginEvent evt) => Handler!(evt);
    }

    private sealed class TestableSaveLogoutConsumer(
        IServiceScopeFactory scopeFactory,
        IRabbitMqConnection rabbitMqConnection,
        ILogger<AccountSaveLogoutRabbitMqConsumer> logger)
        : AccountSaveLogoutRabbitMqConsumer(scopeFactory, rabbitMqConnection, logger)
    {
        public Task InvokeAsync(AccountSaveLogoutEvent evt) => Handler!(evt);
    }

    private sealed class TestableSaveLoginKafkaConsumer(
        IServiceScopeFactory scopeFactory,
        IKafkaTopic kafkaTopic,
        ILogger<AccountSaveLoginKafkaConsumer> logger)
        : AccountSaveLoginKafkaConsumer(scopeFactory, kafkaTopic, logger)
    {
        public Task InvokeAsync(AccountSaveLoginEvent evt) => Handler!(evt);
    }

    private sealed class DummyKafkaTopic : IKafkaTopic
    {
        public string GetTopicName() => "account-save-login-scope-test";
        public ClientConfig GetKafkaConfig() => new ConsumerConfig { BootstrapServers = "127.0.0.1:59995", GroupId = "scope-test-group" };
    }

    private sealed class DummyRabbitConnection : IRabbitMqConnection
    {
        private readonly IChannel _channel = DispatchProxy.Create<IChannel, DummyChannelProxy>();
        public IChannel Channel => _channel;
        public string RoutingKey => "test.rk";
        public string ExchangeName => "test.ex";
        public bool IsConnected => true;
        public event Func<Task>? ReconnectedAsync { add { } remove { } }

        public Task<string> AddDefaultQueue(string exchangeName, string queueName,
            bool isCreateNewExchangeWhenExisted = false, bool isCreateNewQueueWhenExisted = false,
            string? topicRoutingKey = null, ERabbitMqExchangeType exchangeType = ERabbitMqExchangeType.Direct)
            => Task.FromResult($"{exchangeName}.{queueName}");

        public Task AddQueue(RabbitMqQueueProperty property, bool isCreateNewExchangeWhenExisted = false,
            bool isCreateNewQueueWhenExisted = false) => Task.CompletedTask;
    }

    public class DummyChannelProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod == null) return null;
            if (targetMethod.Name == "get_IsOpen") return true;
            if (targetMethod.ReturnType == typeof(Task)) return Task.CompletedTask;
            if (targetMethod.ReturnType == typeof(ValueTask)) return ValueTask.CompletedTask;
            return targetMethod.ReturnType.IsValueType ? Activator.CreateInstance(targetMethod.ReturnType) : null;
        }
    }
}
