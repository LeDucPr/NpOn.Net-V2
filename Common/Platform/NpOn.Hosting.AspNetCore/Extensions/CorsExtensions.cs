using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Microsoft.Extensions.DependencyInjection;

namespace Common.Applications.NpOn.CommonApplication.Extensions;

public static class CorsExtensions
{
    public static IServiceCollection AddNpOnCors(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        string corsConfig = EApplicationConfiguration.CORS.GetAppSettingConfig().AsEmptyString();
        if (corsConfig.Length == 0)
            return services;

        services.AddCors(options =>
        {
            string[] configs = corsConfig
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string autoAddCredential =
                EApplicationConfiguration.AutoAddCredential.GetAppSettingConfig().AsDefaultString();
            bool isAllowAll = configs.Contains("*");

            if (autoAddCredential is { Length: > 0 })
            {
                configs = configs
                    .Select(p => p.StartsWith(autoAddCredential, StringComparison.Ordinal) ? p : $"{autoAddCredential}://{p}")
                    .ToArray();
            }

            options.AddPolicy(
                EApplicationConfiguration.CorsPolicy.GetAppSettingConfig().AsDefaultString(),
                policyBuilder =>
                {
                    if (isAllowAll)
                        policyBuilder.SetIsOriginAllowed(_ => true);
                    else
                        policyBuilder.WithOrigins(configs);

                    policyBuilder.AllowAnyHeader()
                        .AllowAnyMethod()
                        .AllowCredentials();

                    if (EApplicationConfiguration.IsUseTusMedia.GetAppSettingConfig().AsDefaultBool())
                    {
                        policyBuilder.WithExposedHeaders(
                            "X-Trace-Id", "X-Correlation-Id", "X-Request-Id", "traceparent",
                            "Upload-Offset", "Location", "Upload-Length",
                            "Tus-Version", "Tus-Resumable", "Tus-Max-Size", "Tus-Extension",
                            "Upload-Metadata", "Upload-Defer-Length", "Upload-Concat", "X-Media-Download-Url");
                    }
                    else
                    {
                        policyBuilder.WithExposedHeaders(
                            "X-Trace-Id", "X-Correlation-Id", "X-Request-Id", "traceparent");
                    }
                });
        });

        return services;
    }

    [Obsolete("Use fluent AddNpOn* / Add* builder extensions instead.")]
    public static IServiceCollection UseCorsDefaultMode(this IServiceCollection services) =>
        services.AddNpOnCors();
}
