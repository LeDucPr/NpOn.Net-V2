using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Common.Applications.NpOn.CommonApplication.Extensions;

/// <summary>
/// Enriches every Serilog event (Console/Loki and Rolling File) with active W3C TraceId, SpanId,
/// ParentSpanId, and CorrelationId from <see cref="AmbientTraceContext"/>.
/// </summary>
public sealed class TraceContextLogEnricher : ILogEventEnricher
{
    public const string TraceIdPropertyName = "TraceId";
    public const string SpanIdPropertyName = "SpanId";
    public const string ParentSpanIdPropertyName = "ParentSpanId";
    public const string CorrelationIdPropertyName = "CorrelationId";
    private const string EmptyMarker = "-";

    private static readonly LogEventProperty EmptyTraceIdProperty =
        new(TraceIdPropertyName, new ScalarValue(EmptyMarker));

    private static readonly LogEventProperty EmptySpanIdProperty =
        new(SpanIdPropertyName, new ScalarValue(EmptyMarker));

    private static readonly LogEventProperty EmptyCorrelationIdProperty =
        new(CorrelationIdPropertyName, new ScalarValue(EmptyMarker));

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        var current = AmbientTraceContext.Current;
        string traceId = current?.TraceId ?? AmbientTraceContext.CurrentTraceId;
        string spanId = current?.SpanId ?? AmbientTraceContext.CurrentSpanId;
        string parentSpanId = current?.ParentSpanId ?? AmbientTraceContext.CurrentParentSpanId;
        string correlationId = current?.CorrelationId ?? AmbientTraceContext.CurrentCorrelationId;

        if (!logEvent.Properties.ContainsKey(TraceIdPropertyName))
        {
            logEvent.AddPropertyIfAbsent(string.IsNullOrEmpty(traceId)
                ? EmptyTraceIdProperty
                : propertyFactory.CreateProperty(TraceIdPropertyName, traceId));
        }

        if (!logEvent.Properties.ContainsKey(SpanIdPropertyName))
        {
            logEvent.AddPropertyIfAbsent(string.IsNullOrEmpty(spanId)
                ? EmptySpanIdProperty
                : propertyFactory.CreateProperty(SpanIdPropertyName, spanId));
        }

        if (!string.IsNullOrEmpty(parentSpanId) && !logEvent.Properties.ContainsKey(ParentSpanIdPropertyName))
        {
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty(ParentSpanIdPropertyName, parentSpanId));
        }

        if (!logEvent.Properties.ContainsKey(CorrelationIdPropertyName))
        {
            logEvent.AddPropertyIfAbsent(string.IsNullOrEmpty(correlationId)
                ? EmptyCorrelationIdProperty
                : propertyFactory.CreateProperty(CorrelationIdPropertyName, correlationId));
        }
    }
}

public static class LoggerMode
{
    private const string ConsoleOutputTemplate =
        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] [TraceId:{TraceId} SpanId:{SpanId} CorrId:{CorrelationId}] {Message:lj}{NewLine}{Exception}";

    private const string FileOutputTemplate =
        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] (Instance:{InstanceId}) [TraceId:{TraceId} SpanId:{SpanId} CorrId:{CorrelationId}] {Message:lj}{NewLine}{Exception}";

    public static IServiceCollection AddNpOnLogging(
        this IServiceCollection services,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<ILogAction, LogAction>();

        bool isDev = EApplicationConfiguration.IsDevEnvironment.GetAppSettingConfig().AsDefaultBool();
        LogEventLevel defaultLevel = ResolveSerilogLevel(
            configuration?["Logging:LogLevel:Default"],
            isDev ? LogEventLevel.Debug : LogEventLevel.Information);

        var loggerConfig = new LoggerConfiguration()
            .MinimumLevel.Is(defaultLevel)
            .Enrich.FromLogContext()
            .Enrich.With<TraceContextLogEnricher>()
            .WriteTo.Console(outputTemplate: ConsoleOutputTemplate)
            .WriteTo.File(
                path: "logs/app-.txt",
                rollingInterval: RollingInterval.Day,
                shared: true,
                restrictedToMinimumLevel: LogEventLevel.Information,
                outputTemplate: FileOutputTemplate);

        if (configuration != null)
        {
            foreach (var child in configuration.GetSection("Logging:LogLevel").GetChildren())
            {
                if (string.Equals(child.Key, "Default", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (TryParseLogLevel(child.Value, out LogEventLevel overrideLevel))
                {
                    loggerConfig.MinimumLevel.Override(child.Key, overrideLevel);
                }
            }
        }

        Serilog.Core.Logger serilogLogger = loggerConfig.CreateLogger();
        services.AddLogging(p =>
        {
            p.ClearProviders();
            p.AddSerilog(serilogLogger, dispose: true);
        });

        return services;
    }

    [Obsolete("Use fluent AddNpOn* / Add* builder extensions instead.")]
    public static IServiceCollection UserLoggerDefaultMode(
        this IServiceCollection services,
        IConfiguration? configuration = null) =>
        services.AddNpOnLogging(configuration);

    private static LogEventLevel ResolveSerilogLevel(string? rawLevel, LogEventLevel fallback) =>
        TryParseLogLevel(rawLevel, out LogEventLevel parsed) ? parsed : fallback;

    private static bool TryParseLogLevel(string? rawLevel, out LogEventLevel serilogLevel)
    {
        if (string.IsNullOrWhiteSpace(rawLevel))
        {
            serilogLevel = LogEventLevel.Information;
            return false;
        }

        if (Enum.TryParse(rawLevel.Trim(), ignoreCase: true, out LogLevel msLevel))
        {
            serilogLevel = msLevel switch
            {
                LogLevel.Trace => LogEventLevel.Verbose,
                LogLevel.Debug => LogEventLevel.Debug,
                LogLevel.Information => LogEventLevel.Information,
                LogLevel.Warning => LogEventLevel.Warning,
                LogLevel.Error => LogEventLevel.Error,
                LogLevel.Critical => LogEventLevel.Fatal,
                LogLevel.None => LogEventLevel.Fatal,
                _ => LogEventLevel.Information
            };
            return true;
        }

        return Enum.TryParse(rawLevel.Trim(), ignoreCase: true, out serilogLevel);
    }
}
