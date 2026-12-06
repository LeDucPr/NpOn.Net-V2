using System.ComponentModel.DataAnnotations;

namespace Common.Extensions.NpOn.CommonEnums.DatabaseEnums;

public enum EDbLanguage //: Int32
{
    [Display(Name = "Unknown")] Unknown = 1 << 0,
    [Display(Name = "Sql")] Sql = 1 << 1,
    [Display(Name = "Cql")] Cql = 1 << 2,
    [Display(Name = "Bson")] Bson = 1 << 3,
    [Display(Name = "Json")] Json = 1 << 4,
    [Display(Name = "Cypher")] Cypher = 1 << 5, // Neo4j / Memgraph / openCypher compatible
    [Display(Name = "ObjectStorage")] ObjectStorage = 1 << 6, // MinIO / S3 / Apache Iceberg
    [Display(Name = "Messaging")] Messaging = 1 << 7, // MQTT 5.0 / NATS JetStream
}