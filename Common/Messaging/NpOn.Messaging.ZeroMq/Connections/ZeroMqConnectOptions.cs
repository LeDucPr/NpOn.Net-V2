using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Microsoft.Extensions.Logging;

namespace Common.Infrastructures.NpOn.ZeroMqExtCm.Connections;

/// <summary>
/// Connection configuration options for NetMQ/ZeroMQ drivers.
/// </summary>
public class ZeroMqConnectOption : NpOnDbConnectOption<ZeroMqDriver>
{
    public IObjectPoolStore? PoolStore { get; set; }
    public bool IsServerMode { get; set; }

    public override bool IsConnectValid()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            Logger.LogError("ConnectionString is required for {OptionType}", GetType().Name);
            return false;
        }

        return base.IsValid();
    }

    public override bool IsValid(string? propertyName = null)
    {
        if (!base.IsValid())
            return false;

        if (propertyName == null)
            return true;

        return propertyName switch
        {
            nameof(SetConnectionString) => !string.IsNullOrWhiteSpace(ConnectionString),
            _ => false
        };
    }
}
