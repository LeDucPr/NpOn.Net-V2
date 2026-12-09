using Common.Infrastructures.NpOn.KafkaExtCm.Receivers;
using Common.Infrastructures.NpOn.KafkaExtCm.Topics;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Events;
using MicroServices.Account.Service.NpOn.IAccountService;

namespace MicroServices.Account.Service.NpOn.AccountService.KafkaConsumers;

public class AccountSaveLoginKafkaConsumer(
    IServiceScopeFactory scopeFactory,
    IKafkaTopic kafkaTopic,
    ILogger<AccountSaveLoginKafkaConsumer> logger,
    bool autoAck = true
) : KafkaConsumer<AccountSaveLoginEvent>(kafkaTopic, logger, autoAck)
{
    public override void AddHandler()
    {
        Handler = async (message) =>
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var authenticationService = scope.ServiceProvider.GetRequiredService<IAuthenticationService>();
            var response = await authenticationService.SaveLogin(message).ConfigureAwait(false);
            if (!response.Status)
            {
                throw new InvalidOperationException(
                    $"AccountSaveLoginKafkaConsumer failed: {string.Join("; ", response.ErrorMessages ?? [])}");
            }
        };
    }
}