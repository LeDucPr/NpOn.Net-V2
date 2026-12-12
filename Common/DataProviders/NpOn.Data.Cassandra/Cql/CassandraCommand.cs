using Cassandra;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;

namespace Common.Infrastructures.NpOn.CassandraExtCm.Cql;

public class CassandraCommand : NpOnDbCommand
{
    public ConsistencyLevel? ConsistencyLevel { get; private set; }
    public ConsistencyLevel? SerialConsistencyLevel { get; private set; }

    private CassandraCommand(string? commandText, List<INpOnDbCommandParam>? parameters = null)
        : base(EDb.Cassandra, commandText, parameters)
    {
    }

    public static CassandraCommand Create(
        string? commandText,
        List<INpOnDbCommandParam>? parameters = null,
        ConsistencyLevel? consistencyLevel = null,
        ConsistencyLevel? serialConsistencyLevel = null)
    {
        return new CassandraCommand(commandText, parameters)
        {
            ConsistencyLevel = consistencyLevel,
            SerialConsistencyLevel = serialConsistencyLevel
        };
    }

    public CassandraCommand WithConsistencyLevel(ConsistencyLevel? consistencyLevel)
    {
        ConsistencyLevel = consistencyLevel;
        return this;
    }

    public CassandraCommand WithSerialConsistencyLevel(ConsistencyLevel? serialConsistencyLevel)
    {
        SerialConsistencyLevel = serialConsistencyLevel;
        return this;
    }
}
