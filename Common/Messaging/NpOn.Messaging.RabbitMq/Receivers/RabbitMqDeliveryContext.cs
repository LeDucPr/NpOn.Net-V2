using System.Text;

namespace Common.Infrastructures.NpOn.RabbitMqExtMs.Receivers;

public sealed record RabbitMqDeliveryMetadata(
    string? MessageId,
    string? EventType,
    IDictionary<string, object?>? BrokerHeaders,
    IReadOnlyDictionary<string, string>? EventHeaders)
{
    public string? TryGetHeaderString(string key)
    {
        if (EventHeaders != null && EventHeaders.TryGetValue(key, out var sVal) && !string.IsNullOrWhiteSpace(sVal))
            return sVal;

        if (BrokerHeaders != null && BrokerHeaders.TryGetValue(key, out var rawVal) && rawVal != null)
        {
            return rawVal switch
            {
                string str => str,
                byte[] bytes => Encoding.UTF8.GetString(bytes),
                ReadOnlyMemory<byte> mem => Encoding.UTF8.GetString(mem.Span),
                _ => rawVal.ToString()
            };
        }

        return null;
    }

    public long? TryGetHeaderInt64(string key)
    {
        if (BrokerHeaders != null && BrokerHeaders.TryGetValue(key, out var rawVal) && rawVal != null)
        {
            switch (rawVal)
            {
                case long l: return l;
                case int i: return i;
                case short s: return s;
                case sbyte sb: return sb;
                case byte b: return b;
                case uint ui: return ui;
                case ulong ul when ul <= long.MaxValue: return (long)ul;
            }
        }

        string? asString = TryGetHeaderString(key);
        return long.TryParse(asString, out long parsed) ? parsed : null;
    }
}

/// <summary>
/// Ambient delivery metadata for the currently executing <see cref="RabbitMqConsumer{T}"/> handler.
/// Preserves existing <c>Func&lt;T, Task&gt;</c> handler signatures while exposing AMQP MessageId and headers
/// (e.g. <c>x-outbox-id</c>, <c>x-pre-version</c>, <c>x-post-version</c>) to Saga inbox decorators.
/// </summary>
public static class RabbitMqDeliveryContext
{
    private static readonly AsyncLocal<RabbitMqDeliveryMetadata?> CurrentMetadata = new();

    public static RabbitMqDeliveryMetadata? Current => CurrentMetadata.Value;

    public static IDisposable BeginScope(RabbitMqDeliveryMetadata metadata)
    {
        var previous = CurrentMetadata.Value;
        CurrentMetadata.Value = metadata;
        return new ScopeGuard(previous);
    }

    private sealed class ScopeGuard(RabbitMqDeliveryMetadata? previous) : IDisposable
    {
        public void Dispose() => CurrentMetadata.Value = previous;
    }
}
