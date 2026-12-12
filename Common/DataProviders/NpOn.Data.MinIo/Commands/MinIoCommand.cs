using System.ComponentModel.DataAnnotations;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Infrastructures.NpOn.MinIoExtCm.Connections;

namespace Common.Infrastructures.NpOn.MinIoExtCm.Commands;

public enum EMinIoOperation : byte
{
    [Display(Name = "EnsureBucket")] EnsureBucket = 1,
    [Display(Name = "PutObject")] PutObject = 2,
    [Display(Name = "GetObject")] GetObject = 3,
    [Display(Name = "StatObject")] StatObject = 4,
    [Display(Name = "RemoveObject")] RemoveObject = 5,
    [Display(Name = "ListObjects")] ListObjects = 6,
    [Display(Name = "SetObjectRetention")] SetObjectRetention = 7,
    [Display(Name = "SetLegalHold")] SetLegalHold = 8,
}

public sealed class MinIoCommand : IBaseNpOnDbCommand
{
    public bool IsValidCommandText => !string.IsNullOrWhiteSpace(BucketName);
    public EDb DataBaseType => EDb.MinIo;
    public EDbLanguage? DatabaseLanguage => EDb.MinIo.ChooseLanguage();
    public List<INpOnDbCommandParam>? Parameters { get; set; }
    public bool IsFetchKeyInfo { get; set; }
    public EMinIoOperation Operation { get; set; }
    public string BucketName { get; set; } = string.Empty;
    public string ObjectKey { get; set; } = string.Empty;
    public byte[]? Payload { get; set; }
    public string ContentType { get; set; } = "application/octet-stream";
    public Dictionary<string, string>? Metadata { get; set; }
    public string? Prefix { get; set; }
    public bool Recursive { get; set; } = true;
    public MinIoObjectLockConfig? ObjectLockConfig { get; set; }

    public static MinIoCommand CreateDicomUpload(
        string bucketName,
        string objectKey,
        byte[] dicomBytes,
        string studyInstanceUid,
        string modality,
        MinIoObjectLockConfig? wormConfig = null)
    {
        var lockConfig = wormConfig ?? new MinIoObjectLockConfig
        {
            Mode = EMinIoRetentionMode.Compliance,
            RetentionYears = MinIoObjectLockConfig.HipaaMinRetentionYears,
            LegalHoldEnabled = false
        };
        lockConfig.ValidateHipaaWormCompliance();

        return new MinIoCommand
        {
            Operation = EMinIoOperation.PutObject,
            BucketName = bucketName,
            ObjectKey = objectKey,
            Payload = dicomBytes,
            ContentType = "application/dicom",
            ObjectLockConfig = lockConfig,
            Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["x-amz-meta-dicom-study-uid"] = studyInstanceUid,
                ["x-amz-meta-dicom-modality"] = modality,
                ["x-amz-meta-compliance"] = "HIPAA-WORM"
            }
        };
    }

    public static MinIoCommand CreateWaveformUpload(
        string bucketName,
        string objectKey,
        byte[] waveformBytes,
        string deviceId,
        int samplingRateHz,
        MinIoObjectLockConfig? wormConfig = null)
    {
        return new MinIoCommand
        {
            Operation = EMinIoOperation.PutObject,
            BucketName = bucketName,
            ObjectKey = objectKey,
            Payload = waveformBytes,
            ContentType = "application/vnd.apache.parquet",
            ObjectLockConfig = wormConfig,
            Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["x-amz-meta-device-id"] = deviceId,
                ["x-amz-meta-sampling-hz"] = samplingRateHz.ToString(),
                ["x-amz-meta-format"] = "parquet"
            }
        };
    }
}
