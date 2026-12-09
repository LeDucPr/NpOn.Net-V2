using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using Common.Applications.ApplicationsExtensions.NpOn.AddGrpcAppExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse;
using Common.Applications.ApplicationsExtensions.NpOn.TokenValidatorExtUse.Middlewares;
using Common.Applications.NpOn.CommonApplication.Extensions;
using Common.Applications.NpOn.CommonApplication.Services;
using Common.Applications.NpOn.CommonHttpApplication;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HeaderConfig;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.DbResults.Extensions;
using Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;
using Common.Extensions.NpOn.Saga;
using Common.Infrastructures.DbFactories.NpOn.CassandraFactory;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using Common.Infrastructures.NpOn.KafkaExtCm.Generics;
using Common.Infrastructures.NpOn.RabbitMqExtMs.Generics;
using Common.Infrastructures.NpOn.ZeroMqExtCm.TwoWay;
using Controllers.NpOn.SSO.Controllers;
using Controllers.NpOn.SSO.InterfaceGrpcControllers;
using Controllers.NpOn.SSO.OutputModels;
using Controllers.NpOn.SSO.Requests;
using Controllers.NpOn.SSO.Services;
using Grpc.Core;
using Grpc.Net.Client;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Events;
using MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries;
using MicroServices.Account.Contracts.NpOn.AccountServiceDomain.Domains;
using MicroServices.Account.Contracts.NpOn.AccountServiceReadModel.ReadModels;
using MicroServices.Account.Definitions.NpOn.AccountEnum;
using MicroServices.Account.Definitions.NpOn.ShareAccountConstant;
using MicroServices.Account.Service.NpOn.AccountService.Services;
using MicroServices.Account.Service.NpOn.IAccountService;
using MicroServices.Account.StorageAdapter.NpOn.IAccountStorageAdapter;
using MicroServices.General.Contract.NpOn.GeneralServiceCommand.Commands;
using MicroServices.General.Contract.NpOn.GeneralServiceCommand.Queries;
using MicroServices.General.Contract.NpOn.GeneralServiceReadModel.ReadModels;
using MicroServices.General.Service.NpOn.GeneralService.Services;
using MicroServices.General.Service.NpOn.IGeneralService;
using MicroServices.Migration.Service.NpOn.MigrationService.Services;
using MicroServices.Tracker.Contract.NpOn.TrackerServiceCommand.Commands;
using MicroServices.Tracker.Definitions.NpOn.TrackerEnum;
using MicroServices.Tracker.Service.NpOn.ITrackerService;
using MicroServices.Tracker.Service.NpOn.TrackerService.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using NpgsqlTypes;
using NpOn.CommonGrpcCall;
using NpOn.Core.Tests.Infrastructure;
using ProtoBuf.Grpc.Client;
using Xunit;
using Xunit.Abstractions;
using ProtoSso = NpOn.Protos.Sso.V1;
using ProtoAcc = NpOn.Protos.Account.V1;
using ProtoGen = NpOn.Protos.General.V1;
using ProtoTrk = NpOn.Protos.Tracker.V1;
using ProtoMig = NpOn.Protos.Migration.V1;

namespace NpOn.Core.Tests.Parity;

[Collection("PostgresAndRabbitMqSagaSerial")]
public sealed class ControllerAndServiceFieldParityTests(ITestOutputHelper output)
{
    private const string ParityJwtSecret =
        "NpOn-Parity-Test-Jwt-Signing-Key-Must-Exceed-512-Bits-For-HS512-2026!";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static void EnsureParityConfigsInitialized()
    {
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JwtTokensKey"] = ParityJwtSecret,
                ["InterServiceSecretKey"] = "NpOn-Parity-InterService-Key-Exceeds-32Chars-2026!",
                ["InterServiceRequireAuth"] = "false",
                ["IsUseGrpcStandardMode"] = "true",
                ["IsUseEnableUnencryptedMode"] = "true",
                ["GrpcMaxMessageSizeBytes"] = "31457280",
                ["GrpcTimeoutSeconds"] = "60",
                ["IsDevEnvironment"] = "false",
                ["CookieAuthenName"] = "NpOn",
                ["CorsPolicy"] = "NpOnCorsPolicy",
                ["CORS"] = "*",
                ["LoginTokenExpiresTime"] = "60",
                ["RefreshTokenExpiredTime"] = "1440"
            })
            .Build();

        cfg.InitConfigs(typeof(EApplicationConfiguration), typeof(EUrlConfiguration));
    }

    private static string MintJwt(Guid accountId, string userName, string sessionId, EPermission permission, int expiresMinutes = 60)
    {
        string configuredKey = EApplicationConfiguration.JwtTokensKey.GetAppSettingConfig().AsDefaultString();
        var key = Encoding.UTF8.GetBytes(string.IsNullOrWhiteSpace(configuredKey) ? ParityJwtSecret : configuredKey);
        var tokenHandler = new JwtSecurityTokenHandler();
        DateTime now = DateTime.UtcNow;
        DateTime exp = now.AddMinutes(expiresMinutes);
        var claims = new List<Claim>
        {
            new(ContextServiceCode.SessionCode, sessionId),
            new(ContextServiceCode.TokenCreatedUtc, exp.ToIso8601()),
            new(ContextServiceCode.Permission, ((int)permission).ToString()),
            new(ContextServiceCode.MinuteExpirePrefix, expiresMinutes.ToString()),
            new(JwtRegisteredClaimNames.UniqueName, userName),
            new(ContextServiceCode.LoginTypeEnumCode, ((int)ELoginType.Default).ToString()),
            new(JwtRegisteredClaimNames.Sid, accountId.ToString()),
            new(JwtHeaderParameterNames.Typ, ELoginType.Default.GetDisplayName())
        };
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            NotBefore = now.AddMinutes(-Math.Max(60, Math.Abs(expiresMinutes) + 5)),
            Expires = exp,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha512)
        };
        return tokenHandler.WriteToken(tokenHandler.CreateToken(descriptor));
    }

    [Fact]
    [Trait("Category", "IntegrationInProc")]
    public async Task AllMicroserviceDualGrpcPairs_And_SsoAll14Actions_MustHaveExactFieldByFieldParity()
    {
        AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);
        EnsureParityConfigsInitialized();

        var state = new ParityStateStore();

        // 1. Start Microservices Kestrel HTTP/2 Loopback Host
        var svcBuilder = WebApplication.CreateBuilder();
        svcBuilder.WebHost.ConfigureKestrel(k =>
            k.Listen(IPAddress.Loopback, 0, o => o.Protocols = HttpProtocols.Http2));
        svcBuilder.Services.AddGrpcDefaultMode();
        svcBuilder.Services.AddSingleton(state);
        svcBuilder.Services.AddSingleton<IAuthenticationService>(sp => new ParityAuthenticationService(sp.GetRequiredService<ParityStateStore>()));
        svcBuilder.Services.AddSingleton<IAccountInfoService>(sp => new ParityAccountInfoService(sp.GetRequiredService<ParityStateStore>()));
        svcBuilder.Services.AddSingleton<IAccountGroupService>(sp => new ParityAccountGroupService(sp.GetRequiredService<ParityStateStore>()));
        svcBuilder.Services.AddSingleton<IAccountPermissionService>(sp => new ParityAccountPermissionService(sp.GetRequiredService<ParityStateStore>()));
        svcBuilder.Services.AddSingleton<IFldMasterService>(sp => new ParityFldMasterService(sp.GetRequiredService<ParityStateStore>()));
        svcBuilder.Services.AddSingleton<ITrackerLogService>(sp => new ParityTrackerLogService(sp.GetRequiredService<ParityStateStore>()));
        svcBuilder.Services.AddSingleton<DummyCassForMigration>();
        svcBuilder.Services.AddSingleton<CassandraMigration>(sp => new CassandraMigration(
            new DummyPgForMigration(),
            sp.GetRequiredService<DummyCassForMigration>(),
            NullLogger<CommonService>.Instance));

        await using var svcApp = svcBuilder.Build();
        svcApp.MapGrpcService<AuthenticationProtoGrpcService>();
        svcApp.MapGrpcService<ParityAuthenticationService>();
        svcApp.MapGrpcService<AccountInfoProtoGrpcService>();
        svcApp.MapGrpcService<ParityAccountInfoService>();
        svcApp.MapGrpcService<AccountGroupProtoGrpcService>();
        svcApp.MapGrpcService<ParityAccountGroupService>();
        svcApp.MapGrpcService<AccountPermissionProtoGrpcService>();
        svcApp.MapGrpcService<ParityAccountPermissionService>();
        svcApp.MapGrpcService<FldMasterProtoGrpcService>();
        svcApp.MapGrpcService<ParityFldMasterService>();
        svcApp.MapGrpcService<TrackerLogProtoGrpcService>();
        svcApp.MapGrpcService<ParityTrackerLogService>();
        svcApp.MapGrpcService<CassandraMigrationProtoGrpcService>();
        await svcApp.StartAsync();

        var svcUri = new Uri(svcApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        using var svcChannel = GrpcChannel.ForAddress(svcUri);

        // 2. Start NpOn.SSO Gateway Kestrel Dual Loopback Listeners (HTTP/1.1 REST + HTTP/2 h2c gRPC)
        var ssoBuilder = WebApplication.CreateBuilder();
        ssoBuilder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Loopback, 0, o => o.Protocols = HttpProtocols.Http1);
            k.Listen(IPAddress.Loopback, 0, o => o.Protocols = HttpProtocols.Http2);
        });
        ssoBuilder.Services
            .AddHttpContextAccessor()
            .AddGrpcDefaultMode()
            .UseCorsDefaultMode()
            .UseDefaultAuthorizationMode()
            .UseDefaultAuthenticationMode()
            .UseTokenValidatorDefaultMode()
            .AddRateLimiter(options =>
            {
                options.AddPolicy("auth-strict", _ => RateLimitPartition.GetNoLimiter("test"));
            });
        ssoBuilder.Services.AddSingleton(new ProtoAcc.AuthenticationProtoService.AuthenticationProtoServiceClient(svcChannel));
        ssoBuilder.Services.AddSingleton(new ProtoAcc.AccountInfoProtoService.AccountInfoProtoServiceClient(svcChannel));
        ssoBuilder.Services.AddSingleton(new ProtoAcc.AccountGroupProtoService.AccountGroupProtoServiceClient(svcChannel));
        ssoBuilder.Services.AddSingleton(new ProtoAcc.AccountPermissionProtoService.AccountPermissionProtoServiceClient(svcChannel));
        ssoBuilder.Services.AddControllers()
            .AddApplicationPart(typeof(AccountController).Assembly)
            .AddApplicationPart(typeof(HttpCommonProgram).Assembly);

        await using var ssoApp = ssoBuilder.Build();
        ssoApp.UseRouting();
        ssoApp.UseCors("NpOnCorsPolicy");
        ssoApp.UseAuthentication();
        ssoApp.UseAuthorization();
        ssoApp.UseRateLimiter();
        ssoApp.UseTokenValidation();
        ssoApp.UsePermissionValidation();
        ssoApp.MapControllers();
        ssoApp.MapGrpcService<SsoAccountProtoGrpcService>();
        ssoApp.MapGrpcService<AccountController>();
        await ssoApp.StartAsync();

        var ssoAddresses = ssoApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.ToArray();
        var ssoHttpUri = new Uri(ssoAddresses[0]);
        var ssoGrpcUri = new Uri(ssoAddresses[1]);
        using var http = new HttpClient { BaseAddress = ssoHttpUri };
        using var ssoGrpcChannel = GrpcChannel.ForAddress(ssoGrpcUri);

        // --- A. NpOn.SSO AccountController (8 REST Actions) + Dual gRPC Parity ---
        // 1. POST /api/Account/Signup
        var signupReq = new AccountSignupRequest
        {
            UserName = "parity_admin",
            Password = "Parity@2026Strong!",
            FullName = "Parity Admin User",
            Email = "parity_admin@npon.vn",
            PhoneNumber = "0901234567",
            AuthType = EAuthentication.WebApp,
            DeviceInfo = "web-chrome",
            AppId = "sso-parity"
        };
        var signupHttp = await http.PostAsJsonAsync("/api/Account/Signup", signupReq);
        signupHttp.EnsureSuccessStatusCode();
        var signupBody = await signupHttp.Content.ReadFromJsonAsync<CommonApiResponse<AccountLoginResponseWrapper>>(JsonOptions);
        Assert.NotNull(signupBody);
        Assert.True(signupBody!.Status, string.Join(";", signupBody.ErrorMessages ?? []));
        Assert.NotNull(signupBody.Data?.Model);
        var signupModel = signupBody.Data!.Model;
        Assert.Equal(state.SeededAccountId, signupModel.AccountId);
        Assert.Equal("Parity Admin User", signupModel.FullName);
        Assert.Equal("0901234567", signupModel.PhoneNumber);
        Assert.Equal(EAuthentication.WebApp, signupModel.AuthType);
        Assert.Equal(ELoginType.Default, signupModel.LoginType);
        Assert.Equal(60, signupModel.MinuteExpire);
        Assert.NotEmpty(signupModel.SessionId);
        Assert.NotEmpty(signupModel.Token!);
        Assert.NotEmpty(signupModel.RefreshToken!);

        // 2. POST /api/Account/Login vs SsoAccountProtoGrpcService (Schema-First) vs AccountController (Code-First)
        var loginHttp = await http.PostAsJsonAsync("/api/Account/Login", new Controllers.NpOn.SSO.Requests.AccountLoginRequest
        {
            UserName = "parity_admin",
            Password = "Parity@2026Strong!",
            AuthType = EAuthentication.WebApp,
            LoginType = ELoginType.Default,
            DeviceInfo = "web-chrome",
            AppId = "sso-parity"
        });
        loginHttp.EnsureSuccessStatusCode();
        var restLogin = (await loginHttp.Content.ReadFromJsonAsync<CommonApiResponse<AccountLoginResponseWrapper>>(JsonOptions))!;
        Assert.True(restLogin.Status);

        var codeFirstSsoClient = ssoGrpcChannel.CreateGrpcService<IAccountGrpcController>();
        var codeFirstLogin = await codeFirstSsoClient.Login(new Controllers.NpOn.SSO.Requests.AccountLoginRequest
        {
            UserName = "parity_admin",
            Password = "Parity@2026Strong!",
            AuthType = EAuthentication.WebApp,
            LoginType = ELoginType.Default,
            DeviceInfo = "web-chrome",
            AppId = "sso-parity"
        });
        Assert.True(codeFirstLogin.Status);

        var schemaFirstSsoClient = new ProtoSso.SsoAccountProtoService.SsoAccountProtoServiceClient(ssoGrpcChannel);
        var schemaLogin = await schemaFirstSsoClient.LoginAsync(new ProtoSso.AccountLoginRequest
        {
            UserName = "parity_admin",
            Password = "Parity@2026Strong!",
            AuthType = (int)EAuthentication.WebApp,
            LoginType = (int)ELoginType.Default,
            DeviceInfo = "web-chrome",
            AppId = "sso-parity"
        });
        Assert.True(schemaLogin.Status);
        Assert.NotNull(schemaLogin.Model);

        // Field-by-field parity across REST, Code-First gRPC, and Schema-First gRPC Login outputs
        FieldParityAssert.AssertEqualByProperties(restLogin.Data.Model, codeFirstLogin.Data!.Model, "CreatedAt", "SessionId", "Token", "RefreshToken");
        Assert.Equal(restLogin.Data.Model.AccountId.ToString(), schemaLogin.Model.AccountId);
        Assert.Equal((int)restLogin.Data.Model.AuthType, schemaLogin.Model.AuthType);
        Assert.Equal((int)restLogin.Data.Model.LoginType, schemaLogin.Model.LoginType);
        Assert.Equal(restLogin.Data.Model.FullName, schemaLogin.Model.FullName);
        Assert.Equal(restLogin.Data.Model.PhoneNumber, schemaLogin.Model.PhoneNumber);
        Assert.Equal(restLogin.Data.Model.MinuteExpire, schemaLogin.Model.MinuteExpire);

        // Attach Bearer JWT for authenticated SSO actions (3..14)
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", restLogin.Data.Model.Token);

        // 3. POST /api/Account/RefreshToken
        var refreshHttp = await http.PostAsJsonAsync("/api/Account/RefreshToken", new AccountRefreshTokenRequest
        {
            RefreshToken = restLogin.Data.Model.RefreshToken!,
            AuthType = EAuthentication.WebApp,
            LoginType = ELoginType.Default
        });
        refreshHttp.EnsureSuccessStatusCode();
        var refreshRes = (await refreshHttp.Content.ReadFromJsonAsync<CommonApiResponse<AccountLoginResponseWrapper>>(JsonOptions))!;
        Assert.True(refreshRes.Status);
        Assert.Equal(restLogin.Data.Model.AccountId, refreshRes.Data!.Model.AccountId);
        Assert.Equal(restLogin.Data.Model.FullName, refreshRes.Data.Model.FullName);
        Assert.NotEqual(restLogin.Data.Model.SessionId, refreshRes.Data.Model.SessionId);

        // Update Bearer token to refreshed session
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", refreshRes.Data.Model.Token);

        // 4. POST /api/Account/ChangeAccountStatus
        var statusRes = await (await http.PostAsJsonAsync("/api/Account/ChangeAccountStatus", new AccountChangeStatusRequest
        {
            AccountId = state.SeededAccountId,
            AccountStatus = EAccountStatus.Active
        })).Content.ReadFromJsonAsync<CommonApiResponse<string>>(JsonOptions);
        Assert.True(statusRes!.Status);
        Assert.Equal("Change Account Status successful", statusRes.Data);

        // 5. POST /api/Account/ChangePassword
        var pwdRes = await (await http.PostAsJsonAsync("/api/Account/ChangePassword", new ChangeAccountPasswordRequest
        {
            AccountId = state.SeededAccountId,
            NewPassword = "NewParity@2026Strong!"
        })).Content.ReadFromJsonAsync<CommonApiResponse<string>>(JsonOptions);
        Assert.True(pwdRes!.Status);
        Assert.Equal("Change Account Password successful", pwdRes.Data);

        // 6. POST /api/Account/ChangePermission
        var permRes = await (await http.PostAsJsonAsync("/api/Account/ChangePermission", new AccountPermissionAddOrChangeRequest
        {
            AccountId = state.SeededAccountId,
            Controllers = [new AccountPermissionAddOrChangeControllerRequest { ControllerCode = "NpOn.SSO:Account:Login", AccessPermission = EPermissionAccessController.Enable }]
        })).Content.ReadFromJsonAsync<CommonApiResponse<string>>(JsonOptions);
        Assert.True(permRes!.Status);
        Assert.Equal("Change Permission successful", permRes.Data);

        // 7. POST /api/Account/ChangePermissionMany
        var permManyRes = await (await http.PostAsJsonAsync("/api/Account/ChangePermissionMany", new AccountPermissionExceptionAddOrChangeManyRequest
        {
            AccountIds = [state.SeededAccountId],
            Controllers = [new AccountPermissionExceptionAddOrChangeManyControllerCodeRequest { ControllerCode = "NpOn.SSO:Account:Logout", AccessPermission = EPermissionAccessController.Enable }]
        })).Content.ReadFromJsonAsync<CommonApiResponse<string>>(JsonOptions);
        Assert.True(permManyRes!.Status);
        Assert.Equal("Change Permission successful", permManyRes.Data);

        // 8. POST /api/Account/Logout
        var logoutRes = await (await http.PostAsJsonAsync("/api/Account/Logout", new AccountLogoutRequest()))
            .Content.ReadFromJsonAsync<CommonApiResponse<string>>(JsonOptions);
        Assert.True(logoutRes!.Status);
        Assert.Equal("Logout successful", logoutRes.Data);

        // --- B. NpOn.SSO AccountGroupController (3 REST Actions) ---
        var groupAddRes = await (await http.PostAsJsonAsync("/api/AccountGroup/AddOrChangeGroupAndMember", new AccountGroupAddOrChangeRequest
        {
            Leader = state.SeededAccountId,
            GroupName = "Parity Group",
            Members = [state.SeededAccountId],
            GroupTypes = [EAccountGroupType.PermissionGroup]
        })).Content.ReadFromJsonAsync<CommonApiResponse<string>>(JsonOptions);
        Assert.True(groupAddRes!.Status);
        Assert.Equal("Add Or Change Group Success", groupAddRes.Data);

        var groupCopyRes = await (await http.PostAsJsonAsync("/api/AccountGroup/GroupCopy", new AccountGroupCopyRequest
        {
            GroupIdNeedCopy = state.SeededGroupId,
            Components = [new AccountGroupCopyComponentRequest { Leader = state.SeededAccountId, GroupName = "Copied Group", GroupTypes = [EAccountGroupType.PermissionGroup] }]
        })).Content.ReadFromJsonAsync<CommonApiResponse<string>>(JsonOptions);
        Assert.True(groupCopyRes!.Status);
        Assert.Equal("Add New Groups Success", groupCopyRes.Data);

        var groupDelRes = await (await http.PostAsJsonAsync("/api/AccountGroup/DeleteGroupOrMember", new AccountGroupDeleteRequest
        {
            GroupId = state.SeededGroupId,
            Leader = state.SeededAccountId,
            GroupName = "Parity Group"
        })).Content.ReadFromJsonAsync<CommonApiResponse<string>>(JsonOptions);
        Assert.True(groupDelRes!.Status);
        Assert.Equal("Delete Group Success", groupDelRes.Data);

        // --- C. NpOn.SSO AccountInfoController (3 REST Actions — all 23 fields of AccountInfoDetailOutputModel) ---
        var infoAddRes = await (await http.PostAsJsonAsync("/api/AccountInfo/AddOrChangeAccountInfo", new AccountInfoAddOrChangeRequest
        {
            FullName = "Dr. Parity Updated",
            Gender = EAccountGender.Male,
            Occupation = "Cardiologist",
            MaritalStatus = "Married",
            Bio = "Parity Bio",
            Website = "https://npon.vn",
            SocialLinks = "@parity",
            IdentificationNumber = "012345678912",
            PassportNumber = "P99887766",
            TaxCode = "0312345678",
            CompanyName = "NpOn Med",
            CompanyAddress = "100 Medical Way",
            AddressLine = "100 Medical Way"
        })).Content.ReadFromJsonAsync<CommonApiResponse<string>>(JsonOptions);
        Assert.True(infoAddRes!.Status);
        Assert.Equal("add success", infoAddRes.Data);

        var addrAddRes = await (await http.PostAsJsonAsync("/api/AccountInfo/AddOrChangeAccountAddress", new AccountAddressesAddOrChangeRequest
        {
            CountryId = state.CountryId,
            ProvinceId = state.ProvinceId,
            DistrictId = state.DistrictId,
            WardId = state.WardId,
            AddressLine = "100 Medical Way",
            AddressType = EAddressType.Default
        })).Content.ReadFromJsonAsync<CommonApiResponse<string>>(JsonOptions);
        Assert.True(addrAddRes!.Status);
        Assert.Equal("Address Add/Change success", addrAddRes.Data);

        var infoGetResp = await (await http.PostAsync("/api/AccountInfo/GetAccountInfo", null))
            .Content.ReadFromJsonAsync<CommonApiResponse<AccountInfoGetWrapper>>(JsonOptions);
        Assert.True(infoGetResp!.Status);
        Assert.NotNull(infoGetResp.Data?.Model);
        FieldParityAssert.AssertEqualByProperties(state.ExpectedInfoDetail, infoGetResp.Data!.Model!, "CreatedAt", "UpdatedAt");

        // --- D. ALL 4 AccountService Dual gRPC Pairs (Schema-First vs Code-First) ---
        var authProtoClient = new ProtoAcc.AuthenticationProtoService.AuthenticationProtoServiceClient(svcChannel);
        var authCodeClient = svcChannel.CreateGrpcService<IAuthenticationService>();
        var protoLogon = await authProtoClient.GetLogonTokenBySessionIdAsync(new ProtoAcc.AccountGetLogonInfoBySessionIdQuery { SessionId = signupModel.SessionId });
        var codeLogon = await authCodeClient.GetLogonTokenBySessionId(new MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries.AccountGetLogonInfoBySessionIdQuery { SessionId = signupModel.SessionId });
        Assert.Equal(codeLogon.Status, protoLogon.Status);
        Assert.Equal(codeLogon.Data!.AccountId.ToString(), protoLogon.Data!.AccountId);
        Assert.Equal(codeLogon.Data.SessionId, protoLogon.Data.SessionId);
        Assert.Equal(codeLogon.Data.FullName, protoLogon.Data.FullName);
        Assert.Equal(codeLogon.Data.PhoneNumber, protoLogon.Data.PhoneNumber);
        Assert.Equal(codeLogon.Data.Email, protoLogon.Data.Email);
        Assert.Equal(codeLogon.Data.AvatarUrl, protoLogon.Data.AvatarUrl);

        var infoProtoClient = new ProtoAcc.AccountInfoProtoService.AccountInfoProtoServiceClient(svcChannel);
        var infoCodeClient = svcChannel.CreateGrpcService<IAccountInfoService>();
        var protoInfo = await infoProtoClient.AccountInfoGetByAccountIdAsync(new ProtoAcc.AccountInfoGetByAccountIdQuery { AccountId = state.SeededAccountId.ToString() });
        var codeInfo = await infoCodeClient.AccountInfoGetByAccountId(new MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries.AccountInfoGetByAccountIdQuery { AccountId = state.SeededAccountId.ToString() });
        Assert.Equal(codeInfo.Status, protoInfo.Status);
        Assert.Equal(codeInfo.Data!.AccountId.ToString(), protoInfo.Data!.AccountId);
        Assert.Equal(codeInfo.Data.FullName, protoInfo.Data.FullName);
        Assert.Equal(codeInfo.Data.IdentificationNumber, protoInfo.Data.IdentificationNumber);
        Assert.Equal(codeInfo.Data.TaxCode, protoInfo.Data.TaxCode);
        Assert.Equal(codeInfo.Data.Addresses!.Length, protoInfo.Data.Addresses.Count);
        Assert.Equal(codeInfo.Data.Addresses[0].AddressLine, protoInfo.Data.Addresses[0].AddressLine);

        var grpProtoClient = new ProtoAcc.AccountGroupProtoService.AccountGroupProtoServiceClient(svcChannel);
        var grpCodeClient = svcChannel.CreateGrpcService<IAccountGroupService>();
        var protoGrp = await grpProtoClient.SearchAsync(new ProtoAcc.AccountGroupSearchQuery { Keyword = "Parity" });
        var codeGrp = await grpCodeClient.Search(new MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries.AccountGroupSearchQuery { Keyword = "Parity" });
        Assert.Equal(codeGrp.Status, protoGrp.Status);
        Assert.Equal(codeGrp.TotalRow, protoGrp.TotalRow);

        var permProtoClient = new ProtoAcc.AccountPermissionProtoService.AccountPermissionProtoServiceClient(svcChannel);
        var permCodeClient = svcChannel.CreateGrpcService<IAccountPermissionService>();
        var protoPerm = await permProtoClient.AccountPermissionExceptionQuickGetByAccountIdAsync(new ProtoAcc.AccountPermissionExceptionGetByAccountIdQuery { AccountId = state.SeededAccountId.ToString() });
        var codePerm = await permCodeClient.AccountPermissionExceptionQuickGetByAccountId(new MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries.AccountPermissionExceptionGetByAccountIdQuery { AccountId = state.SeededAccountId.ToString() });
        Assert.Equal(codePerm.Status, protoPerm.Status);
        Assert.Equal(codePerm.Data!.Length, protoPerm.Data.Count);
        Assert.Equal(codePerm.Data[0].ControllerCode, protoPerm.Data[0].ControllerCode);
        Assert.Equal((int)codePerm.Data[0].AccessPermission, protoPerm.Data[0].AccessPermission);

        // --- E. GeneralService Dual gRPC Pair (FldMasterProtoGrpcService vs IFldMasterService) ---
        var genProtoClient = new ProtoGen.FldMasterProtoService.FldMasterProtoServiceClient(svcChannel);
        var genCodeClient = svcChannel.CreateGrpcService<IFldMasterService>();
        var protoExec = await genProtoClient.GetExecutionAsync(new ProtoGen.TblFldExecutionCommand { Code = "ACC_GET_BY_ID" });
        var codeExec = await genCodeClient.GetExecution(new TblFldExecutionCommand { Code = "ACC_GET_BY_ID" });
        Assert.Equal(codeExec.Status, protoExec.Status);
        Assert.Equal(codeExec.Data!.Count, protoExec.Items.Count);
        Assert.Equal(codeExec.Data[0].TblMaterCode, protoExec.Items[0].Code);
        Assert.Equal(codeExec.Data[0].FieldName, protoExec.Items[0].FieldName);
        Assert.Equal(codeExec.Data[0].Query, protoExec.Items[0].Query);
        Assert.Equal(codeExec.Data[0].ExecFunc, protoExec.Items[0].ExecFunc);
        Assert.Equal((int)codeExec.Data[0].DataBaseType!.Value, protoExec.Items[0].DatabaseType);

        var protoSync = await genProtoClient.BulkSyncQueriesAsync(new ProtoGen.BulkSyncQueriesCommand { DeployVersion = "2.0.0", IsFullReload = true });
        var codeSync = await genCodeClient.BulkSyncQueries(new MicroServices.General.Contract.NpOn.GeneralServiceCommand.Commands.BulkSyncQueriesCommand { DeployVersion = "2.0.0", IsFullReload = true });
        Assert.Equal(codeSync.Status, protoSync.Status);
        Assert.Equal(codeSync.Data!.SyncedCount, protoSync.SyncedCount);
        Assert.Equal(codeSync.Data.DeployVersion, protoSync.DeployVersion);
        Assert.Equal(codeSync.Data.BroadcastReceivers, protoSync.BroadcastReceivers);

        // --- F. TrackerService Dual gRPC Pair (TrackerLogProtoGrpcService vs ITrackerLogService) ---
        var trkProtoClient = new ProtoTrk.TrackerLogProtoService.TrackerLogProtoServiceClient(svcChannel);
        var trkCodeClient = svcChannel.CreateGrpcService<ITrackerLogService>();
        Guid trkUid = Guid.CreateVersion7();
        long eventDateUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        DateTime expectedEventDateUtc = DateTimeOffset.FromUnixTimeMilliseconds(eventDateUnixMs).UtcDateTime;

        var protoTrkItem = new ProtoTrk.TrackerLogAddCommand
        {
            EventDateUnixMs = eventDateUnixMs,
            Level = (int)ETrackerLogLevel.Information,
            Source = "ParityTest",
            Message = "24-field tracker parity check",
            TraceId = "trace-1",
            CorrelationId = "corr-1",
            ServiceName = "NpOn.SSO",
            ActionName = "Login",
            Category = (int)ETrackerLogCategory.GatewayHttpRequest,
            SeverityBucket = (int)ETrackerSeverityBucket.Normal,
            IsSuccess = true,
            HasWarning = false,
            StatusCode = 200,
            DurationMs = 12.5,
            QueryCode = "   ", // whitespace -> must normalize to null
            ErrorCode = "NONE",
            ErrorMessage = "No error",
            InputPayload = "{\"user\":\"parity_admin\"}",
            OutputSummary = "{\"status\":true}",
            ClientIp = "127.0.0.1",
            AccountId = state.SeededAccountId.ToString(),
            ProcessUid = trkUid.ToString()
        };
        protoTrkItem.TrackerLogTypes.Add((int)ETrackerLogType.AuditLog);
        protoTrkItem.TrackerLogTypes.Add((int)ETrackerLogType.TraceLog);
        protoTrkItem.Attributes["env"] = "parity";
        protoTrkItem.Attributes["region"] = "vn";

        var protoTrkCmd = new ProtoTrk.TrackerLogsPushCommand();
        protoTrkCmd.Commands.Add(protoTrkItem);

        var protoTrkRes = await trkProtoClient.PushLogsAsync(protoTrkCmd);
        Assert.True(protoTrkRes.Status);
        var pushed = state.LastPushedTrackerLog;
        Assert.NotNull(pushed);

        // Assert ALL 24 TrackerLogAddCommand fields mapped through TrackerLogProtoGrpcService
        Assert.True(pushed!.EventDate.HasValue);
        Assert.Equal(expectedEventDateUtc, pushed.EventDate!.Value); // 1. EventDate
        Assert.Equal(ETrackerLogLevel.Information, pushed.Level); // 2. Level
        Assert.Equal("ParityTest", pushed.Source); // 3. Source
        Assert.Equal("24-field tracker parity check", pushed.Message); // 4. Message
        Assert.Equal([ETrackerLogType.AuditLog, ETrackerLogType.TraceLog], pushed.TrackerLogTypes); // 5. TrackerLogTypes
        Assert.Equal(2, pushed.Attributes.Count); // 6. Attributes
        Assert.Equal("parity", pushed.Attributes["env"]);
        Assert.Equal("vn", pushed.Attributes["region"]);
        Assert.Equal("trace-1", pushed.TraceId); // 7. TraceId
        Assert.Equal("corr-1", pushed.CorrelationId); // 8. CorrelationId
        Assert.Equal("NpOn.SSO", pushed.ServiceName); // 9. ServiceName
        Assert.Equal("Login", pushed.ActionName); // 10. ActionName
        Assert.Equal(ETrackerLogCategory.GatewayHttpRequest, pushed.Category); // 11. Category
        Assert.Equal(ETrackerSeverityBucket.Normal, pushed.SeverityBucket); // 12. SeverityBucket
        Assert.True(pushed.IsSuccess); // 13. IsSuccess
        Assert.False(pushed.HasWarning); // 14. HasWarning
        Assert.Equal(200, pushed.StatusCode); // 15. StatusCode
        Assert.Equal(12.5, pushed.DurationMs); // 16. DurationMs
        Assert.Null(pushed.QueryCode); // 17. QueryCode (whitespace-to-null verified)
        Assert.Equal("NONE", pushed.ErrorCode); // 18. ErrorCode
        Assert.Equal("No error", pushed.ErrorMessage); // 19. ErrorMessage
        Assert.Equal("{\"user\":\"parity_admin\"}", pushed.InputPayload); // 20. InputPayload
        Assert.Equal("{\"status\":true}", pushed.OutputSummary); // 21. OutputSummary
        Assert.Equal("127.0.0.1", pushed.ClientIp); // 22. ClientIp
        Assert.Equal(state.SeededAccountId.ToString(), pushed.AccountId); // 23. AccountId
        Assert.Equal(trkUid.ToString(), pushed.ProcessUid); // 24. ProcessUid
        Assert.Equal(trkUid, pushed.ProcessUId); // BaseTrackerCommand.ProcessUId

        state.LastPushedTrackerLog = null;
        var codeTrkRes = await trkCodeClient.PushLogs([pushed]);
        Assert.Equal(protoTrkRes.Status, codeTrkRes.Status);
        Assert.Equal(1, codeTrkRes.TotalRow);
        Assert.NotNull(state.LastPushedTrackerLog);
        FieldParityAssert.AssertEqualByProperties(pushed, state.LastPushedTrackerLog!);

        // --- G. MigrationService Dual gRPC Pair (CassandraMigrationProtoGrpcService vs CassandraMigration) ---
        var cassStub = svcApp.Services.GetRequiredService<DummyCassForMigration>();
        var migProtoClient = new ProtoMig.CassandraMigrationProtoService.CassandraMigrationProtoServiceClient(svcChannel);

        cassStub.Reset();
        var protoMigRes = await migProtoClient.TransferTableAsync(new ProtoMig.MigrationTransferTableCommand());
        Assert.True(protoMigRes.Status, string.Join(";", protoMigRes.ErrorMessages));
        Assert.Equal(3, cassStub.TransferredRowCount);
        Assert.Equal(["acc_srv_account", "acc_srv_account_address", "acc_srv_account_login"], cassStub.TransferredTables);

        cassStub.Reset();
        var directMigRes = await svcApp.Services.GetRequiredService<CassandraMigration>().TransferTable();
        Assert.True(directMigRes.Status, directMigRes.Message);
        Assert.Equal(3, cassStub.TransferredRowCount);
        Assert.Equal(["acc_srv_account", "acc_srv_account_address", "acc_srv_account_login"], cassStub.TransferredTables);

        Assert.Equal(directMigRes.Status, protoMigRes.Status);
        Assert.Equal((int)(directMigRes.ErrorCode ?? EErrorCode.NoErrorCode), protoMigRes.HasErrorCode ? protoMigRes.ErrorCode : (int)EErrorCode.NoErrorCode);
        Assert.Equal(directMigRes.ErrorMessages ?? [], protoMigRes.ErrorMessages.ToList());
        Assert.Equal(directMigRes.Version, protoMigRes.Version);
        Assert.Equal(directMigRes.TotalRow.HasValue, protoMigRes.HasTotalRow);
        Assert.Equal(directMigRes.TotalRow ?? 0, protoMigRes.TotalRow);
        Assert.Equal(3, directMigRes.TotalRow);
        Assert.True(protoMigRes.HasTotalRow);
        Assert.Equal(3, protoMigRes.TotalRow);

        output.WriteLine("[PARITY PASS] Verified all 14 SSO REST actions, SSO dual gRPC, 4 AccountService pairs, GeneralService, TrackerService (24 fields), and MigrationService (3 real transferred rows).");
    }

    [Fact]
    [Trait("Category", "IntegrationInProc")]
    public async Task SsoAuth_And_SecurityHardening_AnonymousGrpcLogin_ExpiredJwtRefresh_BolaGuard_And_EmptyGroupId()
    {
        AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);
        EnsureParityConfigsInitialized();

        var state = new ParityStateStore();
        var recordingGroupPg = new RecordingAccountGroupPostgresWrapper();
        var groupAdapter = new InMemoryAccountGroupStorageAdapter();

        var svcBuilder = WebApplication.CreateBuilder();
        svcBuilder.WebHost.ConfigureKestrel(k =>
            k.Listen(IPAddress.Loopback, 0, o => o.Protocols = HttpProtocols.Http2));
        svcBuilder.Services.AddGrpcDefaultMode();
        svcBuilder.Services.AddSingleton(state);
        svcBuilder.Services.AddSingleton<IAuthenticationService>(sp => new ParityAuthenticationService(sp.GetRequiredService<ParityStateStore>()));
        svcBuilder.Services.AddSingleton<IAccountInfoService>(sp => new ParityAccountInfoService(sp.GetRequiredService<ParityStateStore>()));
        svcBuilder.Services.AddSingleton<IAccountGroupService>(_ => new AccountGroupService(
            recordingGroupPg,
            groupAdapter,
            NullLogger<CommonService>.Instance));
        svcBuilder.Services.AddSingleton<IAccountPermissionService>(sp => new ParityAccountPermissionService(sp.GetRequiredService<ParityStateStore>()));

        await using var svcApp = svcBuilder.Build();
        svcApp.MapGrpcService<AuthenticationProtoGrpcService>();
        svcApp.MapGrpcService<AccountInfoProtoGrpcService>();
        svcApp.MapGrpcService<AccountGroupProtoGrpcService>();
        svcApp.MapGrpcService<AccountPermissionProtoGrpcService>();
        await svcApp.StartAsync();

        var svcUri = new Uri(svcApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        using var svcChannel = GrpcChannel.ForAddress(svcUri);

        var ssoBuilder = WebApplication.CreateBuilder();
        ssoBuilder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Loopback, 0, o => o.Protocols = HttpProtocols.Http1);
            k.Listen(IPAddress.Loopback, 0, o => o.Protocols = HttpProtocols.Http2);
        });
        ssoBuilder.Services
            .AddHttpContextAccessor()
            .AddGrpcDefaultMode()
            .UseCorsDefaultMode()
            .UseDefaultAuthorizationMode()
            .UseDefaultAuthenticationMode()
            .UseTokenValidatorDefaultMode()
            .AddSingleton<IInterServiceTokenService>(new InterServiceTokenService(
                "NpOn-Parity-InterService-Key-Exceeds-32Chars-2026!",
                TimeSpan.FromHours(1),
                TimeSpan.FromHours(6)))
            .AddRateLimiter(options =>
            {
                options.AddPolicy("auth-strict", _ => RateLimitPartition.GetNoLimiter("test"));
            });
        ssoBuilder.Services.AddSingleton(new ProtoAcc.AuthenticationProtoService.AuthenticationProtoServiceClient(svcChannel));
        ssoBuilder.Services.AddSingleton(new ProtoAcc.AccountInfoProtoService.AccountInfoProtoServiceClient(svcChannel));
        ssoBuilder.Services.AddSingleton(new ProtoAcc.AccountGroupProtoService.AccountGroupProtoServiceClient(svcChannel));
        ssoBuilder.Services.AddSingleton(new ProtoAcc.AccountPermissionProtoService.AccountPermissionProtoServiceClient(svcChannel));
        ssoBuilder.Services.AddControllers()
            .AddApplicationPart(typeof(AccountController).Assembly)
            .AddApplicationPart(typeof(HttpCommonProgram).Assembly);

        await using var ssoApp = ssoBuilder.Build();
        ssoApp.UseRouting();
        ssoApp.UseCors("NpOnCorsPolicy");
        ssoApp.UseAuthentication();
        ssoApp.UseAuthorization();
        ssoApp.UseRateLimiter();
        ssoApp.UseGrpcServerAuth(
            requireAuth: true,
            authMode: EInterServiceAuthMode.Jwt,
            allowedIdentities: [EInterServiceIdentity.AccountService],
            protectAllNonAnonymousEndpoints: false);
        ssoApp.UseTokenValidation();
        ssoApp.UsePermissionValidation();
        ssoApp.MapControllers();
        ssoApp.MapGrpcService<SsoAccountProtoGrpcService>();
        ssoApp.MapGrpcService<AccountController>();
        await ssoApp.StartAsync();

        var ssoAddresses = ssoApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.ToArray();
        using var http = new HttpClient { BaseAddress = new Uri(ssoAddresses[0]) };
        using var ssoGrpcChannel = GrpcChannel.ForAddress(new Uri(ssoAddresses[1]));

        // 1. Finding #4: Anonymous Schema-First and Code-First gRPC Login must succeed even when UseGrpcServerAuth(requireAuth: true) is active
        var schemaClient = new ProtoSso.SsoAccountProtoService.SsoAccountProtoServiceClient(ssoGrpcChannel);
        var schemaLogin = await schemaClient.LoginAsync(new ProtoSso.AccountLoginRequest
        {
            UserName = "parity_admin",
            Password = "Parity@2026Strong!",
            AuthType = (int)EAuthentication.WebApp,
            LoginType = (int)ELoginType.Default
        });
        Assert.True(schemaLogin.Status);
        Assert.NotEmpty(schemaLogin.Model.Token);

        var codeClient = ssoGrpcChannel.CreateGrpcService<IAccountGrpcController>();
        var codeLogin = await codeClient.Login(new Controllers.NpOn.SSO.Requests.AccountLoginRequest
        {
            UserName = "parity_admin",
            Password = "Parity@2026Strong!",
            AuthType = EAuthentication.WebApp,
            LoginType = ELoginType.Default
        });
        Assert.True(codeLogin.Status);

        // 2. Unauthenticated calls to protected REST endpoints must return 401 Unauthorized
        var unauthRefresh = await http.PostAsJsonAsync("/api/Account/RefreshToken", new AccountRefreshTokenRequest
        {
            RefreshToken = schemaLogin.Model.RefreshToken,
            AuthType = EAuthentication.WebApp
        });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthRefresh.StatusCode);

        var unauthLogout = await http.PostAsJsonAsync("/api/Account/Logout", new AccountLogoutRequest());
        Assert.Equal(HttpStatusCode.Unauthorized, unauthLogout.StatusCode);

        var unauthInfo = await http.PostAsJsonAsync("/api/AccountInfo/GetAccountInfo", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthInfo.StatusCode);

        var unauthGroup = await http.PostAsJsonAsync("/api/AccountGroup/AddOrChangeGroupAndMember", new AccountGroupAddOrChangeRequest
        {
            Leader = state.SeededAccountId,
            GroupName = "Unauthorized",
            GroupTypes = [EAccountGroupType.PermissionGroup]
        });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthGroup.StatusCode);

        // 3. BUG-T5-09: RefreshToken with EXPIRED validly-signed JWT must succeed, while forged JWT must return 401
        string expiredJwt = MintJwt(state.SeededAccountId, "parity_admin", schemaLogin.Model.SessionId, EPermission.User, expiresMinutes: -10);
        using (var refreshReq = new HttpRequestMessage(HttpMethod.Post, "/api/Account/RefreshToken"))
        {
            refreshReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", expiredJwt);
            refreshReq.Content = JsonContent.Create(new AccountRefreshTokenRequest
            {
                RefreshToken = schemaLogin.Model.RefreshToken,
                AuthType = EAuthentication.WebApp,
                LoginType = ELoginType.Default
            });
            var refreshResp = await http.SendAsync(refreshReq);
            Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);
            var refreshBody = await refreshResp.Content.ReadFromJsonAsync<CommonApiResponse<AccountLoginResponseWrapper>>(JsonOptions);
            Assert.NotNull(refreshBody);
            Assert.True(refreshBody!.Status);
            Assert.NotEqual(schemaLogin.Model.SessionId, refreshBody.Data!.Model.SessionId);
        }

        string forgedJwt = expiredJwt[..^5] + "AAAAA";
        using (var forgedReq = new HttpRequestMessage(HttpMethod.Post, "/api/Account/RefreshToken"))
        {
            forgedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", forgedJwt);
            forgedReq.Content = JsonContent.Create(new AccountRefreshTokenRequest
            {
                RefreshToken = schemaLogin.Model.RefreshToken,
                AuthType = EAuthentication.WebApp
            });
            var forgedResp = await http.SendAsync(forgedReq);
            Assert.Equal(HttpStatusCode.Unauthorized, forgedResp.StatusCode);
        }

        // 4. BUG-T5-10: Non-admin AccountGroupController BOLA targeting another Leader must be rejected (403 Forbidden),
        // while targeting caller's own Leader succeeds
        Guid attackerId = Guid.NewGuid();
        Guid victimLeaderId = Guid.NewGuid();
        string nonAdminJwt = MintJwt(attackerId, "non_admin", $"sess-{Guid.NewGuid():N}", EPermission.User, expiresMinutes: 30);

        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", nonAdminJwt);
        var bolaAdd = await http.PostAsJsonAsync("/api/AccountGroup/AddOrChangeGroupAndMember", new AccountGroupAddOrChangeRequest
        {
            Leader = victimLeaderId,
            GroupName = "Hijack",
            GroupTypes = [EAccountGroupType.PermissionGroup]
        });
        Assert.Equal(HttpStatusCode.Forbidden, bolaAdd.StatusCode);
        var bolaAddBody = await bolaAdd.Content.ReadFromJsonAsync<CommonApiResponse<string>>(JsonOptions);
        Assert.False(bolaAddBody!.Status);
        Assert.Equal(EErrorCode.PermissionDeny, bolaAddBody.ErrorCode);

        var bolaCopy = await http.PostAsJsonAsync("/api/AccountGroup/GroupCopy", new AccountGroupCopyRequest
        {
            GroupIdNeedCopy = state.SeededGroupId,
            Components = [new AccountGroupCopyComponentRequest { Leader = victimLeaderId, GroupName = "HijackCopy", GroupTypes = [EAccountGroupType.PermissionGroup] }]
        });
        Assert.Equal(HttpStatusCode.Forbidden, bolaCopy.StatusCode);

        var bolaDel = await http.PostAsJsonAsync("/api/AccountGroup/DeleteGroupOrMember", new AccountGroupDeleteRequest
        {
            GroupId = state.SeededGroupId,
            Leader = victimLeaderId,
            GroupName = "HijackDel"
        });
        Assert.Equal(HttpStatusCode.Forbidden, bolaDel.StatusCode);

        var selfDel = await http.PostAsJsonAsync("/api/AccountGroup/DeleteGroupOrMember", new AccountGroupDeleteRequest
        {
            GroupId = state.SeededGroupId,
            Leader = attackerId,
            GroupName = "SelfGroup"
        });
        Assert.Equal(HttpStatusCode.OK, selfDel.StatusCode);

        // 5. BUG-T5-11: AccountGroupController.GroupCopy & AccountGroupService.GroupCopy source-group BOLA enforcement
        Guid victimGroupId = Guid.CreateVersion7();
        Guid victimMemberId = Guid.CreateVersion7();
        groupAdapter.Seed(victimGroupId, victimLeaderId, victimMemberId, "Victim Private Group");
        recordingGroupPg.MergedGroups.Clear();

        // 5a. Attacker authenticated as EPermission.User sets Components[0].Leader = attackerId, targeting victimGroupId -> MUST be 403 Forbidden + 0 rows merged
        var bolaSourceCopy = await http.PostAsJsonAsync("/api/AccountGroup/GroupCopy", new AccountGroupCopyRequest
        {
            GroupIdNeedCopy = victimGroupId,
            Components =
            [
                new AccountGroupCopyComponentRequest
                {
                    Leader = attackerId,
                    GroupName = "stolen",
                    GroupTypes = [EAccountGroupType.PermissionGroup]
                }
            ]
        });
        Assert.Equal(HttpStatusCode.Forbidden, bolaSourceCopy.StatusCode);
        var bolaSourceCopyBody = await bolaSourceCopy.Content.ReadFromJsonAsync<CommonApiResponse<string>>(JsonOptions);
        Assert.NotNull(bolaSourceCopyBody);
        Assert.False(bolaSourceCopyBody!.Status);
        Assert.Equal(EErrorCode.PermissionDeny, bolaSourceCopyBody.ErrorCode);
        Assert.Empty(recordingGroupPg.MergedGroups);

        // 5b. Legitimate source-group Leader (non-admin) copying own victimGroupId -> MUST succeed (200 OK)
        string ownerJwt = MintJwt(victimLeaderId, "victim_owner", $"sess-{Guid.NewGuid():N}", EPermission.User, expiresMinutes: 30);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerJwt);
        var ownerCopy = await http.PostAsJsonAsync("/api/AccountGroup/GroupCopy", new AccountGroupCopyRequest
        {
            GroupIdNeedCopy = victimGroupId,
            Components =
            [
                new AccountGroupCopyComponentRequest
                {
                    Leader = victimLeaderId,
                    GroupName = "owner-copy",
                    GroupTypes = [EAccountGroupType.PermissionGroup]
                }
            ]
        });
        Assert.Equal(HttpStatusCode.OK, ownerCopy.StatusCode);
        var ownerCopyBody = await ownerCopy.Content.ReadFromJsonAsync<CommonApiResponse<string>>(JsonOptions);
        Assert.True(ownerCopyBody!.Status);
        Assert.Contains(recordingGroupPg.MergedGroups, g => g.Leader == victimLeaderId && g.Member == victimMemberId);

        // 5c. Administrator copying victimGroupId into admin's group -> MUST succeed (200 OK)
        recordingGroupPg.MergedGroups.Clear();
        Guid adminId = Guid.CreateVersion7();
        string adminJwt = MintJwt(adminId, "sys_admin", $"sess-{Guid.NewGuid():N}", EPermission.Administrator, expiresMinutes: 30);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
        var adminCopy = await http.PostAsJsonAsync("/api/AccountGroup/GroupCopy", new AccountGroupCopyRequest
        {
            GroupIdNeedCopy = victimGroupId,
            Components =
            [
                new AccountGroupCopyComponentRequest
                {
                    Leader = adminId,
                    GroupName = "admin-copy",
                    GroupTypes = [EAccountGroupType.PermissionGroup]
                }
            ]
        });
        Assert.Equal(HttpStatusCode.OK, adminCopy.StatusCode);
        var adminCopyBody = await adminCopy.Content.ReadFromJsonAsync<CommonApiResponse<string>>(JsonOptions);
        Assert.True(adminCopyBody!.Status);
        Assert.Contains(recordingGroupPg.MergedGroups, g => g.Leader == adminId && g.Member == victimMemberId);

        // 5d. Direct AccountGroupService.GroupCopy: omitted RequesterLeader remains backward-compatible,
        // while explicit non-admin RequesterLeader != source.Leader fails with EErrorCode.PermissionDeny
        var directGroupSvc = new AccountGroupService(
            recordingGroupPg,
            groupAdapter,
            NullLogger<CommonService>.Instance);

        recordingGroupPg.MergedGroups.Clear();
        var directBolaRes = await directGroupSvc.GroupCopy(new AccountGroupCopyCommand
        {
            GroupIdNeedCopy = victimGroupId,
            RequesterLeader = attackerId,
            IsAdmin = false,
            Components =
            [
                new AccountGroupCopyComponentCommand
                {
                    Leader = attackerId,
                    GroupName = "direct-stolen",
                    GroupTypes = [EAccountGroupType.PermissionGroup]
                }
            ]
        });
        Assert.False(directBolaRes.Status);
        Assert.Equal(EErrorCode.PermissionDeny, directBolaRes.ErrorCode);
        Assert.Empty(recordingGroupPg.MergedGroups);

        var directInternalRes = await directGroupSvc.GroupCopy(new AccountGroupCopyCommand
        {
            GroupIdNeedCopy = victimGroupId,
            Components =
            [
                new AccountGroupCopyComponentCommand
                {
                    Leader = adminId,
                    GroupName = "internal-copy",
                    GroupTypes = [EAccountGroupType.PermissionGroup]
                }
            ]
        });
        Assert.True(directInternalRes.Status);
        Assert.Contains(recordingGroupPg.MergedGroups, g => g.Leader == adminId && g.Member == victimMemberId);

        // 6. BUG-T5-10: Real AccountGroupService.GroupAddOrChange with unknown GroupId when adapter returns []
        var realGroupSvc = new AccountGroupService(
            new DummyPgForMigration(),
            new EmptyAccountGroupStorageAdapter(),
            NullLogger<CommonService>.Instance);
        var missingGroupRes = await realGroupSvc.GroupAddOrChange(new AccountGroupAddOrChangeCommand
        {
            GroupId = Guid.NewGuid(),
            Leader = attackerId,
            GroupName = "Missing",
            GroupTypes = [EAccountGroupType.PermissionGroup]
        });
        Assert.False(missingGroupRes.Status);
        Assert.Contains("AccountGroup Invalid", missingGroupRes.ErrorMessages ?? []);
    }

    [Fact]
    [Trait("Category", "IntegrationInProc")]
    public async Task AccountGroup_MultiPageGroupCopy_MixedLeaderRejectedAtomically_And_SingleLeaderSharesOneGroupId()
    {
        AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);
        EnsureParityConfigsInitialized();

        const int pageOneRowCount = 300;
        const int multiPageTotalRows = 301;
        const int expectedCopiedRowsWithHeader = 302;

        var state = new ParityStateStore();
        var recordingGroupPg = new RecordingAccountGroupPostgresWrapper();
        var groupAdapter = new InMemoryAccountGroupStorageAdapter();

        var svcBuilder = WebApplication.CreateBuilder();
        svcBuilder.WebHost.ConfigureKestrel(k =>
            k.Listen(IPAddress.Loopback, 0, o => o.Protocols = HttpProtocols.Http2));
        svcBuilder.Services.AddGrpcDefaultMode();
        svcBuilder.Services.AddSingleton(state);
        svcBuilder.Services.AddSingleton<IAuthenticationService>(sp => new ParityAuthenticationService(sp.GetRequiredService<ParityStateStore>()));
        svcBuilder.Services.AddSingleton<IAccountInfoService>(sp => new ParityAccountInfoService(sp.GetRequiredService<ParityStateStore>()));
        svcBuilder.Services.AddSingleton<IAccountGroupService>(_ => new AccountGroupService(
            recordingGroupPg,
            groupAdapter,
            NullLogger<CommonService>.Instance));
        svcBuilder.Services.AddSingleton<IAccountPermissionService>(sp => new ParityAccountPermissionService(sp.GetRequiredService<ParityStateStore>()));

        await using var svcApp = svcBuilder.Build();
        svcApp.MapGrpcService<AuthenticationProtoGrpcService>();
        svcApp.MapGrpcService<AccountInfoProtoGrpcService>();
        svcApp.MapGrpcService<AccountGroupProtoGrpcService>();
        svcApp.MapGrpcService<AccountPermissionProtoGrpcService>();
        await svcApp.StartAsync();

        var svcUri = new Uri(svcApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        using var svcChannel = GrpcChannel.ForAddress(svcUri);

        var ssoBuilder = WebApplication.CreateBuilder();
        ssoBuilder.WebHost.ConfigureKestrel(k =>
            k.Listen(IPAddress.Loopback, 0, o => o.Protocols = HttpProtocols.Http1));
        ssoBuilder.Services
            .AddHttpContextAccessor()
            .AddGrpcDefaultMode()
            .UseCorsDefaultMode()
            .UseDefaultAuthorizationMode()
            .UseDefaultAuthenticationMode()
            .UseTokenValidatorDefaultMode()
            .AddRateLimiter(options =>
            {
                options.AddPolicy("auth-strict", _ => RateLimitPartition.GetNoLimiter("test"));
            });
        ssoBuilder.Services.AddSingleton(new ProtoAcc.AuthenticationProtoService.AuthenticationProtoServiceClient(svcChannel));
        ssoBuilder.Services.AddSingleton(new ProtoAcc.AccountInfoProtoService.AccountInfoProtoServiceClient(svcChannel));
        ssoBuilder.Services.AddSingleton(new ProtoAcc.AccountGroupProtoService.AccountGroupProtoServiceClient(svcChannel));
        ssoBuilder.Services.AddSingleton(new ProtoAcc.AccountPermissionProtoService.AccountPermissionProtoServiceClient(svcChannel));
        ssoBuilder.Services.AddControllers()
            .AddApplicationPart(typeof(AccountController).Assembly)
            .AddApplicationPart(typeof(HttpCommonProgram).Assembly);

        await using var ssoApp = ssoBuilder.Build();
        ssoApp.UseRouting();
        ssoApp.UseCors("NpOnCorsPolicy");
        ssoApp.UseAuthentication();
        ssoApp.UseAuthorization();
        ssoApp.UseRateLimiter();
        ssoApp.UseTokenValidation();
        ssoApp.UsePermissionValidation();
        ssoApp.MapControllers();
        await ssoApp.StartAsync();

        var ssoHttpUri = new Uri(ssoApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        using var http = new HttpClient { BaseAddress = ssoHttpUri };

        Guid attackerId = Guid.CreateVersion7();
        Guid victimLeaderId = Guid.CreateVersion7();

        // 1. Seed 301-row mixed-leader group: 300 rows (page 0) owned by attackerId, 1 row (page 1) owned by victimLeaderId.
        Guid mixedGroupId = Guid.CreateVersion7();
        for (int i = 0; i < pageOneRowCount; i++)
        {
            groupAdapter.Seed(mixedGroupId, attackerId, Guid.CreateVersion7(), "Mixed Page0 Attacker");
        }
        groupAdapter.Seed(mixedGroupId, victimLeaderId, Guid.CreateVersion7(), "Mixed Page1 Victim");

        string attackerJwt = MintJwt(attackerId, "attacker_user", $"sess-{Guid.NewGuid():N}", EPermission.User, expiresMinutes: 30);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", attackerJwt);

        recordingGroupPg.MergedGroups.Clear();
        var mixedCopyResp = await http.PostAsJsonAsync("/api/AccountGroup/GroupCopy", new AccountGroupCopyRequest
        {
            GroupIdNeedCopy = mixedGroupId,
            Components =
            [
                new AccountGroupCopyComponentRequest
                {
                    Leader = attackerId,
                    GroupName = "mixed-copy-attempt",
                    GroupTypes = [EAccountGroupType.PermissionGroup]
                }
            ]
        });

        Assert.Equal(HttpStatusCode.Forbidden, mixedCopyResp.StatusCode);
        var mixedCopyBody = await mixedCopyResp.Content.ReadFromJsonAsync<CommonApiResponse<string>>(JsonOptions);
        Assert.NotNull(mixedCopyBody);
        Assert.False(mixedCopyBody!.Status);
        Assert.Equal(EErrorCode.PermissionDeny, mixedCopyBody.ErrorCode);
        Assert.Empty(recordingGroupPg.MergedGroups);

        // 2. Seed 301-row single-leader group (Leader = victimLeaderId) -> GroupCopy by victimLeaderId must produce 302 rows sharing 1 distinct GroupId.
        Guid singleLeaderGroupId = Guid.CreateVersion7();
        var seededMembers = new List<Guid>(multiPageTotalRows);
        for (int i = 0; i < multiPageTotalRows; i++)
        {
            Guid memberId = Guid.CreateVersion7();
            seededMembers.Add(memberId);
            groupAdapter.Seed(singleLeaderGroupId, victimLeaderId, memberId, "Single Leader Large Group");
        }

        string victimJwt = MintJwt(victimLeaderId, "victim_owner", $"sess-{Guid.NewGuid():N}", EPermission.User, expiresMinutes: 30);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", victimJwt);

        recordingGroupPg.MergedGroups.Clear();
        var singleCopyResp = await http.PostAsJsonAsync("/api/AccountGroup/GroupCopy", new AccountGroupCopyRequest
        {
            GroupIdNeedCopy = singleLeaderGroupId,
            Components =
            [
                new AccountGroupCopyComponentRequest
                {
                    Leader = victimLeaderId,
                    GroupName = "single-leader-copy",
                    GroupTypes = [EAccountGroupType.PermissionGroup]
                }
            ]
        });

        Assert.Equal(HttpStatusCode.OK, singleCopyResp.StatusCode);
        var singleCopyBody = await singleCopyResp.Content.ReadFromJsonAsync<CommonApiResponse<string>>(JsonOptions);
        Assert.NotNull(singleCopyBody);
        Assert.True(singleCopyBody!.Status);
        Assert.Equal(expectedCopiedRowsWithHeader, recordingGroupPg.MergedGroups.Count);
        Assert.Single(recordingGroupPg.MergedGroups.Select(g => g.GroupId).Distinct());
        Assert.All(recordingGroupPg.MergedGroups, g => Assert.Equal(victimLeaderId, g.Leader));

        // 3. Cross-page MemberExcludes (targeting page 1 member at index 300) + MemberAdds on 301-row group
        recordingGroupPg.MergedGroups.Clear();
        Guid excludedPage1Member = seededMembers[pageOneRowCount];
        Guid addedMember = Guid.CreateVersion7();
        var deltaCopyResp = await http.PostAsJsonAsync("/api/AccountGroup/GroupCopy", new AccountGroupCopyRequest
        {
            GroupIdNeedCopy = singleLeaderGroupId,
            Components =
            [
                new AccountGroupCopyComponentRequest
                {
                    Leader = victimLeaderId,
                    GroupName = "single-leader-delta-copy",
                    MemberExcludes = [excludedPage1Member],
                    MemberAdds = [addedMember],
                    GroupTypes = [EAccountGroupType.PermissionGroup]
                }
            ]
        });

        Assert.Equal(HttpStatusCode.OK, deltaCopyResp.StatusCode);
        Assert.Equal(expectedCopiedRowsWithHeader, recordingGroupPg.MergedGroups.Count);
        Assert.Single(recordingGroupPg.MergedGroups.Select(g => g.GroupId).Distinct());
        Assert.DoesNotContain(recordingGroupPg.MergedGroups, g => g.Member == excludedPage1Member);
        Assert.Contains(recordingGroupPg.MergedGroups, g => g.Member == addedMember);
    }

    [Fact]
    public async Task AccountGroupService_NullRepositoryResult_MustReturnFailureStatus_NotSilentSuccess()
    {
        var nullReturningPg = new RecordingAccountGroupPostgresWrapper
        {
            ReturnNullOnMerge = true,
            ReturnNullOnDelete = true
        };
        var groupAdapter = new InMemoryAccountGroupStorageAdapter();
        Guid leaderId = Guid.CreateVersion7();
        Guid existingGroupId = Guid.CreateVersion7();
        groupAdapter.Seed(existingGroupId, leaderId, Guid.CreateVersion7(), "Null-Result Source Group");

        var svc = new AccountGroupService(nullReturningPg, groupAdapter, NullLogger<CommonService>.Instance);

        var copyRes = await svc.GroupCopy(new AccountGroupCopyCommand
        {
            GroupIdNeedCopy = existingGroupId,
            RequesterLeader = leaderId,
            Components =
            [
                new AccountGroupCopyComponentCommand
                {
                    Leader = leaderId,
                    GroupName = "Copied Group",
                    GroupTypes = [EAccountGroupType.PermissionGroup]
                }
            ]
        });
        Assert.False(copyRes.Status);

        var addRes = await svc.GroupAddOrChange(new AccountGroupAddOrChangeCommand
        {
            GroupId = null,
            Leader = leaderId,
            GroupName = "New Group",
            GroupTypes = [EAccountGroupType.PermissionGroup]
        });
        Assert.False(addRes.Status);

        var deleteRes = await svc.GroupOrMemberDelete(new AccountGroupDeleteCommand
        {
            GroupId = existingGroupId,
            Leader = leaderId,
            Members = [Guid.CreateVersion7()]
        });
        Assert.False(deleteRes.Status);
    }

    [Fact]
    public async Task CassandraMigration_TransferTable_IsVirtual_And_AccumulatesTotalRow_AcrossEmptyMultiRowAndPartialFailure()
    {
        var method = typeof(CassandraMigration).GetMethod(nameof(CassandraMigration.TransferTable));
        Assert.NotNull(method);
        Assert.True(method!.IsVirtual, "CassandraMigration.TransferTable() must be virtual.");

        // 1. Subclass override invoked through CassandraMigrationProtoGrpcService
        var overrideStub = new OverriddenCassandraMigration(new DummyPgForMigration(), new DummyCassForMigration());
        var protoGrpc = new CassandraMigrationProtoGrpcService(overrideStub);
        var overrideReply = await protoGrpc.TransferTable(new ProtoMig.MigrationTransferTableCommand(), null!);
        Assert.True(overrideStub.WasOverriddenCalled);
        Assert.True(overrideReply.Status);
        Assert.Equal(77, overrideReply.TotalRow);

        // 2. Empty source -> TotalRow == 0
        var emptyMig = new CassandraMigration(
            new ConfigurablePgForMigration(rowsPerTable: 0),
            new ConfigurableCassForMigration(),
            NullLogger<CommonService>.Instance);
        var emptyRes = await emptyMig.TransferTable();
        Assert.True(emptyRes.Status);
        Assert.Equal(0, emptyRes.TotalRow);

        // 3. Multi-row source (2 rows x 3 tables = 6) -> TotalRow == 6
        var multiMig = new CassandraMigration(
            new ConfigurablePgForMigration(rowsPerTable: 2),
            new ConfigurableCassForMigration(),
            NullLogger<CommonService>.Instance);
        var multiRes = await multiMig.TransferTable();
        Assert.True(multiRes.Status);
        Assert.Equal(6, multiRes.TotalRow);

        // 4. Partial failure on 2nd table retains 2 rows written from 1st table
        var partialFailCass = new ConfigurableCassForMigration(failOnTable: "acc_srv_account_address");
        var partialMig = new CassandraMigration(
            new ConfigurablePgForMigration(rowsPerTable: 2),
            partialFailCass,
            NullLogger<CommonService>.Instance);
        var partialRes = await partialMig.TransferTable();
        Assert.False(partialRes.Status);
        Assert.Equal(2, partialRes.TotalRow);
    }

    [Fact]
    public void KafkaAndRabbitMqComponents_OmittedConfigFallback_And_ConfiguredOverride()
    {
        var allAppFields = typeof(EApplicationConfiguration)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        var snapshot = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in allAppFields)
        {
            var enumVal = (EApplicationConfiguration)field.GetValue(null)!;
            var display = field.GetCustomAttributes(typeof(System.ComponentModel.DataAnnotations.DisplayAttribute), false)
                .OfType<System.ComponentModel.DataAnnotations.DisplayAttribute>()
                .FirstOrDefault();
            string key = display?.GetName() ?? field.Name;
            string? val = enumVal.GetAppSettingConfig();
            if (!string.IsNullOrEmpty(val))
                snapshot[key] = val;
        }

        try
        {
            var omittedDict = new Dictionary<string, string?>(snapshot, StringComparer.OrdinalIgnoreCase);
            omittedDict.Remove("KafkaTopicName");
            omittedDict.Remove("RabbitMqExchangeName");
            new ConfigurationBuilder().AddInMemoryCollection(omittedDict).Build().ReloadConfigs(typeof(EApplicationConfiguration));

            var kafkaFallback = new KafkaComponent<AccountSaveLoginEvent>();
            Assert.Equal("Events", kafkaFallback.TopicName);
            Assert.Equal("Events.AccountSaveLoginEvent", kafkaFallback.RoutingKey);

            var rabbitFallback = new RabbitMqComponent<AccountSaveLoginEvent>();
            Assert.Equal("Events", rabbitFallback.ExchangeName);
            Assert.Equal("Events.AccountSaveLoginEvent", rabbitFallback.RoutingKey);

            var overrideDict = new Dictionary<string, string?>(omittedDict, StringComparer.OrdinalIgnoreCase)
            {
                ["KafkaTopicName"] = "custom.kafka.topic",
                ["RabbitMqExchangeName"] = "custom.rmq.exchange"
            };
            new ConfigurationBuilder().AddInMemoryCollection(overrideDict).Build().ReloadConfigs(typeof(EApplicationConfiguration));

            var kafkaOverride = new KafkaComponent<AccountSaveLoginEvent>();
            Assert.Equal("custom.kafka.topic", kafkaOverride.TopicName);
            Assert.Equal("custom.kafka.topic.AccountSaveLoginEvent", kafkaOverride.RoutingKey);

            var rabbitOverride = new RabbitMqComponent<AccountSaveLoginEvent>();
            Assert.Equal("custom.rmq.exchange", rabbitOverride.ExchangeName);
            Assert.Equal("custom.rmq.exchange.AccountSaveLoginEvent", rabbitOverride.RoutingKey);

            // BUG-T5-12: Whitespace-only values must be ignored by ReloadConfigs (fallback to namespace)
            // and must NOT block subsequent InitConfigs from populating the keys.
            var whitespaceDict = new Dictionary<string, string?>(omittedDict, StringComparer.OrdinalIgnoreCase)
            {
                ["KafkaTopicName"] = "   ",
                ["RabbitMqExchangeName"] = "\t  "
            };
            new ConfigurationBuilder().AddInMemoryCollection(whitespaceDict).Build().ReloadConfigs(typeof(EApplicationConfiguration));

            var kafkaWhitespace = new KafkaComponent<AccountSaveLoginEvent>();
            Assert.Equal("Events", kafkaWhitespace.TopicName);
            Assert.Equal("Events.AccountSaveLoginEvent", kafkaWhitespace.RoutingKey);

            var rabbitWhitespace = new RabbitMqComponent<AccountSaveLoginEvent>();
            Assert.Equal("Events", rabbitWhitespace.ExchangeName);
            Assert.Equal("Events.AccountSaveLoginEvent", rabbitWhitespace.RoutingKey);

            var initAfterWhitespaceDict = new Dictionary<string, string?>(omittedDict, StringComparer.OrdinalIgnoreCase)
            {
                ["KafkaTopicName"] = "init.after.whitespace.topic",
                ["RabbitMqExchangeName"] = "init.after.whitespace.exchange"
            };
            new ConfigurationBuilder().AddInMemoryCollection(initAfterWhitespaceDict).Build().InitConfigs(typeof(EApplicationConfiguration));

            var kafkaAfterWhitespace = new KafkaComponent<AccountSaveLoginEvent>();
            Assert.Equal("init.after.whitespace.topic", kafkaAfterWhitespace.TopicName);
            Assert.Equal("init.after.whitespace.topic.AccountSaveLoginEvent", kafkaAfterWhitespace.RoutingKey);

            var rabbitAfterWhitespace = new RabbitMqComponent<AccountSaveLoginEvent>();
            Assert.Equal("init.after.whitespace.exchange", rabbitAfterWhitespace.ExchangeName);
            Assert.Equal("init.after.whitespace.exchange.AccountSaveLoginEvent", rabbitAfterWhitespace.RoutingKey);
        }
        finally
        {
            new ConfigurationBuilder().AddInMemoryCollection(snapshot).Build().ReloadConfigs(typeof(EApplicationConfiguration));
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "IntegrationLive")]
    [Trait("Category", "IntegrationPostgres")]
    public async Task LiveSsoAndAccountService_FullSignupLoginParity_AgainstLivePostgres_ShouldMatchEveryField()
    {
        AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);
        EnsureParityConfigsInitialized();

        string pgConnStr = LiveTestEndpoints.PostgresAccountConnStr;
        await LiveTestEndpoints.EnsurePostgresV001SchemaAsync(pgConnStr);

        var pgFactory = new PostgresFactoryWrapper(pgConnStr, new ObjectPoolStore(), connectionNumber: 8, isUseCaching: false);
        var liveAuth = new AuthenticationService(
            pgFactory,
            new LiveParityAuthStorageAdapter(pgFactory),
            new NoOpZmq(),
            new ParityAccountPermissionService(new ParityStateStore()),
            new NoOpRedis(),
            rabbitMqProducer: null,
            NullLogger<CommonService>.Instance);

        var svcBuilder = WebApplication.CreateBuilder();
        svcBuilder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, o => o.Protocols = HttpProtocols.Http2));
        svcBuilder.Services.AddGrpcDefaultMode();
        svcBuilder.Services.AddSingleton<IAuthenticationService>(liveAuth);
        svcBuilder.Services.AddSingleton<IAccountPermissionService>(new ParityAccountPermissionService(new ParityStateStore()));

        await using var svcApp = svcBuilder.Build();
        svcApp.MapGrpcService<AuthenticationProtoGrpcService>();
        await svcApp.StartAsync();

        var svcUri = new Uri(svcApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        using var svcChannel = GrpcChannel.ForAddress(svcUri);

        var ssoBuilder = WebApplication.CreateBuilder();
        ssoBuilder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Loopback, 0, o => o.Protocols = HttpProtocols.Http1);
            k.Listen(IPAddress.Loopback, 0, o => o.Protocols = HttpProtocols.Http2);
        });
        ssoBuilder.Services
            .AddHttpContextAccessor()
            .AddGrpcDefaultMode()
            .UseCorsDefaultMode()
            .UseDefaultAuthorizationMode()
            .UseDefaultAuthenticationMode()
            .UseTokenValidatorDefaultMode()
            .AddRateLimiter(options => options.AddPolicy("auth-strict", _ => RateLimitPartition.GetNoLimiter("live-test")));
        ssoBuilder.Services.AddSingleton(new ProtoAcc.AuthenticationProtoService.AuthenticationProtoServiceClient(svcChannel));
        ssoBuilder.Services.AddSingleton(new ProtoAcc.AccountPermissionProtoService.AccountPermissionProtoServiceClient(svcChannel));
        ssoBuilder.Services.AddControllers()
            .AddApplicationPart(typeof(AccountController).Assembly)
            .AddApplicationPart(typeof(HttpCommonProgram).Assembly);

        await using var ssoApp = ssoBuilder.Build();
        ssoApp.UseRouting();
        ssoApp.UseCors("NpOnCorsPolicy");
        ssoApp.UseAuthentication();
        ssoApp.UseAuthorization();
        ssoApp.UseRateLimiter();
        ssoApp.UseTokenValidation();
        ssoApp.UsePermissionValidation();
        ssoApp.MapControllers();
        ssoApp.MapGrpcService<AccountController>();
        await ssoApp.StartAsync();

        var ssoAddrs = ssoApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.ToArray();
        var ssoHttpUri = new Uri(ssoAddrs[0]);
        var ssoGrpcUri = new Uri(ssoAddrs[1]);
        using var http = new HttpClient { BaseAddress = ssoHttpUri };
        using var ssoGrpc = GrpcChannel.ForAddress(ssoGrpcUri);

        string suffix = Guid.NewGuid().ToString("N")[..10];
        string user = $"livepar_{suffix}";
        string rawPwd = "LiveParity@2026!";
        Guid? accountId = null;
        var sessionIds = new List<string>();

        try
        {
            var signupResp = await (await http.PostAsJsonAsync("/api/Account/Signup", new AccountSignupRequest
            {
                UserName = user,
                Password = rawPwd,
                FullName = "Live Parity User",
                Email = $"{user}@npon.vn",
                PhoneNumber = $"09{Random.Shared.Next(10000000, 99999999)}",
                AuthType = EAuthentication.WebApp
            })).Content.ReadFromJsonAsync<CommonApiResponse<AccountLoginResponseWrapper>>(JsonOptions);

            Assert.True(signupResp!.Status, string.Join(";", signupResp.ErrorMessages ?? []));
            var signupModel = signupResp.Data!.Model;
            accountId = signupModel.AccountId;
            sessionIds.Add(signupModel.SessionId);

            // Code-First gRPC Login via NpOn.SSO against live Postgres
            var codeFirstClient = ssoGrpc.CreateGrpcService<IAccountGrpcController>();
            var grpcLogin = await codeFirstClient.Login(new Controllers.NpOn.SSO.Requests.AccountLoginRequest
            {
                UserName = user,
                Password = rawPwd,
                AuthType = EAuthentication.WebApp
            });
            Assert.True(grpcLogin.Status, string.Join(";", grpcLogin.ErrorMessages ?? []));
            sessionIds.Add(grpcLogin.Data!.Model.SessionId);

            FieldParityAssert.AssertEqualByProperties(signupModel, grpcLogin.Data.Model, "CreatedAt", "SessionId", "Token", "RefreshToken");

            // Verify live Postgres acc_srv_account row matches Signup fields
            await using var conn = new NpgsqlConnection(pgConnStr);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand("SELECT username, full_name, email FROM public.acc_srv_account WHERE id = @id;", conn);
            cmd.Parameters.AddWithValue("id", accountId.Value);
            await using var reader = await cmd.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(user, reader.GetString(0));
            Assert.Equal("Live Parity User", reader.GetString(1));
            Assert.Equal($"{user}@npon.vn", reader.GetString(2));
        }
        finally
        {
            await using var conn = new NpgsqlConnection(pgConnStr);
            await conn.OpenAsync();
            await using var cleanup = new NpgsqlCommand("""
                DELETE FROM public.acc_srv_account_login WHERE session_id = ANY(@sids);
                DELETE FROM public.saga_outbox WHERE entity_key = ANY(@sids);
                DELETE FROM public.acc_srv_account WHERE id = @id;
                """, conn);
            cleanup.Parameters.AddWithValue("sids", sessionIds.ToArray());
            cleanup.Parameters.AddWithValue("id", accountId ?? Guid.Empty);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public void FieldParityAssert_DisjointOrMissingProperties_MustFailExplicitly()
    {
        FieldParityAssert.AssertEqualByProperties(
            new ParitySampleExpected { Id = 1, Name = "Ok", IgnoredProp = "A" },
            new ParitySampleSame { Id = 1, Name = "Ok" },
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { nameof(ParitySampleExpected.IgnoredProp) });

        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
            FieldParityAssert.AssertEqualByProperties(
                new ParityDisjointA { ExpectedOnlyA = 1, ExpectedOnlyB = "x" },
                new ParityDisjointB { ActualOnlyX = 1, ActualOnlyY = "x" }));

        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
            FieldParityAssert.AssertEqualByProperties(
                new ParitySampleExpected { Id = 1, Name = "Ok", IgnoredProp = "A" },
                new ParitySampleSame { Id = 1, Name = "Ok" }));

        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
            FieldParityAssert.AssertEqualByProperties(
                new ParityEmptyExpected(),
                new ParityEmptyExpected()));
    }

    private sealed class ParitySampleExpected
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string IgnoredProp { get; set; } = string.Empty;
    }

    private sealed class ParitySampleSame
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    private sealed class ParityDisjointA
    {
        public int ExpectedOnlyA { get; set; }
        public string ExpectedOnlyB { get; set; } = string.Empty;
    }

    private sealed class ParityDisjointB
    {
        public int ActualOnlyX { get; set; }
        public string ActualOnlyY { get; set; } = string.Empty;
    }

    private sealed class ParityEmptyExpected;

    private sealed class AccountInfoGetWrapper
    {
        public AccountInfoDetailOutputModel? Model { get; set; }
    }

    private sealed class ParityStateStore
    {
        public Guid SeededAccountId { get; } = Guid.CreateVersion7();
        public Guid SeededGroupId { get; } = Guid.CreateVersion7();
        public Guid CountryId { get; } = Guid.CreateVersion7();
        public Guid ProvinceId { get; } = Guid.CreateVersion7();
        public Guid DistrictId { get; } = Guid.CreateVersion7();
        public Guid WardId { get; } = Guid.CreateVersion7();
        public Dictionary<string, AccountLoginRModel> LoginsBySession { get; } = new(StringComparer.Ordinal);
        public TrackerLogAddCommand? LastPushedTrackerLog { get; set; }

        public AccountInfoDetailOutputModel ExpectedInfoDetail => new()
        {
            Id = SeededAccountId,
            AccountId = SeededAccountId,
            CountryId = CountryId,
            ProvinceId = ProvinceId,
            DistrictId = DistrictId,
            WardId = WardId,
            FullName = "Dr. Parity Updated",
            Gender = EAccountGender.Male,
            Address = "100 Medical Way",
            Occupation = "Cardiologist",
            MaritalStatus = "Married",
            Bio = "Parity Bio",
            Website = "https://npon.vn",
            SocialLinks = "@parity",
            IdentificationNumber = "012345678912",
            PassportNumber = "P99887766",
            TaxCode = "0312345678",
            CompanyName = "NpOn Med",
            CompanyAddress = "100 Medical Way",
            Status = 1
        };
    }

    private sealed class ParityAuthenticationService(ParityStateStore state) : IAuthenticationService
    {
        public Task<CommonResponse<AccountLoginRModel>> Signup(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands.AccountSignupCommand command)
            => Task.FromResult(BuildLoginResponse(command.FullName, "0901234567", command.Email, command.AuthType, command.LoginType ?? ELoginType.Default));

        public Task<CommonResponse<bool>> ChangeAccountStatus(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands.AccountSetStatusCommand command)
            => Task.FromResult(SuccessBool());

        public Task<CommonResponse<bool>> ChangeAccountPassword(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands.AccountChangePasswordCommand command)
            => Task.FromResult(SuccessBool());

        public Task<CommonResponse<AccountLoginRModel>> Login(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries.AccountLoginQuery query)
            => Task.FromResult(BuildLoginResponse("Parity Admin User", "0901234567", query.Email ?? "parity_admin@npon.vn", query.AuthType, query.LoginType ?? ELoginType.Default));

        public Task<CommonResponse<AccountLoginRModel>> RefreshToken(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries.AccountRefreshTokenQuery query)
            => Task.FromResult(BuildLoginResponse("Parity Admin User", "0901234567", "parity_admin@npon.vn", query.AuthType, query.LoginType ?? ELoginType.Default));

        public Task<CommonResponse<AccountLoginRModel>> GetLogonTokenBySessionId(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries.AccountGetLogonInfoBySessionIdQuery query)
        {
            var resp = new CommonResponse<AccountLoginRModel>();
            if (state.LoginsBySession.TryGetValue(query.SessionId, out var model))
            {
                resp.Data = model;
                resp.SetSuccess();
            }
            else
            {
                resp.SetFail("Session not found");
            }
            return Task.FromResult(resp);
        }

        public Task<CommonResponse<bool>> IsValidLogonPermissionExceptionControllers(AccountPermissionExceptionCachingCheckValidQuery query)
            => Task.FromResult(SuccessBool());

        public Task<CommonResponse<string>> LogOut(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries.AccountLogoutQuery query)
        {
            var resp = new CommonResponse<string> { Data = "Logout successful" };
            resp.SetSuccess();
            return Task.FromResult(resp);
        }

        public Task<CommonResponse> SaveLogin(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Events.AccountSaveLoginEvent @event)
        {
            var r = new CommonResponse();
            r.SetSuccess();
            return Task.FromResult(r);
        }

        public Task<CommonResponse> SaveLogout(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Events.AccountSaveLogoutEvent @event)
        {
            var r = new CommonResponse();
            r.SetSuccess();
            return Task.FromResult(r);
        }

        private CommonResponse<AccountLoginRModel> BuildLoginResponse(string fullName, string phone, string email, EAuthentication authType, ELoginType loginType)
        {
            string sessionId = $"sess-{Guid.NewGuid():N}";
            string token = MintJwt(state.SeededAccountId, "parity_admin", sessionId, EPermission.Administrator);
            var model = new AccountLoginRModel
            {
                AccountId = state.SeededAccountId,
                UserName = "parity_admin",
                Password = "redacted",
                FullName = fullName,
                PhoneNumber = phone,
                Email = email,
                AvatarUrl = "https://npon.vn/avatar.png",
                AuthType = authType,
                LoginType = loginType,
                Permission = EPermission.Administrator,
                SessionId = sessionId,
                Token = token,
                RefreshToken = Guid.NewGuid().ToString("N"),
                TokenStatus = ETokenStatus.Active,
                MinuteExpire = 60,
                CreatedAt = DateTime.UtcNow
            };
            state.LoginsBySession[sessionId] = model;
            var resp = new CommonResponse<AccountLoginRModel> { Data = model };
            resp.SetSuccess();
            return resp;
        }

        private static CommonResponse<bool> SuccessBool()
        {
            var r = new CommonResponse<bool> { Data = true };
            r.SetSuccess();
            return r;
        }
    }

    private sealed class ParityAccountInfoService(ParityStateStore state) : IAccountInfoService
    {
        public Task<CommonResponse<AccountInfoRModel[]?>> AccountInfoGetByAccountIds(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries.AccountInfoGetByAccountIdsQuery query)
        {
            var r = new CommonResponse<AccountInfoRModel[]?> { Data = [BuildInfo()] };
            r.SetSuccess();
            return Task.FromResult(r);
        }

        public Task<CommonResponse<AccountInfoRModel?>> AccountInfoGetByAccountId(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries.AccountInfoGetByAccountIdQuery query)
        {
            var r = new CommonResponse<AccountInfoRModel?> { Data = BuildInfo() };
            r.SetSuccess();
            return Task.FromResult(r);
        }

        public Task<CommonResponse> AccountInfoAddOrChange(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands.AccountInfoAddOrChangeCommand command)
        {
            var r = new CommonResponse();
            r.SetSuccess();
            return Task.FromResult(r);
        }

        public Task<CommonResponse> AccountAddressesAddOrChange(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands.AccountAddressAddOrChangeCommand[] commands)
        {
            var r = new CommonResponse();
            r.SetSuccess();
            return Task.FromResult(r);
        }

        private AccountInfoRModel BuildInfo() => new()
        {
            Id = state.SeededAccountId,
            AccountId = state.SeededAccountId,
            CountryId = state.CountryId,
            ProvinceId = state.ProvinceId,
            DistrictId = state.DistrictId,
            WardId = state.WardId,
            FullName = "Dr. Parity Updated",
            Gender = EAccountGender.Male,
            Address = "100 Medical Way",
            Occupation = "Cardiologist",
            MaritalStatus = "Married",
            Bio = "Parity Bio",
            Website = "https://npon.vn",
            SocialLinks = "@parity",
            IdentificationNumber = "012345678912",
            PassportNumber = "P99887766",
            TaxCode = "0312345678",
            CompanyName = "NpOn Med",
            CompanyAddress = "100 Medical Way",
            Status = 1,
            Addresses =
            [
                new AccountAddressRModel
                {
                    Id = Guid.CreateVersion7(),
                    AccountId = state.SeededAccountId,
                    AddressLine = "100 Medical Way",
                    AddressType = EAddressType.Default
                }
            ]
        };
    }

    private sealed class ParityAccountGroupService(ParityStateStore _) : IAccountGroupService
    {
        public Task<CommonResponse> GroupAddOrChange(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands.AccountGroupAddOrChangeCommand command) => Ok();
        public Task<CommonResponse> GroupCopy(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands.AccountGroupCopyCommand command) => Ok();
        public Task<CommonResponse> Search(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries.AccountGroupSearchQuery query)
        {
            var r = new CommonResponse { TotalRow = 1 };
            r.SetSuccess();
            return Task.FromResult(r);
        }
        public Task<CommonResponse> GroupOrMemberDelete(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands.AccountGroupDeleteCommand command) => Ok();
        private static Task<CommonResponse> Ok() { var r = new CommonResponse(); r.SetSuccess(); return Task.FromResult(r); }
    }

    private sealed class ParityAccountPermissionService(ParityStateStore state) : IAccountPermissionService
    {
        public Task<CommonResponse<AccountPermissionExceptionRModel[]?>> AccountPermissionExceptionQuickGetByAccountId(
            MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Queries.AccountPermissionExceptionGetByAccountIdQuery exceptionGetByAccountIdQuery)
        {
            var r = new CommonResponse<AccountPermissionExceptionRModel[]?>
            {
                Data = [new AccountPermissionExceptionRModel { AccountId = state.SeededAccountId, ControllerCode = "NpOn.SSO:Account:Login", AccessPermission = EPermissionAccessController.Enable }]
            };
            r.SetSuccess();
            return Task.FromResult(r);
        }
        public Task<CommonResponse<bool>> SyncPermissionWithController(AccountPermissionControllerAddOrChangeCommand[] command) => OkBool();
        public Task<CommonResponse<bool>> ClearOldControllersVersion(AccountPermissionControllerDeleteByHostCodeAndVersionIdCommand command) => OkBool();
        public Task<CommonResponse<bool>> AddOrChangeAccountPermissionException(AccountPermissionExceptionAddOrChangeCommand[] commands) => OkBool();
        public Task<CommonResponse<bool>> AddOrChangeManyAccountPermissionException(MicroServices.Account.Contracts.NpOn.AccountServiceCommand.Commands.AccountPermissionExceptionAddOrChangeManyCommand command) => OkBool();
        public Task<CommonResponse<AccountPermissionExceptionCacheState?>> HealAndRefreshPermissionState(string accountId)
        {
            var r = new CommonResponse<AccountPermissionExceptionCacheState?>();
            r.SetSuccess();
            return Task.FromResult(r);
        }
        public Task<CommonResponse<AccountPermissionControllerRModel?>> GetPermissionControllerByCode(string controllerCode)
        {
            var r = new CommonResponse<AccountPermissionControllerRModel?>();
            r.SetSuccess();
            return Task.FromResult(r);
        }
        private static Task<CommonResponse<bool>> OkBool() { var r = new CommonResponse<bool> { Data = true }; r.SetSuccess(); return Task.FromResult(r); }
    }

    private sealed class ParityFldMasterService(ParityStateStore state) : IFldMasterService
    {
        private readonly TblFldRModel _sample = new()
        {
            TblMaterId = state.SeededAccountId,
            TblMaterCode = "ACC_GET_BY_ID",
            Query = "SELECT * FROM acc_srv_account WHERE id = @id",
            ExecFunc = "acc_get_by_id",
            FieldName = "id",
            FieldType = NpgsqlDbType.Uuid,
            DataBaseType = EDb.Postgres,
            ExecType = EExecType.Query
        };

        public Task<CommonResponse> ExecuteDomainAction(DomainActionCommand command) => throw new NotImplementedException();
        public Task<CommonResponse<List<TblFldRModel>>> GetExecution(TblFldExecutionCommand command)
        {
            var r = new CommonResponse<List<TblFldRModel>> { Data = [_sample] };
            r.SetSuccess();
            return Task.FromResult(r);
        }
        public Task<CommonResponse<CommandRModel?>> GetExecCommand(TblFldExecutionCommand command)
        {
            var r = new CommonResponse<CommandRModel?>();
            r.SetSuccess();
            return Task.FromResult(r);
        }
        public Task<CommonResponse<INpOnGrpcObject>> Execute(TblFldExecutionCommand command) => throw new NotImplementedException();
        public Task<CommonResponse<BulkSyncQueriesRModel?>> BulkSyncQueries(MicroServices.General.Contract.NpOn.GeneralServiceCommand.Commands.BulkSyncQueriesCommand command)
        {
            var r = new CommonResponse<BulkSyncQueriesRModel?>
            {
                Data = new BulkSyncQueriesRModel { SyncedCount = 12, DeployVersion = command.DeployVersion ?? "2.0.0", BroadcastReceivers = 3 }
            };
            r.SetSuccess();
            return Task.FromResult(r);
        }
    }

    private sealed class ParityTrackerLogService(ParityStateStore state) : ITrackerLogService
    {
        public Task<CommonResponse> PushLogs(TrackerLogAddCommand[]? commands)
        {
            if (commands is { Length: > 0 })
                state.LastPushedTrackerLog = commands[0];
            var r = new CommonResponse { TotalRow = commands?.Length ?? 0 };
            r.SetSuccess();
            return Task.FromResult(r);
        }
    }

    private sealed class LiveParityAuthStorageAdapter(IPostgresFactoryWrapper pg) : IAuthenticationStorageAdapter
    {
        public async Task<List<AccountRModel>?> AccountGetByNumberPhoneOrEmailOrUsername(string phoneNumber, string email, string username)
        {
            var res = await pg.ExecuteAsync(
                "SELECT * FROM acc_srv_account WHERE username = @u OR email = @e OR phone_number = @p;",
                [
                    new NpOnDbCommandParam("u", username ?? string.Empty),
                    new NpOnDbCommandParam("e", email ?? string.Empty),
                    new NpOnDbCommandParam("p", phoneNumber ?? string.Empty)
                ]);
            return res.ToList<AccountRModel>();
        }
        public Task<AccountRModel?> AccountGetByUsernameAndPassword(string username, string password) => Task.FromResult<AccountRModel?>(null);
        public Task<List<AccountLoginRModel>?> AccountLoginInfoGetByRefreshToken(string refreshToken) => Task.FromResult<List<AccountLoginRModel>?>([]);
        public Task<AccountRModel?> AccountGetById(string accountId) => Task.FromResult<AccountRModel?>(null);
        public Task<List<AccountRModel>?> AccountGetByIds(string[]? accountIds) => Task.FromResult<List<AccountRModel>?>([]);
        public Task<AccountLoginRModel?> AccountLoginInfoGetBySessionId(string sessionId) => Task.FromResult<AccountLoginRModel?>(null);
    }

    private sealed class NoOpZmq : IZeroMqTwoWayFactory
    {
        public Task<IZeroMqTwoWayProvider> CreateClientAsync(EUrlConfiguration urlConfig) => throw new NotImplementedException();
        public IZeroMqTwoWayProvider? TryGet(EUrlConfiguration urlConfiguration) => null;
        public Task<bool> TrySendTo<TRequest>(IEnumerable<EUrlConfiguration>? configurations, TRequest request) => Task.FromResult(true);
    }

    private sealed class NoOpRedis : IAccountTokenAndPermissionRedisRepository
    {
        public Task<bool> AddCachingPermissionException(string accountId, AccountPermissionExceptionRModel[]? accountPermissions) => Task.FromResult(true);
        public Task<string[]?> GetCachingPermissionException(string accountId) => Task.FromResult<string[]?>(null);
        public Task<bool> SetAccountPermissionState(string accountId, AccountPermissionExceptionCacheState state) => Task.FromResult(true);
        public Task<AccountPermissionExceptionCacheState?> GetAccountPermissionState(string accountId) => Task.FromResult<AccountPermissionExceptionCacheState?>(null);
        public Task<long> GetPermissionCatalogVersion() => Task.FromResult(1L);
        public Task<long> BumpPermissionCatalogVersion() => Task.FromResult(1L);
        public Task<bool> DeleteCachingPermissionExceptionsByAccountId(string accountId) => Task.FromResult(true);
        public Task<bool> DeleteCachingPermissionExceptionsByAccountIds(string[] accountIds) => Task.FromResult(true);
    }

    private sealed class DummyPgForMigration : IPostgresFactoryWrapper
    {
        public string? FactoryOptionCode => "dummy-pg";
        public EDb GetDbType() => EDb.Postgres;
        public Task<INpOnWrapperResult?> BinaryCopy(string tableName, IReadOnlyList<string> columns, IReadOnlyList<object?[]> rows, IReadOnlyList<NpgsqlDbType>? columnTypes = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain => throw new NotImplementedException();

        public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand)
        {
            if (npOnExecuteCommand.CommandText.Contains("information_schema.key_column_usage", StringComparison.OrdinalIgnoreCase))
            {
                var table = new InMemoryMigrationTableResult(
                    ["column_name"],
                    [["id"]],
                    ["column_name"]);
                return Task.FromResult<INpOnWrapperResult?>(table);
            }
            throw new NotImplementedException($"Unexpected Postgres Execute query: {npOnExecuteCommand.CommandText}");
        }

        public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();

        public Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand)
        {
            string sql = (dbCommand as NpOnDbCommand)?.CommandText ?? string.Empty;
            string tableName =
                sql.Contains("\"acc_srv_account_address\"", StringComparison.OrdinalIgnoreCase) ? "acc_srv_account_address" :
                sql.Contains("\"acc_srv_account_login\"", StringComparison.OrdinalIgnoreCase) ? "acc_srv_account_login" :
                "acc_srv_account";

            Guid rowId = Guid.CreateVersion7();
            var table = new InMemoryMigrationTableResult(
                ["id", "table_tag", "status"],
                [[rowId, tableName, 1]],
                ["id"]);
            return Task.FromResult<INpOnWrapperResult?>(table);
        }

        public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters) => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters) => throw new NotImplementedException();
        public Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(IEnumerable<IBaseNpOnDbCommand> commands) => throw new NotImplementedException();
        public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public IBaseNpOnDbCommand TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName) => throw new NotImplementedException();
    }

    private sealed class DummyCassForMigration : ICassandraFactoryWrapper
    {
        public int TransferredRowCount { get; private set; }
        public List<string> TransferredTables { get; } = [];

        public void Reset()
        {
            TransferredRowCount = 0;
            TransferredTables.Clear();
        }

        public string? FactoryOptionCode => "dummy-cass";
        public EDb GetDbType() => EDb.Cassandra;
        public Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();

        public Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand)
        {
            string cql = (dbCommand as NpOnDbCommand)?.CommandText ?? string.Empty;
            if (cql.Contains("INSERT INTO ", StringComparison.OrdinalIgnoreCase))
            {
                int start = cql.IndexOf("INSERT INTO ", StringComparison.OrdinalIgnoreCase) + "INSERT INTO ".Length;
                int end = cql.IndexOfAny([' ', '('], start);
                string table = end > start ? cql[start..end].Trim() : "unknown";
                TransferredTables.Add(table);
                TransferredRowCount++;
            }

            var ok = new NpOnWrapperResult();
            ok.SetSuccess();
            return Task.FromResult<INpOnWrapperResult?>(ok);
        }

        public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters) => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters) => throw new NotImplementedException();
        public Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(IEnumerable<IBaseNpOnDbCommand> commands) => throw new NotImplementedException();
        public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public IBaseNpOnDbCommand TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName) => throw new NotImplementedException();
    }

    private sealed class InMemoryMigrationTableResult : NpOnWrapperResult, INpOnTableWrapper
    {
        private readonly Dictionary<string, int> _nameToIndexMap;
        private readonly List<object[]> _rawData;
        private readonly object?[] _flatData;
        private readonly IReadOnlyDictionary<int, INpOnRowWrapper?> _rowWrappers;
        private readonly INpOnCollectionWrapper _collectionWrappers;
        private readonly IReadOnlyList<string> _primaryKeyColumns;

        public InMemoryMigrationTableResult(string[] columns, object[][] rows, string[] primaryKeys)
        {
            _nameToIndexMap = new Dictionary<string, int>(columns.Length, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < columns.Length; i++)
                _nameToIndexMap[columns[i]] = i;

            _rawData = rows.Select(r => (object[])r.Clone()).ToList();
            _flatData = new object?[rows.Length * columns.Length];
            var rowDict = new Dictionary<int, INpOnRowWrapper?>(rows.Length);

            for (int r = 0; r < rows.Length; r++)
            {
                var cellDict = new Dictionary<string, INpOnCell>(columns.Length, StringComparer.OrdinalIgnoreCase);
                for (int c = 0; c < columns.Length; c++)
                {
                    object? val = rows[r][c];
                    _flatData[r * columns.Length + c] = val;
                    cellDict[columns[c]] = new InMemoryCell(val, val?.GetType() ?? typeof(object), primaryKeys.Contains(columns[c], StringComparer.OrdinalIgnoreCase));
                }
                rowDict[r] = new InMemoryRowWrapper(cellDict);
            }

            _rowWrappers = rowDict;
            _collectionWrappers = new InMemoryCollectionWrapper(columns);
            _primaryKeyColumns = primaryKeys;
            SetSuccess();
        }

        public IReadOnlyDictionary<int, INpOnRowWrapper?> RowWrappers => _rowWrappers;
        public INpOnCollectionWrapper CollectionWrappers => _collectionWrappers;
        public IReadOnlyDictionary<string, int>? NameToIndexMap => _nameToIndexMap;
        public IReadOnlyList<object[]>? RawData => _rawData;
        public IReadOnlyList<string>? PrimaryKeyColumns => _primaryKeyColumns;
        public object?[]? FlatData => _flatData;
        public int RowCount => _rawData.Count;
        public int ColCount => _nameToIndexMap.Count;

        private sealed class InMemoryRowWrapper(IReadOnlyDictionary<string, INpOnCell> cells) : INpOnRowWrapper
        {
            public IReadOnlyDictionary<string, INpOnCell> GetRowWrapper() => cells;
        }

        private sealed class InMemoryCollectionWrapper(string[] columns) : INpOnCollectionWrapper
        {
            public IEnumerable<string> Keys => columns;
            public IReadOnlyDictionary<int, INpOnColumnWrapper?> GetColumnWrapperByIndexes(int[] indexes) => new Dictionary<int, INpOnColumnWrapper?>();
            public IReadOnlyDictionary<string, INpOnColumnWrapper?> GetColumnWrapperByColumnNames(string[]? columnNames = null) => new Dictionary<string, INpOnColumnWrapper?>();
        }

        private sealed class InMemoryCell(object? value, Type valueType, bool isPrimaryKey) : INpOnCell
        {
            public object? ValueAsObject => value;
            public Type ValueType => valueType;
            public System.Data.DbType DbType => System.Data.DbType.Object;
            public string SourceTypeName => valueType.Name;
            public bool IsPrimaryKey => isPrimaryKey;
        }
    }

    private sealed class EmptyAccountGroupStorageAdapter : IAccountGroupStorageAdapter
    {
        public Task<List<AccountGroupRModel>?> AccountGroupGetByGroupIds(string[] groupIds, int pageSize, int pageIndex)
            => Task.FromResult<List<AccountGroupRModel>?>([]);
    }

    private sealed class InMemoryAccountGroupStorageAdapter : IAccountGroupStorageAdapter
    {
        private readonly Dictionary<string, List<AccountGroupRModel>> _groups = new(StringComparer.OrdinalIgnoreCase);

        public void Seed(Guid groupId, Guid leader, Guid member, string groupName)
        {
            string key = groupId.AsDefaultString();
            if (!_groups.TryGetValue(key, out var list))
            {
                list = [];
                _groups[key] = list;
            }
            list.Add(new AccountGroupRModel
            {
                GroupId = groupId,
                Leader = leader,
                Member = member,
                GroupName = groupName,
                GroupType = EAccountGroupType.PermissionGroup
            });
        }

        public Task<List<AccountGroupRModel>?> AccountGroupGetByGroupIds(string[] groupIds, int pageSize, int pageIndex)
        {
            var matched = groupIds
                .Where(id => _groups.ContainsKey(id))
                .SelectMany(id => _groups[id])
                .Skip(pageIndex * pageSize)
                .Take(pageSize)
                .ToList();
            return Task.FromResult<List<AccountGroupRModel>?>(matched);
        }
    }

    private sealed class RecordingAccountGroupPostgresWrapper : IPostgresFactoryWrapper
    {
        public bool ReturnNullOnMerge { get; init; }
        public bool ReturnNullOnDelete { get; init; }
        public List<AccountGroup> MergedGroups { get; } = [];
        public List<AccountGroup> DeletedGroups { get; } = [];

        public string? FactoryOptionCode => "rec-group-pg";
        public EDb GetDbType() => EDb.Postgres;
        public Task<INpOnWrapperResult?> BinaryCopy(string tableName, IReadOnlyList<string> columns, IReadOnlyList<object?[]> rows, IReadOnlyList<NpgsqlDbType>? columnTypes = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();

        public Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain
        {
            if (ReturnNullOnMerge)
                return Task.FromResult<INpOnWrapperResult?>(null);

            if (typeof(T) == typeof(AccountGroup))
                MergedGroups.AddRange(domains.Cast<AccountGroup>());
            var res = new NpOnWrapperResult();
            res.SetSuccess();
            return Task.FromResult<INpOnWrapperResult?>(res);
        }

        public Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain
        {
            if (ReturnNullOnDelete)
                return Task.FromResult<INpOnWrapperResult?>(null);

            if (typeof(T) == typeof(AccountGroup))
                DeletedGroups.AddRange(domains.Cast<AccountGroup>());
            var res = new NpOnWrapperResult();
            res.SetSuccess();
            return Task.FromResult<INpOnWrapperResult?>(res);
        }

        public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters) => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters) => throw new NotImplementedException();
        public Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(IEnumerable<IBaseNpOnDbCommand> commands) => throw new NotImplementedException();
        public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public IBaseNpOnDbCommand TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName) => throw new NotImplementedException();
    }

    private sealed class OverriddenCassandraMigration(
        IPostgresFactoryWrapper pg,
        ICassandraFactoryWrapper cass)
        : CassandraMigration(pg, cass, NullLogger<CommonService>.Instance)
    {
        public bool WasOverriddenCalled { get; private set; }

        public override Task<CommonResponse> TransferTable()
        {
            WasOverriddenCalled = true;
            var res = new CommonResponse { TotalRow = 77 };
            res.SetSuccess();
            return Task.FromResult(res);
        }
    }

    private sealed class ConfigurablePgForMigration(int rowsPerTable) : IPostgresFactoryWrapper
    {
        public string? FactoryOptionCode => "cfg-pg";
        public EDb GetDbType() => EDb.Postgres;
        public Task<INpOnWrapperResult?> BinaryCopy(string tableName, IReadOnlyList<string> columns, IReadOnlyList<object?[]> rows, IReadOnlyList<NpgsqlDbType>? columnTypes = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain => throw new NotImplementedException();

        public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand)
        {
            if (npOnExecuteCommand.CommandText.Contains("information_schema.key_column_usage", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult<INpOnWrapperResult?>(
                    new InMemoryMigrationTableResult(["column_name"], [["id"]], ["column_name"]));
            }
            throw new NotImplementedException();
        }

        public Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand)
        {
            string sql = (dbCommand as NpOnDbCommand)?.CommandText ?? string.Empty;
            string tableName =
                sql.Contains("\"acc_srv_account_address\"", StringComparison.OrdinalIgnoreCase) ? "acc_srv_account_address" :
                sql.Contains("\"acc_srv_account_login\"", StringComparison.OrdinalIgnoreCase) ? "acc_srv_account_login" :
                "acc_srv_account";

            var rows = new object[rowsPerTable][];
            for (int i = 0; i < rowsPerTable; i++)
                rows[i] = [Guid.CreateVersion7(), tableName, i + 1];

            return Task.FromResult<INpOnWrapperResult?>(
                new InMemoryMigrationTableResult(["id", "table_tag", "status"], rows, ["id"]));
        }

        public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters) => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters) => throw new NotImplementedException();
        public Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(IEnumerable<IBaseNpOnDbCommand> commands) => throw new NotImplementedException();
        public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public IBaseNpOnDbCommand TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName) => throw new NotImplementedException();
    }

    private sealed class ConfigurableCassForMigration(string? failOnTable = null) : ICassandraFactoryWrapper
    {
        public string? FactoryOptionCode => "cfg-cass";
        public EDb GetDbType() => EDb.Cassandra;
        public Task<INpOnWrapperResult?> Add<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Update<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Merge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Delete<T>(IEnumerable<T> domains) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> Execute(NpOnDbExecuteCommand npOnExecuteCommand) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy(INpOnTableWrapper table, string tableName) => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkCopy<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> BulkMerge<T>(IEnumerable<T> domains, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();

        public Task<INpOnWrapperResult?> ExecuteAsync(IBaseNpOnDbCommand dbCommand)
        {
            string cql = (dbCommand as NpOnDbCommand)?.CommandText ?? string.Empty;
            var res = new NpOnWrapperResult();
            if (!string.IsNullOrEmpty(failOnTable) && cql.Contains(failOnTable, StringComparison.OrdinalIgnoreCase))
            {
                res.SetFail($"Simulated failure on {failOnTable}");
                return Task.FromResult<INpOnWrapperResult?>(res);
            }
            res.SetSuccess();
            return Task.FromResult<INpOnWrapperResult?>(res);
        }

        public Task<INpOnWrapperResult?> ExecuteAsync(string queryString, List<INpOnDbCommandParam> parameters) => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand dbCommand) where T : class => throw new NotImplementedException();
        public Task<List<T>> QueryAsync<T>(string queryString, List<INpOnDbCommandParam>? parameters = null) where T : class => throw new NotImplementedException();
        public Task<INpOnWrapperResult?> ExecuteFuncParams(string funcName, List<INpOnDbCommandParam>? parameters) => throw new NotImplementedException();
        public Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>?> ExecuteWithTransaction(IEnumerable<IBaseNpOnDbCommand> commands) => throw new NotImplementedException();
        public IBaseNpOnDbCommand CommandBuilder<T>(IEnumerable<T> domains, ERepositoryAction actionType, bool isUseDefaultWhenNull = false) where T : BaseDomain => throw new NotImplementedException();
        public IBaseNpOnDbCommand TableActionCommand(INpOnWrapperResult table, ERepositoryAction action, string tableName) => throw new NotImplementedException();
    }
}
