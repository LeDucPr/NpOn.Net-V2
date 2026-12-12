using System.Text.Json.Serialization;
using Common.Applications.NpOn.CommonApplication;
using Common.Applications.NpOn.CommonApplication.Extensions;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Common.Applications.NpOn.CommonHttpApplication;

/// <summary>
/// Full HTTP Edge / Gateway host base class configuring MVC controllers, <see cref="GuidEmptyAsNullConverter"/>,
/// CORS, Rate Limiting, ForwardedHeaders, DataProtection, and Cookie/JWT authentication.
/// </summary>
public abstract class HttpEdgeProgram : CommonProgram
{
    protected HttpEdgeProgram(string[] args) : base(args)
    {
        int workerThreads = EApplicationConfiguration.WorkerThreadMin.GetAppSettingConfig().AsDefaultInt();
        if (workerThreads > 0)
            ThreadPool.SetMinThreads(workerThreads: workerThreads, completionPortThreads: workerThreads);
    }

    protected override Task ConfigureServices(IServiceCollection services)
    {
        if (UseControllers)
        {
            services.AddControllers().AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
                options.JsonSerializerOptions.Converters.Add(new GuidEmptyAsNullConverter());
            });
        }

        return Task.CompletedTask;
    }

    protected override Task ConfigurePipeline(WebApplication app) => Task.CompletedTask;
}
