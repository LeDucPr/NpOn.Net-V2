using Confluent.Kafka;

namespace Common.Infrastructures.NpOn.KafkaExtCm.Configs;

/// <summary>
/// Builder for constructing Confluent Kafka <see cref="ClientConfig"/> with optional SASL and SSL settings.
/// </summary>
public class KafkaClientConfigBuilder
{
    private string? _serverUrl;
    private string? _saslPassword;
    private string? _saslUserName;
    private SecurityProtocol _securityProtocol = SecurityProtocol.Plaintext;

    private bool _isUseSasl;
    private SaslMechanism? _saslMechanism;

    private bool _isUseSsl;
    private string? _sslCaLocation;
    private string? _sslCertificateLocation;
    private string? _sslKeyLocation;
    private string? _sslKeyPassword;

    /// <summary>
    /// Sets the Kafka bootstrap server endpoints.
    /// </summary>
    public void SetServerUrl(string serverUrl) => _serverUrl = serverUrl;

    /// <summary>
    /// Enables SASL authentication on the client configuration.
    /// </summary>
    public void SetUseSasl(string saslUserName, string saslPassword, SaslMechanism saslMechanism)
    {
        _isUseSasl = true;
        _saslUserName = saslUserName;
        _saslPassword = saslPassword;
        _saslMechanism = saslMechanism;
        _securityProtocol = _isUseSsl ? SecurityProtocol.SaslSsl : SecurityProtocol.SaslPlaintext;
    }

    /// <summary>
    /// Enables SSL/TLS transport security on the client configuration.
    /// </summary>
    public void SetUseSsl(string sslCaLocation, string sslCertificateLocation,
        string sslKeyLocation, string sslKeyPassword)
    {
        _isUseSsl = true;
        _sslCaLocation = sslCaLocation;
        _sslCertificateLocation = sslCertificateLocation;
        _sslKeyLocation = sslKeyLocation;
        _sslKeyPassword = sslKeyPassword;
        _securityProtocol = _isUseSasl ? SecurityProtocol.SaslSsl : SecurityProtocol.Ssl;
    }

    /// <summary>
    /// Validates and builds the resulting <see cref="ClientConfig"/>.
    /// </summary>
    public ClientConfig Build()
    {
        if (string.IsNullOrWhiteSpace(_serverUrl))
        {
            throw new InvalidOperationException("Kafka bootstrap server URL must be configured.");
        }

        ClientConfig clientConfig = new ClientConfig
        {
            BootstrapServers = _serverUrl,
        };

        if (_isUseSasl && !string.IsNullOrEmpty(_saslUserName) && !string.IsNullOrEmpty(_saslPassword))
        {
            clientConfig.SaslUsername = _saslUserName;
            clientConfig.SaslPassword = _saslPassword;
            clientConfig.SaslMechanism = _saslMechanism;
        }

        if (_isUseSsl)
        {
            clientConfig.SslCaLocation = _sslCaLocation;
            clientConfig.SslCertificateLocation = _sslCertificateLocation;
            clientConfig.SslKeyLocation = _sslKeyLocation;
            clientConfig.SslKeyPassword = _sslKeyPassword;
        }

        clientConfig.SecurityProtocol = _securityProtocol;

        return clientConfig;
    }
}

/// <summary>
/// Fluent helper extensions for <see cref="KafkaClientConfigBuilder"/>.
/// </summary>
public static class KafkaClientConfigBuilderExtensions
{
    /// <summary>
    /// Sets the Kafka bootstrap server URL.
    /// </summary>
    public static KafkaClientConfigBuilder SetServer(this KafkaClientConfigBuilder builder, string serverUrl)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.SetServerUrl(serverUrl);
        return builder;
    }

    /// <summary>
    /// Configures SASL authentication.
    /// </summary>
    public static KafkaClientConfigBuilder UseSasl(this KafkaClientConfigBuilder builder,
        string saslUserName, string saslPassword, SaslMechanism saslMechanism)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.SetUseSasl(saslUserName, saslPassword, saslMechanism);
        return builder;
    }

    /// <summary>
    /// Configures SSL/TLS certificates.
    /// </summary>
    public static KafkaClientConfigBuilder UseSsl(this KafkaClientConfigBuilder builder,
        string caLocation, string certificateLocation, string keyLocation, string keyPassword)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.SetUseSsl(caLocation, certificateLocation, keyLocation, keyPassword);
        return builder;
    }
}
