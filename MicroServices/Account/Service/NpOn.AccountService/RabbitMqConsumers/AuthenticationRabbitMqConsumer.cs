using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.Saga;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Receivers;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Events;
using MicroServices.Account.Service.NpOn.IAccountService;

namespace MicroServices.Account.Service.NpOn.AccountService.RabbitMqConsumers;

public class AccountSaveLoginRabbitMqConsumer(
    IServiceScopeFactory scopeFactory,
    IRabbitMqConnection rabbitMqConnection,
    ILogger<AccountSaveLoginRabbitMqConsumer> logger //, bool autoAck = true
) : RabbitMqConsumer<AccountSaveLoginEvent>(rabbitMqConnection, logger, exchangeType: ERabbitMqExchangeType.Direct)
{
    public override void AddHandler()
    {
        Handler = async (message) =>
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var authenticationService = scope.ServiceProvider.GetRequiredService<IAuthenticationService>();
            var inboxStore = scope.ServiceProvider.GetService<IPostgresSagaInboxStore>();

            if (inboxStore == null)
            {
                var response = await authenticationService.SaveLogin(message).ConfigureAwait(false);
                if (!response.Status)
                {
                    throw new InvalidOperationException(
                        $"AccountSaveLoginRabbitMqConsumer failed: {string.Join("; ", response.ErrorMessages ?? [])}");
                }
                return;
            }

            var decorator = new SagaInboxConsumerDecorator<AccountSaveLoginEvent>(
                inboxStore,
                static (evt, delivery) => new SagaInboxEnvelope(
                    EntityType: delivery?.TryGetHeaderString("x-entity-type") ?? "acc_srv_account_login",
                    EntityKey: delivery?.TryGetHeaderString("x-entity-key") ?? evt.SessionId,
                    MessageId: delivery?.MessageId ?? evt.SessionId,
                    PreVersion: delivery?.TryGetHeaderInt64("x-pre-version") ?? 0L,
                    PostVersion: delivery?.TryGetHeaderInt64("x-post-version") ?? 1L,
                    PayloadJson: JsonMode.ToJson(evt)),
                logger);

            await decorator.HandleAsync(
                message,
                async (evt, _) =>
                {
                    var response = await authenticationService.SaveLogin(evt).ConfigureAwait(false);
                    if (!response.Status)
                    {
                        throw new InvalidOperationException(
                            $"AccountSaveLoginRabbitMqConsumer failed: {string.Join("; ", response.ErrorMessages ?? [])}");
                    }
                }).ConfigureAwait(false);
        };
    }
}

public class AccountSaveLogoutRabbitMqConsumer(
    IServiceScopeFactory scopeFactory,
    IRabbitMqConnection rabbitMqConnection,
    ILogger<AccountSaveLogoutRabbitMqConsumer> logger
) : RabbitMqConsumer<AccountSaveLogoutEvent>(rabbitMqConnection, logger)
{
    public override void AddHandler()
    {
        Handler = async (message) =>
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var authenticationService = scope.ServiceProvider.GetRequiredService<IAuthenticationService>();
            var inboxStore = scope.ServiceProvider.GetService<IPostgresSagaInboxStore>();

            if (inboxStore == null)
            {
                var response = await authenticationService.SaveLogout(message).ConfigureAwait(false);
                if (!response.Status)
                {
                    throw new InvalidOperationException(
                        $"AccountSaveLogoutRabbitMqConsumer failed: {string.Join("; ", response.ErrorMessages ?? [])}");
                }
                return;
            }

            var decorator = new SagaInboxConsumerDecorator<AccountSaveLogoutEvent>(
                inboxStore,
                static (evt, delivery) => new SagaInboxEnvelope(
                    EntityType: delivery?.TryGetHeaderString("x-entity-type") ?? "acc_srv_account_login",
                    EntityKey: delivery?.TryGetHeaderString("x-entity-key") ?? evt.SessionId,
                    MessageId: delivery?.MessageId ?? $"{evt.SessionId}:logout",
                    PreVersion: delivery?.TryGetHeaderInt64("x-pre-version") ?? 1L,
                    PostVersion: delivery?.TryGetHeaderInt64("x-post-version") ?? 2L,
                    PayloadJson: JsonMode.ToJson(evt)),
                logger);

            await decorator.HandleAsync(
                message,
                async (evt, _) =>
                {
                    var response = await authenticationService.SaveLogout(evt).ConfigureAwait(false);
                    if (!response.Status)
                    {
                        throw new InvalidOperationException(
                            $"AccountSaveLogoutRabbitMqConsumer failed: {string.Join("; ", response.ErrorMessages ?? [])}");
                    }
                }).ConfigureAwait(false);
        };
    }
}
