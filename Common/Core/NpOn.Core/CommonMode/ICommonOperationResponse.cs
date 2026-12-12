using Common.Extensions.NpOn.CommonEnums;

namespace Common.Extensions.NpOn.CommonMode;

/// <summary>
/// Neutral operation response contract shared across core, Saga, and transport layers
/// without coupling domain or transaction helpers to gRPC contracts.
/// </summary>
public interface ICommonOperationResponse
{
    /// <summary>
    /// Gets or sets a value indicating whether the operation succeeded.
    /// </summary>
    bool Status { get; set; }

    /// <summary>
    /// Gets or sets the domain or infrastructure error code when the operation fails.
    /// </summary>
    EErrorCode? ErrorCode { get; set; }

    /// <summary>
    /// Gets or sets the collection of informational or error messages produced by the operation.
    /// </summary>
    List<string>? ErrorMessages { get; set; }

    /// <summary>
    /// Gets the joined message string built from <see cref="ErrorMessages"/>.
    /// </summary>
    string? Message { get; }

    /// <summary>
    /// Marks the operation as successful with <see cref="EErrorCode.NoErrorCode"/>.
    /// </summary>
    void SetSuccess();

    /// <summary>
    /// Marks the operation as successful and appends an informational message.
    /// </summary>
    void SetSuccess(string message);

    /// <summary>
    /// Marks the operation as failed using the display message of <paramref name="code"/>.
    /// </summary>
    void SetFail(EErrorCode code);

    /// <summary>
    /// Marks the operation as failed with an explicit message and error code.
    /// </summary>
    void SetFail(string? message, EErrorCode code = EErrorCode.NoErrorCode);

    /// <summary>
    /// Marks the operation as failed from an exception and error code.
    /// </summary>
    void SetFail(Exception ex, EErrorCode code = EErrorCode.NoErrorCode);

    /// <summary>
    /// Marks the operation as failed with multiple messages and an error code.
    /// </summary>
    void SetFail(IEnumerable<string>? messages, EErrorCode code = EErrorCode.NoErrorCode);
}
