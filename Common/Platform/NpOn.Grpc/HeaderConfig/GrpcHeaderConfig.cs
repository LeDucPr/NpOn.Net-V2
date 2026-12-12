using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Grpc.Core;

namespace Common.Extensions.NpOn.HeaderConfig;

/// <summary>
/// Per-scope gRPC metadata builder managing caller diagnostics and inter-service JWT headers.
/// </summary>
public class GrpcHeaderConfig : IHeaderConfig<Metadata, Metadata.Entry>
{
    private const string GrpcInternalCallerUserName = DefaultHeaderConstant.GrpcInternalCallerUserName;
    private const string GrpcInternalCallerMachineName = DefaultHeaderConstant.GrpcInternalCallerMachineName;
    private const string GrpcInternalCallerOsVersion = DefaultHeaderConstant.GrpcInternalCallerOsVersion;
    private const string GrpcInternalCallerSessionCode = DefaultHeaderConstant.GrpcInternalCallerSessionCode;

    private readonly string _grpcInternalCallerSessionCodeValue =
        DefaultHeaderConstant.GrpcInternalCallerSessionCodeDefaultValue;

    private readonly Metadata? _metadataHeaders;
    private readonly Metadata? _acceptMetadataHeaders;
    private readonly List<Metadata.Entry>? _metadataEntries;
    private readonly Lock _headerLock = new();
    private readonly EGrpcEndUseType _endUseType;
    private readonly IInterServiceTokenService? _tokenService;
    private readonly string? _serviceName;

    public GrpcHeaderConfig(EGrpcEndUseType endUseType, Dictionary<string, string>? headers = null)
        : this(endUseType, headers, null, null)
    {
    }

    public GrpcHeaderConfig(
        EGrpcEndUseType endUseType,
        Dictionary<string, string>? headers = null,
        IInterServiceTokenService? tokenService = null,
        string? serviceName = null)
        : this(endUseType, headers, tokenService, serviceName, null)
    {
    }

    public GrpcHeaderConfig(
        EGrpcEndUseType endUseType,
        Dictionary<string, string>? headers,
        IInterServiceTokenService? tokenService,
        string? serviceName,
        bool? enablePerRequestToken)
    {
        var decomposeEndUseTypes = endUseType.GetFlags();
        if (decomposeEndUseTypes.Length > 1)
            throw new ArgumentException($"Only one flag can be set for {nameof(EGrpcEndUseType)}");

        endUseType = decomposeEndUseTypes.First();
        _metadataEntries ??= [];
        _endUseType = endUseType;
        _tokenService = tokenService;
        _serviceName = serviceName;

        if (_endUseType == EGrpcEndUseType.InternalServer)
        {
            _metadataHeaders = new Metadata();
            _metadataEntries.Add(new Metadata.Entry(GrpcInternalCallerUserName, Environment.UserName));
            _metadataEntries.Add(new Metadata.Entry(GrpcInternalCallerMachineName, Environment.MachineName));
            _metadataEntries.Add(new Metadata.Entry(GrpcInternalCallerOsVersion, Environment.OSVersion.ToString()));
            _metadataEntries.Add(new Metadata.Entry(GrpcInternalCallerSessionCode, _grpcInternalCallerSessionCodeValue));

            bool shouldAttachToken = enablePerRequestToken
                ?? (InterServiceAuthConfigHelper.ResolveAuthMode() == EInterServiceAuthMode.Jwt);
            if (shouldAttachToken && _tokenService != null && !string.IsNullOrEmpty(_serviceName))
            {
                var token = _tokenService.GenerateToken(_serviceName);
                _metadataEntries.Add(new Metadata.Entry(DefaultHeaderConstant.GrpcInterServiceAuthToken, token));
                _metadataEntries.Add(new Metadata.Entry(DefaultHeaderConstant.GrpcInterServiceServiceName, _serviceName));
            }

            foreach (var entry in _metadataEntries)
                _metadataHeaders.Add(entry);
            return;
        }

        if (_endUseType == EGrpcEndUseType.ExternalServer)
        {
            _metadataHeaders = new Metadata();
            _metadataEntries.AddRange(headers?.Select(header => new Metadata.Entry(header.Key, header.Value)) ?? []);
            foreach (var entry in _metadataEntries)
                _metadataHeaders.Add(entry);
            return;
        }

        if (_endUseType == EGrpcEndUseType.Client)
        {
            _acceptMetadataHeaders = new Metadata();
            _metadataEntries.AddRange(headers?.Select(header => new Metadata.Entry(header.Key, header.Value)) ?? []);
            foreach (var entry in _metadataEntries)
                _acceptMetadataHeaders.Add(entry);
        }
    }

    public void Replace(string key, string value)
    {
        lock (_headerLock)
        {
            if (_endUseType == EGrpcEndUseType.InternalServer || _endUseType == EGrpcEndUseType.ExternalServer)
            {
                if (_metadataHeaders == null)
                    return;

                var existing = _metadataHeaders.Get(key);
                if (existing != null)
                    _metadataHeaders.Remove(existing);
                _metadataHeaders.Add(key, value);
                return;
            }

            if (_endUseType == EGrpcEndUseType.Client && _acceptMetadataHeaders != null)
            {
                var existing = _acceptMetadataHeaders.Get(key);
                if (existing != null)
                    _acceptMetadataHeaders.Remove(existing);
                _acceptMetadataHeaders.Add(key, value);
            }
        }
    }

    /// <summary>
    /// Creates an isolated per-call Metadata snapshot from baseline entries so concurrent gRPC calls
    /// never mutate or race on a shared Metadata collection or leak per-request auth headers.
    /// </summary>
    public Metadata CloneHeader()
    {
        var metadata = new Metadata();
        if (_metadataEntries is { Count: > 0 } entries)
        {
            foreach (var entry in entries)
            {
                metadata.Add(entry.Key, entry.Value);
            }
        }

        return metadata;
    }

    public Metadata? GetHeader() => _metadataHeaders ?? _acceptMetadataHeaders;
    public List<Metadata.Entry>? GetAllEntries() => _metadataEntries;
}
