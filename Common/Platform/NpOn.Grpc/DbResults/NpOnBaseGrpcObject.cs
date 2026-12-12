namespace Common.Extensions.NpOn.ICommonDb.DbResults.Grpc;

/// <summary>
/// Base record for ReadModels mapped from gRPC tabular results via <see cref="FieldMap"/>.
/// </summary>
public abstract record NpOnBaseGrpcObject
{
    public abstract Dictionary<string, string>? FieldMap { get; protected set; }

    /// <summary>
    /// Initializes <see cref="FieldMap"/> on first use.
    /// </summary>
    public void CreateDefaultFieldMapper()
    {
        if (FieldMap is { Count: > 0 })
            throw new InvalidOperationException($"{nameof(FieldMap)} is already initialized.");
        BaseFieldMapper();
    }

    protected virtual void BaseFieldMapper()
    {
        FieldMap ??= new Dictionary<string, string>();
        FieldMapper();
    }

    protected abstract void FieldMapper();
}
