using System.ComponentModel.DataAnnotations;

namespace Common.Extensions.NpOn.CommonEnums;

public enum EErrorCode
{
    [Display(Name = "No Error Code")]
    NoErrorCode = 0,
    [Display(Name = "Success")]
    Success = 1,
    [Display(Name = "Fail")]
    Fail = 2,
    [Display(Name = "Comment Limit Reached")]
    ErrorCommentLimit = 3,
    [Display(Name = "Comment Time Restricted")]
    ErrorCommentTime = 4,
    
    // HTTP Status Code Style
    [Display(Name = "Not Found")]
    NotFound = 404,
    [Display(Name = "User Not Found")]
    UserNotFound = 404, // Can be the same as NotFound or a more specific one
    [Display(Name = "Unauthorized")]
    Unauthorized = 401,
    [Display(Name = "Permission Denied")]
    PermissionDeny = 403,
    [Display(Name = "Concurrency Conflict")]
    ConcurrencyConflict = 409,
    
    // Internal Errors
    [Display(Name = "Internal Exception")]
    InternalExceptions = 500,
    [Display(Name = "Null Request Exception")]
    NullRequestExceptions = 501,
    [Display(Name = "Anti-XSS Violation")]
    AntiXss = 502,
    [Display(Name = "Does Not Exist")]
    NotExistExceptions = 503,
    [Display(Name = "User Null Exception")]
    UserNullException = 504,
    [Display(Name = "ID Null Exception")]
    IdNullException = 505,
    [Display(Name = "Current Website Null Exception")]
    CurrentWebsiteNullException = 506,
    [Display(Name = "Current Company Null Exception")]
    CurrentCompanyNullException = 507,
    [Display(Name = "Undefined Internal Exception")]
    InternalExceptionsNotDefine = 508,
    [Display(Name = "Internal Service Exception")]
    InternalExceptionsInService = 509,
    [Display(Name = "Account Password Already Configured")]
    AccountPasswordIsConfigured = 510,
    [Display(Name = "OTP Send Limit Reached")]
    OtpSendLimit = 511,
    [Display(Name = "OTP Verification Limit Reached")]
    OtpVerifyLimit = 512,
    [Display(Name = "Invalid OTP")]
    OtpInvalid = 513,
    [Display(Name = "Data Processing Error")]
    DataProcessingError = 530,
    [Display(Name = "Outbox Stale Claim Recovered")]
    OutboxStaleClaimRecovered = 531,
    [Display(Name = "Outbox Relay Max Retries Exceeded")]
    OutboxRelayMaxRetriesExceeded = 532,
    [Display(Name = "Reconciliation Divergence")]
    ReconciliationDivergence = 533,
    [Display(Name = "Audit Sink Partial Failure")]
    AuditSinkPartialFailure = 534,
    [Display(Name = "Inbox Causality Gap Dead Letter")]
    InboxCausalityGapDeadLetter = 535,
    [Display(Name = "Outbox Relay Transient Failure")]
    OutboxRelayTransientFailure = 536,

    // gRPC Specific Errors
    [Display(Name = "gRPC Error")]
    Grpc = 514,
    [Display(Name = "gRPC Unimplemented")]
    GrpcUnimplemented = 515,
    [Display(Name = "gRPC Unavailable")]
    GrpcUnavailable = 516,
    [Display(Name = "Broker Unavailable")]
    BrokerUnavailable = 516,
    [Display(Name = "gRPC Internal Error")]
    GrpcInternal = 517,
    [Display(Name = "gRPC Cancelled")]
    GrpcCancelled = 518,
    [Display(Name = "gRPC Deadline Exceeded")]
    GrpcDeadlineExceeded = 519,
    [Display(Name = "gRPC Not Found")]
    GrpcNotFound = 520,
    [Display(Name = "gRPC Already Exists")]
    GrpcAlreadyExists = 521,
    [Display(Name = "gRPC Permission Denied")]
    GrpcPermissionDenied = 522,
    [Display(Name = "gRPC Resource Exhausted")]
    GrpcResourceExhausted = 523,
    [Display(Name = "gRPC Failed Precondition")]
    GrpcFailedPrecondition = 524,
    [Display(Name = "gRPC Aborted")]
    GrpcAborted = 525,
    [Display(Name = "gRPC Out of Range")]
    GrpcOutOfRange = 526,
    [Display(Name = "gRPC Unauthenticated")]
    GrpcUnauthenticated = 527,
    [Display(Name = "gRPC Data Loss")]
    GrpcDataLoss = 528,
    [Display(Name = "gRPC Unknown Error")]
    GrpcUnknown = 529
}
