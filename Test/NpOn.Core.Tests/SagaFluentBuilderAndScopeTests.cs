using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.Saga;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands;
using MicroServices.Account.Contracts.NpOn.AccountServiceDomain.Domains;
using MicroServices.Account.Definitions.NpOn.AccountEnum;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NpgsqlTypes;
using Xunit;

namespace NpOn.Core.Tests;

public sealed class SagaFluentBuilderAndScopeTests
{
    private sealed class DummyMaskPlugin : ISagaFieldPlugin
    {
        public string PluginName => "Dummy";
        public bool CanHandle(SagaColumnDescriptor column) => false;
        public object? Transform(SagaColumnDescriptor column, object? rawValue) => rawValue;
    }

    [Fact]
    public void AddNpOnSaga_FullFluentChain_ShouldPassValidateScopesAndValidateOnBuild()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);

        services.AddNpOnSaga(opt => opt.DefaultMaxOccRetries = 3)
            .WithPostgreSqlOutbox()
            .WithPostgreSqlInbox(opt => opt.MaxRetryBeforeDeadLetter = 3)
            .WithResilientRabbitMq(opt => opt.TeardownTimeoutMs = 500)
            .WithSagaOutboxRelay(opt => opt.Enabled = false)
            .WithDeltaAudit(opt => opt.FlushIntervalMs = 50)
            .WithClickHouseAuditArchival(opt => opt.FailOpen = true)
            .WithFieldPlugin<DummyMaskPlugin>();

        using var sp = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        Assert.NotNull(sp.GetRequiredService<ISagaRuntimeAccessor>());
        Assert.NotNull(sp.GetRequiredService<ISagaRuntimeContext>());
        Assert.NotNull(sp.GetRequiredService<SagaAuditChannel>());
        Assert.NotNull(sp.GetRequiredService<SagaOutboxRelayWorker>());
        Assert.NotNull(sp.GetRequiredService<SagaAuditFlushWorker>());
        Assert.NotNull(sp.GetRequiredService<IPostgresSagaInboxStore>());
    }

    [Fact]
    public async Task SagaRuntimeAccessor_BeginScope_ShouldIsolateConcurrentAsyncContexts()
    {
        var accessor = new SagaRuntimeAccessor();
        using var ch1 = new SagaAuditChannel(100);
        using var ch2 = new SagaAuditChannel(100);
        var ctx1 = new SagaRuntimeContext(auditChannel: ch1);
        var ctx2 = new SagaRuntimeContext(auditChannel: ch2);

        var t1 = Task.Run(async () =>
        {
            using (accessor.BeginScope(ctx1))
            {
                await Task.Delay(25);
                Assert.Same(ch1, accessor.Current.AuditChannel);
            }
        });

        var t2 = Task.Run(async () =>
        {
            using (accessor.BeginScope(ctx2))
            {
                await Task.Delay(25);
                Assert.Same(ch2, accessor.Current.AuditChannel);
            }
        });

        await Task.WhenAll(t1, t2);
        Assert.NotSame(ch1, accessor.Current.AuditChannel);
        Assert.NotSame(ch2, accessor.Current.AuditChannel);
    }

    [Fact]
    public void BuildAdvisoryLockCommand_ShouldUse64BitHashInsteadOf32BitHashtext()
    {
        var cmd = Assert.IsAssignableFrom<INpOnDbCommand>(
            SagaOptimisticConcurrencyExecutor.BuildAdvisoryLockCommand("acc_srv_account:123"));
        Assert.Contains("pg_advisory_xact_lock", cmd.CommandText, StringComparison.Ordinal);
        Assert.DoesNotContain("hashtext", cmd.CommandText, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(cmd.Parameters);
        Assert.Single(cmd.Parameters!);
        Assert.IsType<long>(cmd.Parameters![0].ParamValue);
        Assert.Equal(SagaKeyHasher.Hash64("acc_srv_account:123".AsSpan()), (long)cmd.Parameters[0].ParamValue!);
    }

    [Fact]
    public void SagaAuditChannel_Complete_ShouldMarkIsCompletedTrue()
    {
        using var channel = new SagaAuditChannel(10);
        Assert.False(channel.IsCompleted);
        channel.Complete();
        Assert.True(channel.IsCompleted);
        Assert.False(channel.TryWrite(new SagaAuditBatch([])));
    }

    [Fact]
    public void EErrorCode_And_SagaOutboxEnums_ShouldMatchBlueprintContractWithout503Collision()
    {
        Assert.Equal(409, (int)EErrorCode.ConcurrencyConflict);
        Assert.Equal(516, (int)EErrorCode.BrokerUnavailable);
        Assert.Equal((int)EErrorCode.GrpcUnavailable, (int)EErrorCode.BrokerUnavailable);
        Assert.NotEqual((int)EErrorCode.NotExistExceptions, (int)EErrorCode.BrokerUnavailable);
        Assert.Equal(531, (int)EErrorCode.OutboxStaleClaimRecovered);
        Assert.Equal(532, (int)EErrorCode.OutboxRelayMaxRetriesExceeded);
        Assert.Equal(533, (int)EErrorCode.ReconciliationDivergence);
        Assert.Equal(534, (int)EErrorCode.AuditSinkPartialFailure);
        Assert.Equal(535, (int)EErrorCode.InboxCausalityGapDeadLetter);
        Assert.Equal(536, (int)EErrorCode.OutboxRelayTransientFailure);

        EErrorCode[] sagaCodes =
        [
            EErrorCode.ConcurrencyConflict,
            EErrorCode.BrokerUnavailable,
            EErrorCode.OutboxStaleClaimRecovered,
            EErrorCode.OutboxRelayMaxRetriesExceeded,
            EErrorCode.ReconciliationDivergence,
            EErrorCode.AuditSinkPartialFailure,
            EErrorCode.InboxCausalityGapDeadLetter,
            EErrorCode.OutboxRelayTransientFailure
        ];

        foreach (var code in sagaCodes)
        {
            Assert.False(string.IsNullOrWhiteSpace(code.GetDisplayName()), $"Missing DisplayName on {code}");
        }

        Assert.Equal("NEW", ESagaOutboxStatus.New.ToDbStatus());
        Assert.Equal("PROCESSING", ESagaOutboxStatus.Processing.ToDbStatus());
        Assert.Equal("PUBLISHED", ESagaOutboxStatus.Published.ToDbStatus());
        Assert.Equal("FAILED", ESagaOutboxStatus.Failed.ToDbStatus());
        Assert.Equal("PENDING_DLQ", ESagaOutboxStatus.PendingDlq.ToDbStatus());
        Assert.Equal("DEAD_LETTER", ESagaOutboxStatus.DeadLetter.ToDbStatus());

        Assert.Equal("UNRESOLVED", ESagaDeadLetterStatus.Unresolved.ToDbStatus());
        Assert.Equal("RESOLVED", ESagaDeadLetterStatus.Resolved.ToDbStatus());
        Assert.Equal("REPLAYED", ESagaDeadLetterStatus.Replayed.ToDbStatus());
        Assert.Equal("IGNORED", ESagaDeadLetterStatus.Ignored.ToDbStatus());
    }

    [Fact]
    public void AccountDomains_ShouldHaveSagaMetadataMaskIgnoreAndUuidV7SignupId()
    {
        var accMeta = CompiledSagaMetadata.Resolve<Account>();
        Assert.True(accMeta.IsSagaEnabled);
        Assert.False(accMeta.AutoOcc);
        Assert.False(accMeta.HasVersionMember);
        Assert.True(accMeta.ColumnsByName["password"].IsIgnored);
        Assert.Equal(ESagaMaskMode.KeepLast4, accMeta.ColumnsByName["phone_number"].MaskMode);

        var loginMeta = CompiledSagaMetadata.Resolve<AccountLogin>();
        Assert.True(loginMeta.IsSagaEnabled);
        Assert.False(loginMeta.AutoOcc);
        Assert.True(loginMeta.ColumnsByName["password"].IsIgnored);
        Assert.True(loginMeta.ColumnsByName["token"].IsIgnored);
        Assert.True(loginMeta.ColumnsByName["refresh_token"].IsIgnored);
        Assert.Equal(ESagaMaskMode.KeepLast4, loginMeta.ColumnsByName["phone_number"].MaskMode);

        var signupAcc = new Account(new AccountSignupCommand
        {
            UserName = "m2user",
            Password = "secret",
            FullName = "M2 User",
            PhoneNumber = "0901234567",
            Email = "m2user@example.com",
            ClientId = "m2-client",
            AuthType = EAuthentication.WebApp
        });
        Assert.NotEqual(Guid.Empty, signupAcc.Id);
        Assert.Equal(7, signupAcc.Id.Version);
    }

    [Theory]
    [InlineData(true, "custom_ch_audit")]
    [InlineData(false, "analytics.custom_ch_audit")]
    public void WithClickHouseAuditArchival_ShouldPropagateAuditTableNameAndFailOpen_InBothRegistrationOrders(
        bool deltaAuditFirst,
        string customTableName)
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);

        var builder = services.AddNpOnSaga();
        if (deltaAuditFirst)
        {
            builder
                .WithDeltaAudit(opt => opt.FlushIntervalMs = 25)
                .WithClickHouseAuditArchival(opt =>
                {
                    opt.FailOpen = false;
                    opt.AuditTableName = customTableName;
                });
        }
        else
        {
            builder
                .WithClickHouseAuditArchival(opt =>
                {
                    opt.FailOpen = false;
                    opt.AuditTableName = customTableName;
                })
                .WithDeltaAudit(opt => opt.FlushIntervalMs = 25);
        }

        using var sp = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        var flushOptions = sp.GetRequiredService<SagaAuditFlushOptions>();
        Assert.True(flushOptions.EnableClickHouseArchival);
        Assert.False(flushOptions.ClickHouseFailOpen);
        Assert.Equal(customTableName, flushOptions.ClickHouseAuditTableName);
        Assert.Equal("public.saga_entity_audit", flushOptions.AuditTableName);
        Assert.Equal(25, flushOptions.FlushIntervalMs);
        Assert.NotNull(sp.GetRequiredService<SagaAuditFlushWorker>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("saga_entity_audit; DROP TABLE system_log--")]
    [InlineData("db.schema.table")]
    public void WithClickHouseAuditArchival_InvalidAuditTableName_ShouldThrowArgumentException(string invalidTableName)
    {
        var services = new ServiceCollection();
        var builder = services.AddNpOnSaga();
        Assert.Throws<ArgumentException>(() =>
            builder.WithClickHouseAuditArchival(opt => opt.AuditTableName = invalidTableName));
    }
}
