using Common.Applications.ApplicationsExtensions.NpOn.TrackerLogAppExtUse;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NpOn.CommonGrpcCall;

namespace MicroServices.Tracker.Service.NpOn.ITrackerService;

public class TrackerServiceClientResolver : SharedGrpcClientResolver
{
    protected override Func<IServiceCollection, string, Task> RegistrationAction =>
        (services, url) =>
        {
            services.RegisterGrpcClientLoadBalancing<ITrackerLogService>(url);
            services.TryAddTransient<ITrackerLogBatchShipper, TrackerGrpcLogBatchShipper>();
            return Task.CompletedTask;
        };
}
