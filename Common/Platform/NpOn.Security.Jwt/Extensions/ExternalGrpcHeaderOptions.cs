namespace Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse;

/// <summary>
/// Options specifying default headers attached to outbound external gRPC metadata configurations.
/// </summary>
public sealed class ExternalGrpcHeaderOptions
{
    public Dictionary<string, string> DefaultHeaders { get; set; } = new();
}
