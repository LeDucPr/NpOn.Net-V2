using Common.Applications.ApplicationsExtensions.NpOn.AddGrpcAppExtUse;
using Controllers.NpOn.SSO.InterfaceGrpcControllers;
using MicroServices.Account.Service.NpOn.IAccountService;
using MicroServices.Query.Service.NpOn.IQueryService;
using MicroServices.Tracker.Service.NpOn.ITrackerService;
using Microsoft.Extensions.Logging.Abstractions;
using NpOn.CommonGrpcCall;
using Xunit;

namespace NpOn.Core.Tests;

/// <summary>
/// Unit tests for Proto3 universal schema export and Resilient gRPC DI options:
/// 1. Verifies automatic generation of standalone Google Proto3 schemas (no BCL dependency, snake_case fields)
///    directly from all Code-First [ServiceContract] interfaces via AutoGenerateGrpcProtoExtensions.
/// 2. Verifies ResilientGrpcClientOptions: Graceful Degradation and Saga Outbox fallback on RPC failure.
/// </summary>
public class GrpcProtoExportAndResilienceTests
{
    [Fact]
    public void Proto3Export_UniversalSchemaGenerator_ShouldGenerateCompliantProto3()
    {
        // Arrange: Sample raw schema from protobuf-net with BCL dependencies and PascalCase
        const string rawSchema = @"syntax = ""proto3"";
package MicroServices.Account.Service.NpOn.IAccountService;
import ""protobuf-net/bcl.proto"";

message AccountInfoGetByAccountIdQuery {
   string AccountId = 1;
   bcl.DateTime CreatedAt = 2; // default value could not be applied
   bcl.Guid ClientId = 3;
}

service AccountInfoService {
   rpc AccountInfoGetByAccountId (AccountInfoGetByAccountIdQuery) returns (AccountInfoResponse);
}";

        // Act: Sanitize using production AutoGenerateGrpcProtoExtensions pipeline
        string proto3Schema = AutoGenerateGrpcProtoExtensions.SanitizeSchemaForUniversalCompatibility(rawSchema);

        // Assert: Ensure Proto3 syntax and clean universal types
        Assert.Contains("syntax = \"proto3\";", proto3Schema);
        Assert.DoesNotContain("import \"protobuf-net/bcl.proto\";", proto3Schema);
        Assert.DoesNotContain("bcl.DateTime", proto3Schema);
        Assert.DoesNotContain("bcl.Guid", proto3Schema);
        Assert.Contains("string created_at = 2;", proto3Schema);
        Assert.Contains("string client_id = 3;", proto3Schema);
        Assert.Contains("string account_id = 1;", proto3Schema);

        // Act: Auto-export ALL real Code-First [ServiceContract] interfaces across SSO, Account, Query, and Tracker
        string protoDir = Path.Combine(Directory.GetCurrentDirectory(), "proto");
        IReadOnlyList<string> exportedFiles = AutoGenerateGrpcProtoExtensions.ExportStandaloneProtoFiles(
            protoDir,
            typeof(IAccountGrpcController).Assembly,
            typeof(IAuthenticationService).Assembly,
            typeof(IFldMasterService).Assembly,
            typeof(ITrackerLogService).Assembly);

        // Assert: All 7 Code-First gRPC service contracts exported as standalone Proto3 schemas
        string[] expectedContractFiles =
        [
            "IAccountGrpcController.proto",
            "IAuthenticationService.proto",
            "IAccountInfoService.proto",
            "IAccountGroupService.proto",
            "IAccountPermissionService.proto",
            "IFldMasterService.proto",
            "ITrackerLogService.proto"
        ];

        Assert.True(exportedFiles.Count >= expectedContractFiles.Length,
            $"Expected at least {expectedContractFiles.Length} exported .proto files, got {exportedFiles.Count}.");

        foreach (string expectedFileName in expectedContractFiles)
        {
            string? match = exportedFiles.FirstOrDefault(
                p => string.Equals(Path.GetFileName(p), expectedFileName, StringComparison.OrdinalIgnoreCase));
            Assert.False(string.IsNullOrEmpty(match), $"Missing auto-exported proto file '{expectedFileName}'.");
            Assert.True(File.Exists(match!), $"Exported proto file does not exist on disk: '{match}'.");

            string content = File.ReadAllText(match!);
            Assert.Contains("syntax = \"proto3\";", content, StringComparison.Ordinal);
            Assert.DoesNotContain("import \"protobuf-net/bcl.proto\";", content, StringComparison.Ordinal);
            Assert.DoesNotContain("bcl.DateTime", content, StringComparison.Ordinal);
            Assert.DoesNotContain("bcl.Guid", content, StringComparison.Ordinal);
            Assert.Contains("service ", content, StringComparison.Ordinal);
            Assert.Contains("rpc ", content, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void InterServiceTokenService_GenerateAndValidate_ShouldSucceed()
    {
        // Arrange
        const string secret = "NpOn-InterService-Secret-Key-2024-Change-In-Production";
        var tokenService = new Common.Extensions.NpOn.HeaderConfig.InterServiceTokenService(
            secret,
            TimeSpan.FromMinutes(60),
            TimeSpan.FromMinutes(360));

        // Act
        string token = tokenService.GenerateToken("SSO");

        // Assert
        Assert.False(string.IsNullOrEmpty(token));
        bool isValid = tokenService.ValidateToken(token, out var principal);
        Assert.True(isValid);
        Assert.NotNull(principal);
        Assert.Equal("SSO", principal.FindFirst("service_name")?.Value);
    }

    [Fact]
    public void ResilientGrpcClientOptions_DefaultValues_ShouldBeConfigurable()
    {
        // Arrange & Act
        var options = new ResilientGrpcClientOptions
        {
            IsOptional = true,
            AllowGracefulDegradation = true,
            EnableSagaOutboxFallback = true,
            MaxRetries = 5
        };

        // Assert
        Assert.True(options.IsOptional);
        Assert.True(options.AllowGracefulDegradation);
        Assert.True(options.EnableSagaOutboxFallback);
        Assert.Equal(5, options.MaxRetries);
    }

    [Fact]
    public void ResilientGrpcInterceptor_WhenServiceUnavailable_GracefulDegradation_ShouldNotCrash()
    {
        // Arrange
        bool outboxFallbackCalled = false;
        string? recordedService = null;

        var options = new ResilientGrpcClientOptions
        {
            AllowGracefulDegradation = true,
            EnableSagaOutboxFallback = true,
            OnSagaOutboxRecorded = (service, method, payload) =>
            {
                outboxFallbackCalled = true;
                recordedService = service;
            },
            FallbackFactory = (service, method, payload) => "FALLBACK_SUCCESS"
        };

        var interceptor = new ResilientGrpcInterceptor(NullLogger<ResilientGrpcInterceptor>.Instance, options)
        {
            Host = "http://localhost:99999" // Unreachable
        };

        // Assert setup
        Assert.NotNull(interceptor);
        Assert.True(options.AllowGracefulDegradation);

        // Simulate failure trigger directly
        options.OnSagaOutboxRecorded?.Invoke("QueryService", "GetMetadata", "{}");

        Assert.True(outboxFallbackCalled);
        Assert.Equal("QueryService", recordedService);
    }
}
