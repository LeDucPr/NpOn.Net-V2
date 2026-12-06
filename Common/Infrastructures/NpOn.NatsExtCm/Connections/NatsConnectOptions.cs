using Common.Extensions.NpOn.CommonDb.Connections;
using Microsoft.Extensions.Logging;
using NATS.Client.Core;

namespace Common.Infrastructures.NpOn.NatsExtCm.Connections;

public class NatsConnectOptions : NpOnDbConnectOption<NatsDriver>
{
    public string Url { get; private set; } = "nats://127.0.0.1:4222";
    public string ClientName { get; private set; } = "NpOn-V2.NatsClient";
    public bool UseTls { get; private set; }
    public string? CredsFilePath { get; private set; }
    public string? NKeySeed { get; private set; }
    public string? NKeyPublic { get; private set; }
    public string? Username { get; private set; }
    public string? Password { get; private set; }
    public string? Token { get; private set; }
    public int MaxReconnectAttempts { get; private set; } = -1;
    public int ReconnectWaitSeconds { get; private set; } = 2;
    public int ConnectTimeoutSeconds { get; private set; } = 5;

    public NatsConnectOptions SetUrl(string url)
    {
        Url = url?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(Url))
            SetConnectionString(Url);
        return this;
    }

    public NatsConnectOptions SetClientName(string clientName)
    {
        if (!string.IsNullOrWhiteSpace(clientName))
            ClientName = clientName.Trim();
        return this;
    }

    public NatsConnectOptions SetTls(bool useTls = true)
    {
        UseTls = useTls;
        return this;
    }

    public NatsConnectOptions SetCredsFile(string credsFilePath)
    {
        CredsFilePath = credsFilePath?.Trim();
        return this;
    }

    public NatsConnectOptions SetNKey(string nkeyPublic, string nkeySeed)
    {
        NKeyPublic = nkeyPublic?.Trim();
        NKeySeed = nkeySeed?.Trim();
        return this;
    }

    public NatsConnectOptions SetUserPassword(string username, string password)
    {
        Username = username;
        Password = password;
        return this;
    }

    public NatsConnectOptions SetToken(string token)
    {
        Token = token;
        return this;
    }

    public NatsConnectOptions SetReconnectPolicy(int maxReconnectAttempts, int reconnectWaitSeconds = 2, int connectTimeoutSeconds = 5)
    {
        MaxReconnectAttempts = maxReconnectAttempts;
        ReconnectWaitSeconds = Math.Max(1, reconnectWaitSeconds);
        ConnectTimeoutSeconds = Math.Max(1, connectTimeoutSeconds);
        return this;
    }

    public NatsOpts BuildNatsOpts()
    {
        var effectiveUrl = !string.IsNullOrWhiteSpace(Url) ? Url : ConnectionString ?? "nats://127.0.0.1:4222";

        var authOpts = NatsAuthOpts.Default;
        if (!string.IsNullOrWhiteSpace(CredsFilePath))
            authOpts = authOpts with { CredsFile = CredsFilePath };
        else if (!string.IsNullOrWhiteSpace(NKeySeed))
            authOpts = authOpts with { NKey = NKeyPublic, Seed = NKeySeed };
        else if (!string.IsNullOrWhiteSpace(Username))
            authOpts = authOpts with { Username = Username, Password = Password };
        else if (!string.IsNullOrWhiteSpace(Token))
            authOpts = authOpts with { Token = Token };

        var tlsOpts = UseTls
            ? NatsTlsOpts.Default with { Mode = TlsMode.Require }
            : NatsTlsOpts.Default;

        return NatsOpts.Default with
        {
            Url = effectiveUrl,
            Name = ClientName,
            AuthOpts = authOpts,
            TlsOpts = tlsOpts,
            MaxReconnectRetry = MaxReconnectAttempts,
            ReconnectWaitMin = TimeSpan.FromSeconds(ReconnectWaitSeconds),
            ConnectTimeout = TimeSpan.FromSeconds(ConnectTimeoutSeconds)
        };
    }

    private static bool HasValidNatsScheme(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        return url.StartsWith("nats://", StringComparison.OrdinalIgnoreCase)
               || url.StartsWith("tls://", StringComparison.OrdinalIgnoreCase)
               || url.StartsWith("ws://", StringComparison.OrdinalIgnoreCase)
               || url.StartsWith("wss://", StringComparison.OrdinalIgnoreCase);
    }

    public override bool IsConnectValid()
    {
        var effectiveUrl = !string.IsNullOrWhiteSpace(Url) ? Url : ConnectionString;
        if (!HasValidNatsScheme(effectiveUrl))
        {
            Logger.LogError("Valid NATS Url (nats://, tls://, ws://, wss://) is required for {TypeName}", GetType().Name);
            return false;
        }
        return base.IsValid();
    }

    public override bool IsValid(string? propertyName = null)
    {
        var effectiveUrl = !string.IsNullOrWhiteSpace(Url) ? Url : ConnectionString;
        return base.IsValid(propertyName) && HasValidNatsScheme(effectiveUrl);
    }
}
