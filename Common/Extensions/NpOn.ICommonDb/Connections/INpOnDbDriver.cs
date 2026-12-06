using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;

namespace Common.Extensions.NpOn.ICommonDb.Connections;

public interface INpOnDbDriver
{
    string Name { get; }
    string Version { get; }
    public bool IsValidSession { get; }
    public INpOnConnectOption Option { get; }
    bool IsBusy { get; set; }
    DateTime CreatedUtc => DateTime.UtcNow;
    DateTime LastUsedUtc => DateTime.UtcNow;
    void TouchLastUsed() { }
    EDbPoolStrategy? PreferredPoolStrategy => null;
    void ResetSessionTimeout();
    Task ConnectAsync(CancellationToken cancellationToken);
    Task DisconnectAsync();
    Task<INpOnWrapperResult> Execute(IBaseNpOnDbCommand? command);
    Task<List<T>> QueryAsync<T>(IBaseNpOnDbCommand? command) where T : class;

    Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>> ExecuteWithTransaction(
        IEnumerable<IBaseNpOnDbCommand> commands,
        CancellationToken cancellationToken = default);

    Task<bool> IsAliveAsync(CancellationToken cancellationToken = default);
}