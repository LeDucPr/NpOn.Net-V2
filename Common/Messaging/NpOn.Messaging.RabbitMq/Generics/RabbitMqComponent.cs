using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonMode;

namespace Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;

/// <summary>
/// Resolves RabbitMQ exchange, queue, and routing metadata from message payload type <typeparamref name="T"/>.
/// </summary>
public class RabbitMqComponent<T> where T : CommonMessageContent
{
    public RabbitMqComponent()
    {
        TypeT = typeof(T);
        string? typeTFullname = TypeT.FullName;
        var parts = typeTFullname?.Split('.');
        IsEnableType = parts is { Length: >= 2 };

        string defaultExchange = IsEnableType ? parts![^2] : (TypeT.Namespace ?? "npon");
        string? configuredExchange = EApplicationConfiguration.RabbitMqExchangeName.GetAppSettingConfig();
        ExchangeName = string.IsNullOrWhiteSpace(configuredExchange) ? defaultExchange : configuredExchange;
        QueueName = IsEnableType ? parts![^1] : TypeT.Name;
        RoutingKey = $"{ExchangeName}.{QueueName}";
    }

    public Type TypeT { get; init; }
    public string? HashType => TypeT.FullName?.GetHashCode().ToString();
    public bool IsEnableType { get; }
    public string ExchangeName { get; }
    public string QueueName { get; }
    public string RoutingKey { get; }
}
