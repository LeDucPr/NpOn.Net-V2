using System.ComponentModel.DataAnnotations;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums.MarkerAttributes;

namespace Common.Extensions.NpOn.CommonEnums.AppConfigEnums;

/// <summary>
/// Application configuration keys resolved from hierarchical <c>appsettings.yaml</c> sections
/// (for example <c>InterService:Certificate:ValidityDays</c>) and environment variables
/// (<c>InterService__Certificate__ValidityDays</c>), with automatic legacy flat-key fallback.
/// </summary>
[AppConfig]
public enum EApplicationConfiguration
{
    #region App
    [Display(Name = "App:Name")] AppName, // - string
    [Display(Name = "App:IsDevEnvironment")] IsDevEnvironment, // - bool
    [Display(Name = "App:IsStartAsync")] IsStartAsync, // - bool
    [Display(Name = "App:WorkerThreadMin")] WorkerThreadMin, // - int
    [Display(Name = "App:IsUseCachingExecutionQueryService")] IsUseCachingExecutionQueryService, // - bool
    [Display(Name = "App:Routes:ExceptionUrl")] ExceptionUrl, // - string
    [Display(Name = "App:Routes:UnauthenticatedAccountUrl")] UnauthenticatedAccountUrl, // - string
    #endregion App

    #region Host & Kestrel
    [Display(Name = "Kestrel:EndpointDefaults:Protocols")] KestrelServerOptions, // - HttpProtocols
    [Display(Name = "Host:Domain")] HostDomain, // - string
    [Display(Name = "Host:Port")] HostPort, // - int
    [Display(Name = "Host:PublicGrpcPort")] PublicGrpcHostPort, // - int
    [Display(Name = "Host:IsUseMultiDomain")] IsUseMultiDomainInHost, // - bool (ForwardedHeaders multi-domain resolution)
    [Display(Name = "Host:TrustedForwardedProxies")] TrustedForwardedProxies, // - string (comma-separated IPs/CIDRs)
    [Display(Name = "Host:ResponseCompression:Enabled")] IsUseResponseCompression, // - bool
    [Display(Name = "Host:ResponseCompression:Extended")] IsUseResponseCompressionExt, // - bool
    #endregion Host & Kestrel

    #region Cors
    [Display(Name = "Cors:Policy")] CorsPolicy, // - string
    // ReSharper disable once InconsistentNaming
    [Display(Name = "Cors:Origins")] CORS, // - string (comma-separated origins)
    [Display(Name = "Cors:AutoAddCredential")] AutoAddCredential, // - string (scheme prefix e.g. http/https)
    #endregion Cors

    #region Grpc
    [Display(Name = "Grpc:StandardMode")] IsUseGrpcStandardMode, // - bool
    [Display(Name = "Grpc:EnableUnencrypted")] IsUseEnableUnencryptedMode, // - bool
    [Display(Name = "Grpc:MaxMessageSizeBytes")] GrpcMaxMessageSizeBytes, // - int (default 30 MB)
    [Display(Name = "Grpc:TimeoutSeconds")] GrpcTimeoutSeconds, // - int (default 60 seconds)
    [Display(Name = "Grpc:MaxConnectionsPerServer")] GrpcMaxConnectionsPerServer, // - int (default 128)
    [Display(Name = "Grpc:DnsRefreshIntervalSeconds")]
    [LegacyConfigKey("DnsResolverFactory")]
    DnsRefreshInterval, // - int (gRPC client-side DNS load balancing refresh interval in seconds)
    [Display(Name = "Grpc:KeepAlive:PingDelaySeconds")] KeepAlivePingDelaySeconds, // - int
    [Display(Name = "Grpc:KeepAlive:PingTimeoutSeconds")] KeepAlivePingTimeoutSeconds, // - int
    #endregion Grpc

    #region InterService
    [Display(Name = "InterService:AuthMode")] InterServiceAuthMode, // - string (Jwt | Mtls | ServiceMesh)
    [Display(Name = "InterService:RequireAuth")] InterServiceRequireAuth, // - bool
    [Display(Name = "InterService:UseMtls")] InterServiceUseMTLS, // - bool
    [Display(Name = "InterService:AllowedIdentities")] InterServiceAllowedIdentities, // - string (comma-separated CN/SAN/SPIFFE IDs)
    [Display(Name = "InterService:ServiceMesh:TrustDomain")] InterServiceServiceMeshTrustDomain, // - string
    [Display(Name = "InterService:ServiceMesh:TrustedProxyIps")] InterServiceTrustedProxyIps, // - string (comma-separated IPs/CIDRs)
    [Display(Name = "InterService:Certificate:AutoGenerate")] InterServiceAutoGenerateCertificates, // - bool
    [Display(Name = "InterService:Certificate:ValidityDays")] InterServiceCertificateValidityDays, // - int
    [Display(Name = "InterService:Certificate:StoragePath")] InterServiceCertificateStoragePath, // - string
    [Display(Name = "InterService:Certificate:ServerSanHosts")] InterServiceServerSanHosts, // - string (comma-separated DNS/IP SANs)
    [Display(Name = "InterService:Certificate:CaPath")] InterServiceCACertPath, // - string
    [Display(Name = "InterService:Certificate:Client:Path")] InterServiceClientCertPath, // - string
    [Display(Name = "InterService:Certificate:Client:Password")] InterServiceClientCertPassword, // - string
    [Display(Name = "InterService:Certificate:Server:Path")] InterServiceServerCertPath, // - string
    [Display(Name = "InterService:Certificate:Server:Password")] InterServiceServerCertPassword, // - string
    [Display(Name = "InterService:Jwt:SecretKey")] InterServiceSecretKey, // - string
    [Display(Name = "InterService:Jwt:TokenLifetimeMinutes")] InterServiceTokenLifetimeMinutes, // - int
    [Display(Name = "InterService:Jwt:KeyRotationMinutes")] InterServiceKeyRotationMinutes, // - int
    #endregion InterService

    #region Auth
    [Display(Name = "Auth:Jwt:SigningKey")] JwtTokensKey, // - string
    [Display(Name = "Auth:Jwt:ValidIssuers")]
    [LegacyConfigKey("JwtSettings:ValidIssuers")]
    ValidIssuers, // - string
    [Display(Name = "Auth:Jwt:ValidAudiences")]
    [LegacyConfigKey("JwtSettings:ValidAudiences")]
    ValidAudiences, // - string
    [Display(Name = "Auth:Jwt:LoginTokenExpiresMinutes")] LoginTokenExpiresTime, // - int (480 default)
    [Display(Name = "Auth:Jwt:RefreshTokenExpiresMinutes")] RefreshTokenExpiredTime, // - int (refresh/cache TTL in minutes)
    [Display(Name = "Auth:Cookie:Name")] CookieAuthenName, // - string
    [Display(Name = "Auth:Cookie:Domain")] CookieDomain, // - string
    [Display(Name = "Auth:DataProtection:AutomaticKeyGeneration")] IsUseDataProtectionAutomaticKeyGeneration, // - bool
    [Display(Name = "Auth:AutomaticKeyGeneration")] IsAutomaticKeyGeneration, // - bool
    #endregion Auth

    #region Databases
    // PostgreSQL
    [Display(Name = "Databases:Postgres:Enabled")] IsUsePostgres, // - bool
    [Display(Name = "Databases:Postgres:ConnectionString")] PostgresConnectionString, // - string
    [Display(Name = "Databases:Postgres:ConnectionNumber")] PostgresConnectionNumber, // - int
    [Display(Name = "Databases:Postgres:ReadReplicaConnectionStrings")] PostgresReadReplicaConnectionStrings, // - string

    // Cassandra / ScyllaDB
    [Display(Name = "Databases:Cassandra:Enabled")] IsUseCassandra, // - bool
    [Display(Name = "Databases:Cassandra:ConnectionString")] CassandraConnectionString, // - string
    [Display(Name = "Databases:Cassandra:KeySpace")] CassandraKeySpace, // - string
    [Display(Name = "Databases:Cassandra:ConnectionNumber")] CassandraConnectionNumber, // - int

    // Redis / Dragonfly
    [Display(Name = "Databases:Redis:Enabled")] IsUseRedisCache, // - bool
    [Display(Name = "Databases:Redis:ConnectionString")]
    [LegacyConfigKey("RedisConnectionString")]
    RedisConnectString, // - string
    [Display(Name = "Databases:Redis:ConnectionNumber")] RedisConnectionNumber, // - int

    // Elasticsearch
    [Display(Name = "Databases:ElasticSearch:Enabled")] IsUseElasticSearch, // - bool
    [Display(Name = "Databases:ElasticSearch:ConnectionStrings")]
    [LegacyConfigKey("ElasticSearchConnectionString")]
    ElasticSearchConnectStrings, // - string
    [Display(Name = "Databases:ElasticSearch:ConnectionNumber")] ElasticSearchConnectionNumber, // - int

    // YugabyteDB (YSQL)
    [Display(Name = "Databases:YugaBytePg:Enabled")] IsUseYugaBytePg, // - bool
    [Display(Name = "Databases:YugaBytePg:ConnectionStrings")]
    [LegacyConfigKey("YugaByteConnectionString")]
    YugaBytePgConnectStrings, // - string
    [Display(Name = "Databases:YugaBytePg:ConnectionNumber")]
    [LegacyConfigKey("YugaByteConnectionNumber")]
    YugaBytePgConnectionNumber, // - int

    // Microsoft SQL Server
    [Display(Name = "Databases:Mssql:Enabled")] IsUseMssql, // - bool
    [Display(Name = "Databases:Mssql:ConnectionString")] MssqlConnectionString, // - string
    [Display(Name = "Databases:Mssql:ConnectionNumber")] MssqlConnectionNumber, // - int
    [Display(Name = "Databases:Mssql:ReadReplicaConnectionStrings")] MssqlReadReplicaConnectionStrings, // - string

    // ClickHouse
    [Display(Name = "Databases:ClickHouse:Enabled")] IsUseClickhouse, // - bool
    [Display(Name = "Databases:ClickHouse:ConnectionString")]
    [LegacyConfigKey("ClickHouseConnectionString")]
    ClickhouseConnectionString, // - string
    [Display(Name = "Databases:ClickHouse:ConnectionNumber")]
    [LegacyConfigKey("ClickHouseConnectionNumber")]
    ClickhouseConnectionNumber, // - int
    [Display(Name = "Databases:ClickHouse:ReadReplicaConnectionStrings")]
    [LegacyConfigKey("ClickHouseReadReplicaConnectionStrings")]
    ClickhouseReadReplicaConnectionStrings, // - string

    // MySQL
    [Display(Name = "Databases:MySql:Enabled")] IsUseMySql, // - bool
    [Display(Name = "Databases:MySql:ConnectionString")] MySqlConnectionString, // - string
    [Display(Name = "Databases:MySql:ConnectionNumber")] MySqlConnectionNumber, // - int
    [Display(Name = "Databases:MySql:ReadReplicaConnectionStrings")] MySqlReadReplicaConnectionStrings, // - string

    // Neo4j
    [Display(Name = "Databases:Neo4j:Enabled")] IsUseNeo4j, // - bool
    [Display(Name = "Databases:Neo4j:ConnectionString")] Neo4jConnectionString, // - string (bolt://host:7687)
    [Display(Name = "Databases:Neo4j:ConnectionNumber")] Neo4jConnectionNumber, // - int
    [Display(Name = "Databases:Neo4j:DatabaseName")] Neo4jDatabaseName, // - string (default: "neo4j")

    // MongoDB
    [Display(Name = "Databases:MongoDb:Enabled")] IsUseMongoDb, // - bool
    [Display(Name = "Databases:MongoDb:ConnectionString")] MongoDbConnectionString, // - string
    [Display(Name = "Databases:MongoDb:DatabaseName")] MongoDbDatabaseName, // - string
    [Display(Name = "Databases:MongoDb:CollectionName")] MongoDbCollectionName, // - string
    [Display(Name = "Databases:MongoDb:ConnectionNumber")] MongoDbConnectionNumber, // - int

    // DuckDB
    [Display(Name = "Databases:DuckDb:Enabled")] IsUseDuckDb, // - bool
    [Display(Name = "Databases:DuckDb:ConnectionString")] DuckDbConnectionString, // - string
    [Display(Name = "Databases:DuckDb:ConnectionNumber")] DuckDbConnectionNumber, // - int

    // SQLite
    [Display(Name = "Databases:Sqlite:Enabled")] IsUseSqlite, // - bool
    [Display(Name = "Databases:Sqlite:ConnectionString")] SqliteConnectionString, // - string
    [Display(Name = "Databases:Sqlite:ConnectionNumber")] SqliteConnectionNumber, // - int

    // MinIO Object Storage
    [Display(Name = "Databases:MinIo:Enabled")] IsUseMinIo, // - bool
    [Display(Name = "Databases:MinIo:ConnectionString")] MinIoConnectionString, // - string
    [Display(Name = "Databases:MinIo:Endpoint")] MinIoEndpoint, // - string
    [Display(Name = "Databases:MinIo:AccessKey")] MinIoAccessKey, // - string
    [Display(Name = "Databases:MinIo:SecretKey")] MinIoSecretKey, // - string
    [Display(Name = "Databases:MinIo:ConnectionNumber")] MinIoConnectionNumber, // - int
    #endregion Databases

    #region Messaging
    // RabbitMQ
    [Display(Name = "Messaging:RabbitMq:Enabled")] IsUseRabbitMq, // - bool
    [Display(Name = "Messaging:RabbitMq:ConnectionString")] RabbitMqConnection, // - string
    [Display(Name = "Messaging:RabbitMq:ExchangeName")] RabbitMqExchangeName, // - string

    // Kafka / Redpanda
    [Display(Name = "Messaging:Kafka:Enabled")] IsUseKafka, // - bool
    [Display(Name = "Messaging:Kafka:BootstrapServers")] KafkaConnection, // - string
    [Display(Name = "Messaging:Kafka:TopicName")] KafkaTopicName, // - string
    [Display(Name = "Messaging:Kafka:Sasl:Username")] SaslUsername, // - string
    [Display(Name = "Messaging:Kafka:Sasl:Password")] SaslPassword, // - string
    #endregion Messaging

    #region Media
    [Display(Name = "Media:Enabled")] IsUseTusMedia, // - bool
    [Display(Name = "Media:UploadEndpoint")] MediaUploadEndpoint, // - string (e.g. /api/Media/Upload)
    [Display(Name = "Media:TempStoragePath")] MediaTempStoragePath, // - string
    [Display(Name = "Media:PublicStoragePath")] MediaPublicStoragePath, // - string
    [Display(Name = "Media:DownloadUrlPrefix")] MediaDownloadUrlPrefix, // - string (e.g. /api/Media/Download)
    [Display(Name = "Media:DeleteTempOnSuccess")] MediaDeleteTempOnSuccess, // - bool (default true)
    [Display(Name = "Media:EnablePublicDownload")] IsMediaEnablePublicDownload, // - bool (default false)
    [Display(Name = "Media:AllowedExtensions")] MediaAllowedExtensions, // - string (e.g. .jpg,.png,.mp4) or *
    [Display(Name = "Media:MaxFileSizeBytes")] MediaMaxFileSize, // - long (bytes)
    [Display(Name = "Media:EnableDelete")] IsMediaDeleteEnabled, // - bool (default false)
    [Display(Name = "Media:CdnUrl")] MediaCdnUrl, // - string (e.g. https://cdn.example.com)
    #endregion Media

    #region Observability
    [Display(Name = "Observability:MiddlewareLogger:Enabled")] IsUseMiddlewareLogger, // - bool
    [Display(Name = "Observability:Tracker:Enabled")] IsUseTrackerLogPipeline, // - bool
    [Display(Name = "Observability:Tracker:CapturePayload")] TrackerLogCapturePayload, // - bool
    #endregion Observability
}
