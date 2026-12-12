using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.DependencyInjection;

namespace Common.Applications.NpOn.CommonApplication.Extensions;

public static class CompressResponseExtensions
{
    public static IServiceCollection AddNpOnResponseCompression(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (EApplicationConfiguration.IsUseResponseCompression.GetAppSettingConfig().AsDefaultBool())
        {
            IEnumerable<string> mimeTypes = ResponseCompressionDefaults.MimeTypes;
            if (EApplicationConfiguration.IsUseResponseCompressionExt.GetAppSettingConfig().AsDefaultBool())
            {
                mimeTypes = mimeTypes.Concat(["application/octet-stream", "application/json"]);
            }

            services.AddResponseCompression(options =>
            {
                options.EnableForHttps = true;
                options.MimeTypes = mimeTypes;
            });
        }

        return services;
    }

    [Obsolete("Use fluent AddNpOn* / Add* builder extensions instead.")]
    public static IServiceCollection UseDefaultCompressMode(this IServiceCollection services) =>
        services.AddNpOnResponseCompression();
}
