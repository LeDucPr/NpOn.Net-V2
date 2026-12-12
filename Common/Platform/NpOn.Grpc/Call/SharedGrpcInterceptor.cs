using Common.Extensions.NpOn.HeaderConfig;
using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace NpOn.CommonGrpcCall;

/// <summary>
/// Propagates incoming HTTP session, authorization, and distributed trace headers onto outbound gRPC calls.
/// </summary>
public class SharedGrpcInterceptor : GrpcInterceptorBase
{
    private readonly IHttpContextAccessor? _httpContextAccessor;

    public SharedGrpcInterceptor(
        ILogger<GrpcInterceptorBase> logger,
        GrpcHeaderConfig headerConfig,
        IHttpContextAccessor? httpContextAccessor,
        bool isUseLogUnaryCall = true,
        bool isUseLogClientStreamingCall = true,
        bool isUseLogServerStreamingCall = true,
        bool isUseLogDuplexStreamingCall = true,
        string? host = null)
        : base(
            logger,
            headerConfig,
            isUseLogUnaryCall,
            isUseLogClientStreamingCall,
            isUseLogServerStreamingCall,
            isUseLogDuplexStreamingCall)
    {
        _httpContextAccessor = httpContextAccessor;
        Host = host;
    }

    protected override void WriteCallHeaders(Metadata headers)
    {
        var requestHeaders = _httpContextAccessor?.HttpContext?.Request.Headers;
        if (requestHeaders == null)
            return;

        if (requestHeaders.TryGetValue(DefaultHeaderConstant.GrpcInternalCallerSessionCode, out var sessionValues))
        {
            string? sessionKey = sessionValues.FirstOrDefault();
            if (!string.IsNullOrEmpty(sessionKey))
                UpsertHeader(headers, DefaultHeaderConstant.GrpcInternalCallerSessionCode, sessionKey);
        }

        if (requestHeaders.TryGetValue("Authorization", out var authValues))
        {
            string? authorizationExt = authValues.FirstOrDefault();
            if (!string.IsNullOrEmpty(authorizationExt))
                UpsertHeader(headers, "authorization", authorizationExt);
        }

        ForwardOptionalHeader(requestHeaders, headers, "traceparent", "traceparent");
        ForwardOptionalHeader(requestHeaders, headers, "X-Trace-Id", "x-trace-id");
        ForwardOptionalHeader(requestHeaders, headers, "X-Correlation-Id", "x-correlation-id");
        ForwardOptionalHeader(requestHeaders, headers, "X-Account-Id", "x-account-id");
        ForwardOptionalHeader(requestHeaders, headers, "X-Process-Uid", "x-process-uid");
    }

    private static void ForwardOptionalHeader(
        IHeaderDictionary requestHeaders,
        Metadata targetHeaders,
        string sourceKey,
        string targetKey)
    {
        if (requestHeaders.TryGetValue(sourceKey, out var values))
        {
            string? val = values.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(val))
                UpsertHeader(targetHeaders, targetKey, val.Trim());
        }
    }

    private static void UpsertHeader(Metadata headers, string key, string value)
    {
        var existing = headers.Get(key);
        if (existing != null)
            headers.Remove(existing);
        headers.Add(key, value);
    }
}
