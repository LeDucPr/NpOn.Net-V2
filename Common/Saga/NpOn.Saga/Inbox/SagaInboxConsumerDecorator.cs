using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonMode;
using Microsoft.Extensions.Logging;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// Exception thrown by <see cref="SagaInboxConsumerDecorator{TEvent}"/> when an incoming message
/// arrives ahead of its causal predecessor and should be deferred/retried by the broker.
/// </summary>
public sealed class SagaInboxDeferredException : Exception, IHasErrorCode
{
    public EErrorCode ErrorCode => EErrorCode.InboxCausalityGapDeadLetter;

    public SagaInboxDeferredException(string message) : base(message)
    {
        Data["ErrorCode"] = EErrorCode.InboxCausalityGapDeadLetter;
    }
}

/// <summary>
/// Wraps consumer message processing with persistent <see cref="ISagaInboxStore"/> causality
/// and idempotency guards, reading ambient <see cref="ISagaDeliveryContextAccessor.Current"/> headers when present.
/// </summary>
public sealed class SagaInboxConsumerDecorator<TEvent>(
    ISagaInboxStore inboxStore,
    Func<TEvent, ISagaDeliveryMetadata?, SagaInboxEnvelope> envelopeFactory,
    ISagaDeliveryContextAccessor? deliveryContextAccessor = null,
    ILogger? logger = null,
    ISagaTelemetryObserver? telemetryObserver = null)
{
    private readonly ISagaInboxStore _inboxStore = inboxStore ?? throw new ArgumentNullException(nameof(inboxStore));
    private readonly Func<TEvent, ISagaDeliveryMetadata?, SagaInboxEnvelope> _envelopeFactory =
        envelopeFactory ?? throw new ArgumentNullException(nameof(envelopeFactory));

    public async Task<SagaInboxProcessOutcome> HandleAsync(
        TEvent @event,
        Func<TEvent, CancellationToken, Task> innerHandler,
        int? maxRetries = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(@event);
        ArgumentNullException.ThrowIfNull(innerHandler);

        long startTs = System.Diagnostics.Stopwatch.GetTimestamp();
        ISagaDeliveryMetadata? delivery = deliveryContextAccessor?.Current;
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

        double elapsedMs = System.Diagnostics.Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
        Guid sagaId = Guid.TryParse(envelope.MessageId, out var parsedMsgGuid) ? parsedMsgGuid : Guid.Empty;
        string? traceId = delivery?.TryGetHeaderString("x-trace-id")
                          ?? telemetryObserver?.CurrentTraceId
                          ?? System.Diagnostics.Activity.Current?.TraceId.ToString();
        string? correlationId = delivery?.TryGetHeaderString("x-correlation-id")
                                ?? telemetryObserver?.CurrentCorrelationId
                                ?? envelope.MessageId;

        switch (outcome.Result)
        {
            case ESagaInboxProcessingResult.Applied:
                telemetryObserver?.Observe(new SagaTelemetryEvent(
                    ESagaTelemetryStage.InboxApplied, envelope.EntityType, envelope.EntityKey,
                    typeof(TEvent).Name, sagaId, traceId, correlationId, true, false, elapsedMs, AffectedRows: 1));
                return outcome;

            case ESagaInboxProcessingResult.DuplicateDropped:
                telemetryObserver?.Observe(new SagaTelemetryEvent(
                    ESagaTelemetryStage.InboxDuplicateDropped, envelope.EntityType, envelope.EntityKey,
                    typeof(TEvent).Name, sagaId, traceId, correlationId, true, true, elapsedMs, Summary: outcome.Reason));
                return outcome;

            case ESagaInboxProcessingResult.DeferredOutOfOrder:
                throw new SagaInboxDeferredException(
                    outcome.Reason ?? $"Deferred out-of-order message {envelope.MessageId} for {envelope.EntityType}/{envelope.EntityKey}.");

            case ESagaInboxProcessingResult.DeadLetter:
                telemetryObserver?.Observe(new SagaTelemetryEvent(
                    ESagaTelemetryStage.InboxDeadLetter, envelope.EntityType, envelope.EntityKey,
                    typeof(TEvent).Name, sagaId, traceId, correlationId, false, false, elapsedMs,
                    ErrorCode: outcome.ErrorCode.ToString(), ErrorMessage: outcome.Reason));
                logger?.LogWarning(
                    "Inbox quarantined/dead-lettered message {MessageId} for {EntityType}/{EntityKey} (ErrorCode={ErrorCode}, DlqId={DlqId}).",
                    envelope.MessageId, envelope.EntityType, envelope.EntityKey, outcome.ErrorCode, outcome.DlqId);
                return outcome;

            case ESagaInboxProcessingResult.ConflictRejected:
                telemetryObserver?.Observe(new SagaTelemetryEvent(
                    ESagaTelemetryStage.InboxConflictRejected, envelope.EntityType, envelope.EntityKey,
                    typeof(TEvent).Name, sagaId, traceId, correlationId, false, true, elapsedMs,
                    ErrorCode: outcome.ErrorCode.ToString(), ErrorMessage: outcome.Reason));
                logger?.LogWarning(
                    "Inbox rejected conflicting message {MessageId} for {EntityType}/{EntityKey} (ErrorCode={ErrorCode}): {Reason}",
                    envelope.MessageId, envelope.EntityType, envelope.EntityKey, outcome.ErrorCode, outcome.Reason);
                return outcome;

            default:
                return outcome;
        }
    }
}
