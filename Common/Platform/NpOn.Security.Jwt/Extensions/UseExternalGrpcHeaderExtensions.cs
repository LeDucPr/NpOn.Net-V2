using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Services;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.HeaderConfig;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse;

public static class UseExternalGrpcHeaderExtensions
{
    public static IServiceCollection AddExternalGrpcHeaderConfig(
        this IServiceCollection services,
        Action<ExternalGrpcHeaderOptions>? setupAction = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var options = new ExternalGrpcHeaderOptions();
        setupAction?.Invoke(options);

        services.TryAddScoped<GrpcHeaderConfig>(provider =>
        {
            var headerDict = new Dictionary<string, string>(options.DefaultHeaders);
            var contextService = provider.GetService<ContextService>();
            if (contextService != null)
            {
                var sessionId = contextService.GetSessionKey();
                if (!string.IsNullOrEmpty(sessionId))
                    headerDict["x-npon-session-id"] = sessionId;

                var ip = contextService.GetIp();
                if (!string.IsNullOrEmpty(ip))
                    headerDict["x-forwarded-for"] = ip;

                var userId = contextService.GetAccountIdAsString();
                if (!string.IsNullOrEmpty(userId))
                    headerDict["x-npon-user-id"] = userId;

                var languageId = contextService.LanguageId;
                if (!string.IsNullOrEmpty(languageId))
                    headerDict["accept-language"] = languageId;

                var clientId = contextService.ClientId;
                if (!string.IsNullOrEmpty(clientId))
                    headerDict["x-npon-client-id"] = clientId;
            }

            return new GrpcHeaderConfig(EGrpcEndUseType.ExternalServer, headerDict);
        });

        return services;
    }

    public static IServiceCollection AddExternalGrpcHeaderDefaultMode(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddExternalGrpcHeaderConfig(options =>
        {
            options.DefaultHeaders["x-npon-origin"] = "external-grpc";
        });
    }
}
