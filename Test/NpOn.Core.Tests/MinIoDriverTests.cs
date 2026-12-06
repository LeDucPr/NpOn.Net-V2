using System.Text;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Infrastructures.NpOn.MinIoExtCm.Commands;
using Common.Infrastructures.NpOn.MinIoExtCm.Connections;
using Common.Infrastructures.NpOn.MinIoExtCm.Results;
using Xunit;

namespace NpOn.Core.Tests;

public class MinIoDriverTests
{
    [Fact]
    public void MinIo_EnumAndConnectOptions_ShouldValidateRequiredFields()
    {
        Assert.True(EDb.MinIo.IsValid());

        var emptyOpt = new MinIoConnectOptions();
        Assert.False(emptyOpt.IsConnectValid());

        var validOpt = new MinIoConnectOptions()
            .SetEndpoint("minio.med-archive.local:9000")
            .SetCredentials("hipaa_admin", "super_secret_key_123")
            .SetRegion("ap-southeast-1")
            .SetUseSsl(true)
            .SetDefaultBucket("dicom-archive")
            .SetObjectLock(new MinIoObjectLockConfig
            {
                Mode = EMinIoRetentionMode.Compliance,
                RetentionYears = 7,
                LegalHoldEnabled = true
            });

        Assert.True(validOpt.IsConnectValid());
        Assert.Equal("minio.med-archive.local:9000", validOpt.Endpoint);
        Assert.Equal("ap-southeast-1", validOpt.Region);
        Assert.Equal("dicom-archive", validOpt.DefaultBucket);
        Assert.True(validOpt.ObjectLock!.IsHipaaWormCompliant());
    }

    [Fact]
    public void MinIo_HipaaWormRetentionPolicy_ShouldEnforce7To10YearsCompliance()
    {
        var baseUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var valid7Yr = new MinIoObjectLockConfig { Mode = EMinIoRetentionMode.Compliance, RetentionYears = 7 };
        Assert.True(valid7Yr.IsHipaaWormCompliant());
        valid7Yr.ValidateHipaaWormCompliance();
        Assert.Equal(new DateTime(2033, 1, 1, 0, 0, 0, DateTimeKind.Utc), valid7Yr.ComputeRetainUntilDateUtc(baseUtc));

        var valid10Yr = new MinIoObjectLockConfig { Mode = EMinIoRetentionMode.Compliance, RetentionYears = 10 };
        Assert.True(valid10Yr.IsHipaaWormCompliant());
        valid10Yr.ValidateHipaaWormCompliance();
        Assert.Equal(new DateTime(2036, 1, 1, 0, 0, 0, DateTimeKind.Utc), valid10Yr.ComputeRetainUntilDateUtc(baseUtc));

        var governanceOnly = new MinIoObjectLockConfig { Mode = EMinIoRetentionMode.Governance, RetentionYears = 7 };
        Assert.False(governanceOnly.IsHipaaWormCompliant());
        Assert.Throws<InvalidOperationException>(() => governanceOnly.ValidateHipaaWormCompliance());

        var tooShort = new MinIoObjectLockConfig { Mode = EMinIoRetentionMode.Compliance, RetentionYears = 5 };
        Assert.False(tooShort.IsHipaaWormCompliant());
        Assert.Throws<ArgumentOutOfRangeException>(() => tooShort.ValidateHipaaWormCompliance());

        var tooLong = new MinIoObjectLockConfig { Mode = EMinIoRetentionMode.Compliance, RetentionYears = 15 };
        Assert.False(tooLong.IsHipaaWormCompliant());
        Assert.Throws<ArgumentOutOfRangeException>(() => tooLong.ValidateHipaaWormCompliance());
    }

    [Fact]
    public void MinIo_DicomAndWaveformCommandFactories_ShouldPopulateMetadataAndContentType()
    {
        var dicomBytes = new byte[] { 0x44, 0x49, 0x43, 0x4D };
        var dicomCmd = MinIoCommand.CreateDicomUpload(
            "dicom-worm",
            "2026/06/study-123/slice-001.dcm",
            dicomBytes,
            "1.2.840.113619.2.55.3",
            "MR");

        Assert.Equal(EMinIoOperation.PutObject, dicomCmd.Operation);
        Assert.Equal("application/dicom", dicomCmd.ContentType);
        Assert.Equal("1.2.840.113619.2.55.3", dicomCmd.Metadata!["x-amz-meta-dicom-study-uid"]);
        Assert.Equal("MR", dicomCmd.Metadata["x-amz-meta-dicom-modality"]);
        Assert.Equal("HIPAA-WORM", dicomCmd.Metadata["x-amz-meta-compliance"]);
        Assert.True(dicomCmd.ObjectLockConfig!.IsHipaaWormCompliant());

        var waveformCmd = MinIoCommand.CreateWaveformUpload(
            "waveform-lake",
            "ecg/2026/06/dev-01.parquet",
            Encoding.UTF8.GetBytes("PAR1"),
            "dev-01",
            500);

        Assert.Equal("application/vnd.apache.parquet", waveformCmd.ContentType);
        Assert.Equal("dev-01", waveformCmd.Metadata!["x-amz-meta-device-id"]);
        Assert.Equal("500", waveformCmd.Metadata["x-amz-meta-sampling-hz"]);
    }

    [Fact]
    public void MinIo_IcebergClickHouseUriBuilder_ShouldBuildParameterizedQueriesAndRejectInjection()
    {
        var (s3Sql, s3Params) = IcebergClickHouseUriBuilder.BuildParameterizedS3Query(
            "minio.internal:9000",
            useSsl: true,
            bucketName: "clinical-lake",
            objectPath: "waveforms/2026/06/*.parquet",
            format: "Parquet",
            selectColumns: ["patient_id", "recorded_at", "spo2"],
            limit: 1000);

        Assert.Contains("FROM s3({s3_uri:String}, {s3_access_key:String}, {s3_secret_key:String}, {s3_format:String}) LIMIT 1000", s3Sql);
        Assert.Equal("https://minio.internal:9000/clinical-lake/waveforms/2026/06/*.parquet", s3Params["s3_uri"]);
        Assert.Equal("Parquet", s3Params["s3_format"]);

        var (icebergSql, icebergParams) = IcebergClickHouseUriBuilder.BuildParameterizedIcebergS3Query(
            "minio.internal:9000",
            useSsl: false,
            bucketName: "iceberg-warehouse",
            warehouseTablePath: "db/vitals_table");

        Assert.Contains("FROM icebergS3({iceberg_uri:String}, {s3_access_key:String}, {s3_secret_key:String})", icebergSql);
        Assert.Equal("http://minio.internal:9000/iceberg-warehouse/db/vitals_table", icebergParams["iceberg_uri"]);

        // Injection & path traversal rejections
        Assert.Throws<ArgumentException>(() =>
            IcebergClickHouseUriBuilder.ValidateAndBuildS3HttpUri("minio:9000", true, "valid-bucket", "../../etc/passwd"));
        Assert.Throws<ArgumentException>(() =>
            IcebergClickHouseUriBuilder.ValidateAndBuildS3HttpUri("minio:9000", true, "valid-bucket", "a.parquet'); DROP TABLE x;--"));
        Assert.Throws<ArgumentException>(() =>
            IcebergClickHouseUriBuilder.ValidateBucketName("INVALID_BUCKET!"));
        Assert.Throws<ArgumentException>(() =>
            IcebergClickHouseUriBuilder.BuildParameterizedS3Query("minio:9000", true, "valid-bucket", "a.parquet", "EvilFormat"));
        Assert.Throws<ArgumentException>(() =>
            IcebergClickHouseUriBuilder.BuildParameterizedS3Query("minio:9000", true, "valid-bucket", "a.parquet", "Parquet", ["id; DROP TABLE users"]));
    }

    [Fact]
    public async Task MinIo_WrapperResultAndDisconnectedDriver_ShouldBehaveCleanly()
    {
        var payload = new byte[] { 1, 2, 3, 4 };
        var res = new MinIoWrapperResult().SetObject(new MinIoObjectMetadata
        {
            BucketName = "dicom-worm",
            ObjectKey = "study/001.dcm",
            Size = 4,
            ETag = "abc123",
            ContentType = "application/dicom",
            RetentionMode = EMinIoRetentionMode.Compliance,
            LegalHoldEnabled = true
        }, payload);

        Assert.True(res.Status);
        Assert.Single(res.Objects);
        Assert.Equal(payload, res.Payload);
        Assert.Single(res.RowWrappers);
        var row = res.RowWrappers[0]!.GetRowWrapper();
        Assert.Equal("dicom-worm", row["bucket_name"].ValueAsObject);
        Assert.Equal("study/001.dcm", row["object_key"].ValueAsObject);
        Assert.Equal(4L, row["size"].ValueAsObject);
        Assert.Equal(true, row["legal_hold"].ValueAsObject);

        var opt = new MinIoConnectOptions()
            .SetEndpoint("127.0.0.1:9000")
            .SetCredentials("ak", "sk");
        await using var driver = new MinIoDriver(opt);
        var failRes = await driver.Execute(new MinIoCommand { Operation = EMinIoOperation.StatObject, BucketName = "b", ObjectKey = "k" });
        Assert.False(failRes.Status);
    }
}
