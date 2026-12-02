using System.ComponentModel.DataAnnotations;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums.MarkerAttributes;

namespace Common.Extensions.NpOn.CommonEnums.AppConfigEnums;

/// <summary>
/// EApplicationConfiguration get config params from appsettings.json
/// Đm cấm format
/// </summary>
[AppConfig]
public enum EApplicationConfiguration
{
    [Display(Name = "HostPort")] HostPort, // - int
    [Display(Name = "PublicGrpcHostPort")] PublicGrpcHostPort, // - int
    [Display(Name = "HostDomain")] HostDomain, // - string
    [Display(Name = "PostgresConnectionString")] PostgresConnectionString, // - string
    [Display(Name = "PostgresConnectionNumber")] PostgresConnectionNumber, // - int
    [Display(Name = "IsUsePostgres")] IsUsePostgres, // - bool
    [Display(Name = "CassandraConnectionString")] CassandraConnectionString, // - string
    [Display(Name = "CassandraKeySpace")] CassandraKeySpace, // - int
    [Display(Name = "CassandraConnectionNumber")] CassandraConnectionNumber, // - int
    [Display(Name = "IsUseCassandra")] IsUseCassandra, // - bool
    [Display(Name = "RedisConnectString")] RedisConnectString, // - string
    [Display(Name = "RedisConnectionNumber")] RedisConnectionNumber, // - int
    [Display(Name = "IsUseRedisCache")] IsUseRedisCache, // - bool
    [Display(Name = "ElasticSearchConnectStrings")] ElasticSearchConnectStrings, // - string
    [Display(Name = "ElasticSearchConnectionNumber")] ElasticSearchConnectionNumber, // - int
    [Display(Name = "IsUseElasticSearch")] IsUseElasticSearch, // - bool
    [Display(Name = "YugaBytePgConnectStrings")] YugaBytePgConnectStrings, // - string
    [Display(Name = "YugaBytePgConnectionNumber")] YugaBytePgConnectionNumber, // - int
    [Display(Name = "IsUseYugaBytePg")] IsUseYugaBytePg, // - bool
    [Display(Name = "MssqlConnectionString")] MssqlConnectionString, // - string
    [Display(Name = "MssqlConnectionNumber")] MssqlConnectionNumber, // - int
    [Display(Name = "IsUseMssql")] IsUseMssql, // - bool
    [Display(Name = "ClickhouseConnectionString")] ClickhouseConnectionString, // - string
    [Display(Name = "ClickhouseConnectionNumber")] ClickhouseConnectionNumber, // - int
    [Display(Name = "IsUseClickhouse")] IsUseClickhouse, // - bool
    [Display(Name = "MySqlConnectionString")] MySqlConnectionString, // - string
    [Display(Name = "MySqlConnectionNumber")] MySqlConnectionNumber, // - int
    [Display(Name = "IsUseMySql")] IsUseMySql, // - bool
    [Display(Name = "Neo4jConnectionString")] Neo4jConnectionString, // - string (bolt://host:7687)
    [Display(Name = "Neo4jConnectionNumber")] Neo4jConnectionNumber, // - int
    [Display(Name = "Neo4jDatabaseName")] Neo4jDatabaseName, // - string (default: "neo4j")
    [Display(Name = "IsUseNeo4j")] IsUseNeo4j, // - bool

    
    // Connection Settings
    [Display(Name = "IsUseEnableUnencryptedMode")] IsUseEnableUnencryptedMode, // - boolean (Internal Service?)
    [Display(Name = "DnsRefreshInterval")] DnsRefreshInterval, // thời gian làm mới Dns service discovery (gRPC client-side load balancing) - int
    [Display(Name = "IsStartAsync")] IsStartAsync, // - boolean
    [Display(Name = "IsAutomaticKeyGeneration")] IsAutomaticKeyGeneration, // - boolean
    [Display(Name = "IsUseGrpcStandardMode")] IsUseGrpcStandardMode, // - boolean
    [Display(Name = "WorkerThreadMin")] WorkerThreadMin, // - int 
    [Display(Name = "CorsPolicy")] CorsPolicy, // - string
    [Display(Name = "AutoAddCredential")] AutoAddCredential, // - string
    [Display(Name = "Kestrel:EndpointDefaults:Protocols")] KestrelServerOptions, // - int
    // ReSharper disable once InconsistentNaming
    [Display(Name = "CORS")] CORS, // - string
    [Display(Name = "IsUseResponseCompression")] IsUseResponseCompression, // - boolean
    [Display(Name = "IsUseResponseCompressionExt")] IsUseResponseCompressionExt, // - boolean
    [Display(Name = "IsUseMultiDomainInHost")] IsUseMultiDomainInHost, // - boolean -- phân giải multi domain (add ForwardedHeaders)
    [Display(Name = "KeepAlivePingDelaySeconds")] KeepAlivePingDelaySeconds, // - int
    [Display(Name = "KeepAlivePingTimeoutSeconds")] KeepAlivePingTimeoutSeconds, // - int
    [Display(Name = "IsDevEnvironment")] IsDevEnvironment, // - boolean
    [Display(Name = "IsUseCachingExecutionGeneralService")] IsUseCachingExecutionGeneralService, // - boolean
    
    
    #region RabbitMq
    [Display(Name = "IsUseRabbitMq")] IsUseRabbitMq, // bool
    [Display(Name = "RabbitMqConnection")] RabbitMqConnection, // string
    [Display(Name = "RabbitMqExchangeName")] RabbitMqExchangeName, // string
    #endregion RabbitMq
    
    
    #region Kafka
    [Display(Name = "IsUseKafka")] IsUseKafka, // bool
    [Display(Name = "KafkaConnection")] KafkaConnection, // string
    [Display(Name = "SaslUsername")] SaslUsername, // string
    [Display(Name = "SaslPassword")] SaslPassword, // string
    [Display(Name = "KafkaTopicName")] KafkaTopicName, // string
    #endregion Kafka
    
    
    #region Authen + Token
    [Display(Name = "JwtTokensKey")] JwtTokensKey, // - string
    [Display(Name = "JwtSettings:ValidIssuers")] ValidIssuers, // - string
    [Display(Name = "JwtSettings:ValidAudiences")] ValidAudiences, // - string
    [Display(Name = "CookieAuthenName")] CookieAuthenName, // - string
    [Display(Name = "CookieDomain")] CookieDomain, // - string
    [Display(Name = "IsUseDataProtectionAutomaticKeyGeneration")] IsUseDataProtectionAutomaticKeyGeneration, // - bool
    [Display(Name = "LoginTokenExpiresTime")] LoginTokenExpiresTime, // int -- 480 default
    #endregion Authen + Token
    
    
    #region Inter-Service Authentication
    [Display(Name = "InterServiceAuthMode")] InterServiceAuthMode, // - string (Jwt | Mtls | ServiceMesh)
    [Display(Name = "InterServiceAllowedIdentities")] InterServiceAllowedIdentities, // - string (comma-separated CN/SAN/SPIFFE IDs)
    [Display(Name = "InterServiceServiceMeshTrustDomain")] InterServiceServiceMeshTrustDomain, // - string
    [Display(Name = "InterServiceTrustedProxyIps")] InterServiceTrustedProxyIps, // - string (comma-separated IPs/CIDRs)
    [Display(Name = "InterServiceServerSanHosts")] InterServiceServerSanHosts, // - string (comma-separated DNS/IP SANs)
    [Display(Name = "InterServiceSecretKey")] InterServiceSecretKey, // - string
    [Display(Name = "InterServiceRequireAuth")] InterServiceRequireAuth, // - bool
    [Display(Name = "InterServiceTokenLifetimeMinutes")] InterServiceTokenLifetimeMinutes, // - int
    [Display(Name = "InterServiceKeyRotationMinutes")] InterServiceKeyRotationMinutes, // - int
    [Display(Name = "InterServiceClientCertPath")] InterServiceClientCertPath, // - string
    [Display(Name = "InterServiceClientCertPassword")] InterServiceClientCertPassword, // - string
    [Display(Name = "InterServiceServerCertPath")] InterServiceServerCertPath, // - string
    [Display(Name = "InterServiceServerCertPassword")] InterServiceServerCertPassword, // - string
    [Display(Name = "InterServiceCACertPath")] InterServiceCACertPath, // - string
    [Display(Name = "InterServiceUseMTLS")] InterServiceUseMTLS, // - bool
    [Display(Name = "InterServiceAutoGenerateCertificates")] InterServiceAutoGenerateCertificates, // - bool
    [Display(Name = "InterServiceCertificateValidityDays")] InterServiceCertificateValidityDays, // - int
    [Display(Name = "InterServiceCertificateStoragePath")] InterServiceCertificateStoragePath, // - string
    [Display(Name = "GrpcMaxMessageSizeBytes")] GrpcMaxMessageSizeBytes, // - int (default 30 MB)
    [Display(Name = "GrpcTimeoutSeconds")] GrpcTimeoutSeconds, // - int (default 60 seconds)
    [Display(Name = "GrpcMaxConnectionsPerServer")] GrpcMaxConnectionsPerServer, // - int (default 128)
    [Display(Name = "TrustedForwardedProxies")] TrustedForwardedProxies, // - string (comma-separated IPs/CIDRs)
    #endregion Inter-Service Authentication
    
    
    #region Middleware
    [Display(Name = "IsUseMiddlewareLogger")] IsUseMiddlewareLogger, // - boolean
    #endregion Middleware 
    
    
    #region App - Controller - Service
    [Display(Name = "AppName")] AppName, // - string
    #endregion App - Controller - Service
    
    
    #region Exception
    [Display(Name = "ExceptionUrl")] ExceptionUrl, // - string
    [Display(Name = "UnauthenticatedAccountUrl")] UnauthenticatedAccountUrl, // - string
    #endregion Exception 
    
    
    #region Media Upload
    [Display(Name = "IsUseTusMedia")] IsUseTusMedia, // - boolean
    [Display(Name = "MediaUploadEndpoint")] MediaUploadEndpoint, // - string (e.g. /api/Media/Upload)
    [Display(Name = "MediaTempStoragePath")] MediaTempStoragePath, // - string (e.g. D:\NpOn_Data\Tus_Temp)
    [Display(Name = "MediaPublicStoragePath")] MediaPublicStoragePath, // - string (e.g. D:\NpOn_Data\Public_Media)
    [Display(Name = "MediaDownloadUrlPrefix")] MediaDownloadUrlPrefix, // - string (e.g. /api/Media/Download)
    [Display(Name = "MediaDeleteTempOnSuccess")] MediaDeleteTempOnSuccess, // - bool (default true)
    [Display(Name = "IsMediaEnablePublicDownload")] IsMediaEnablePublicDownload, // - bool (default false)
    [Display(Name = "MediaAllowedExtensions")] MediaAllowedExtensions, // - string (e.g. .jpg,.png,.mp4) or *
    [Display(Name = "MediaMaxFileSize")] MediaMaxFileSize, // - long (bytes)
    [Display(Name = "IsMediaDeleteEnabled")] IsMediaDeleteEnabled, // - bool (default false)
    [Display(Name = "MediaCdnUrl")] MediaCdnUrl, // - string (e.g. https://cdn.example.com)
    #endregion Media Upload

    [Display(Name = "RefreshTokenExpiredTime")] RefreshTokenExpiredTime, // int -- refresh/cache TTL in minutes

    #region Tracker Pipeline
    [Display(Name = "IsUseTrackerLogPipeline")] IsUseTrackerLogPipeline, // - boolean
    [Display(Name = "TrackerLogCapturePayload")] TrackerLogCapturePayload, // - boolean
    #endregion Tracker Pipeline
}