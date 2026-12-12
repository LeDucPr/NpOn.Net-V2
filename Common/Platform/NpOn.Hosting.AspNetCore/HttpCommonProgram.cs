namespace Common.Applications.NpOn.CommonHttpApplication;

/// <summary>
/// Compatibility alias for <see cref="HttpEdgeProgram"/> preserved for existing gateway and test callers.
/// Internal gRPC services should migrate to <see cref="Common.Applications.NpOn.CommonApplication.GrpcWorkerProgram"/>.
/// </summary>
public abstract class HttpCommonProgram(string[] args) : HttpEdgeProgram(args);
