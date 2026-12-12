using System.Runtime.Serialization;

namespace Controllers.NpOn.SSO.OutputModels;

/// <summary>
/// Wrapper DTO around <see cref="AccountLoginOutputModel"/> for JSON/gRPC responses.
/// </summary>
[DataContract]
public sealed record AccountLoginResponseWrapper
{
    [DataMember(Order = 1)]
    public AccountLoginOutputModel Model { get; set; } = null!;
}
