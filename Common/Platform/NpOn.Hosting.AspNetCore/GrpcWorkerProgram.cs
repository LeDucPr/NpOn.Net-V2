namespace Common.Applications.NpOn.CommonApplication;

/// <summary>
/// Lightweight host base class for internal gRPC microservices.
/// Disables MVC controllers, CORS, Cookie/JWT Edge Auth, ResponseCompression, ForwardedHeaders,
/// and browser OWASP headers while enforcing inter-service gRPC auth on all non-anonymous endpoints.
/// </summary>
public abstract class GrpcWorkerProgram(string[] args) : CommonProgram(args)
{
    protected sealed override bool UseControllers => false;
}
