using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Receivers;
using Microsoft.Extensions.Logging;

namespace Common.Extensions.NpOn.Saga;

public sealed class SagaInboxDeferredException : Exception, IHasErrorCode
{
    public EErrorCode ErrorCode => EErrorCode.InboxCausalityGapDeadLetter;

    public SagaInboxDeferredException(string message) : base(message)
    {
        Data["ErrorCode"] = EErrorCode.InboxCausalityGapDeadLetter;
    }
}

/// <summary>
/// Wraps consumer message processing with persistent <see cref="IPostgresSagaInboxStore"/> causality
/// and idempotency guards, reading ambient <see cref="RabbitMqDeliveryContext.Current"/> headers when present.
/// </summary>
public sealed class SagaInboxConsumerDecorator<TEvent>(
    IPostgresSagaInboxStore inboxStore,
    Func<TEvent, RabbitMqDeliveryMetadata?, SagaInboxEnvelope> envelopeFactory,
    ILogger? logger = null)
{
    private readonly IPostgresSagaInboxStore _inboxStore = inboxStore ?? throw new ArgumentNullException(nameof(inboxStore));
    private readonly Func<TEvent, RabbitMqDeliveryMetadata?, SagaInboxEnvelope> _envelopeFactory =
        envelopeFactory ?? throw new ArgumentNullException(nameof(envelopeFactory));

    public async Task<SagaInboxProcessOutcome> HandleAsync(
        TEvent @event,
        Func<TEvent, CancellationToken, Task> innerHandler,
        int? maxRetries = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(@event);
        ArgumentNullException.ThrowIfNull(innerHandler);

        var delivery = RabbitMqDeliveryContext.Current;
        var envelope = _envelopeFactory(@event, delivery);

        if (string.IsNullOrWhiteSpace(envelope.PayloadJson) || envelope.PayloadJson == "{}")
        {
            envelope = envelope with { PayloadJson = JsonMode.ToJson(@event) };
        }

        var outcome = await _inboxStore.ProcessAsync(
            envelope,
            ct => innerHandler(@event, ct),
            maxRetries: maxRetries,
            allowQuarantinedGapFill: false,
            ct: cancellationToken).ConfigureAwait(false);

        switch (outcome.Result)
        {
            case ESagaInboxProcessingResult.Applied:
            case ESagaInboxProcessingResult.DuplicateDropped:
                return outcome;

            case ESagaInboxProcessingResult.DeferredOutOfOrder:
                throw new SagaInboxDeferredException(
                    outcome.Reason ?? $"Deferred out-of-order message {envelope.MessageId} for {envelope.EntityType}/{envelope.EntityKey}.");

            case ESagaInboxProcessingResult.DeadLetter:
                logger?.LogWarning(
                    "Inbox quarantined/dead-lettered message {MessageId} for {EntityType}/{EntityKey} (ErrorCode={ErrorCode}, DlqId={DlqId}).",
                    envelope.MessageId, envelope.EntityType, envelope.EntityKey, outcome.ErrorCode, outcome.DlqId);
                return outcome;

            case ESagaInboxProcessingResult.ConflictRejected:
                logger?.LogWarning(
                    "Inbox rejected conflicting message {MessageId} for {EntityType}/{EntityKey} (ErrorCode={ErrorCode}): {Reason}",
                    envelope.MessageId, envelope.EntityType, envelope.EntityKey, outcome.ErrorCode, outcome.Reason);
                return outcome;

            default:
                return outcome;
        }
    }
}
