using Common.Extensions.NpOn.BaseDbFactory.FactoryResults;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Infrastructures.NpOn.MinIoExtCm.Connections;

namespace Common.Infrastructures.DbFactories.NpOn.MinIoFactory.FactoryResults;

/// <summary>
/// Driver factory responsible for creating pooled <see cref="MinIoDriver"/> connections.
/// </summary>
public class MinIoDriverFactory : BaseDbDriverFactory
{
    /// <summary>
    /// Initializes a new instance of <see cref="MinIoDriverFactory"/>.
    /// </summary>
    public MinIoDriverFactory(INpOnConnectOption option, int connectionNumber = 1)
        : base(EDb.MinIo, option, connectionNumber)
    {
    }

    /// <inheritdoc />
    protected override NpOnDbConnection InitConnection() => CreateMinIoConnection(Option);

    private NpOnDbConnection CreateMinIoConnection(INpOnConnectOption? option)
    {
        if (option == null)
        {
            throw new InvalidOperationException(
                "Connection options have not been set or are invalid. Call WithOptions() with valid options before creating connections.");
        }

        if (option is not MinIoConnectOptions minIoOptions)
        {
            throw new ArgumentException("Invalid options for MinIO. Expected MinIoConnectOptions.", nameof(option));
        }

        INpOnDbDriver driver = new MinIoDriver(minIoOptions);
        return new NpOnDbConnection<MinIoDriver>(driver);
    }
}
