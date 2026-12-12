using System.Data;
using ClickHouse.Client;
using ClickHouse.Client.ADO;
using ClickHouse.Client.ADO.Parameters;
using ClickHouse.Client.ADO.Readers;
using ClickHouse.Client.Copy;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.Transactions;
using Common.Infrastructures.NpOn.ClickHouseExtCm.Results;

namespace Common.Infrastructures.NpOn.ClickHouseExtCm.Connections;

public class ClickHouseDriver : NpOnDbDriver
{
    protected ClickHouseConnection? Connection;
    protected readonly IObjectPool<ClickHouseResultSetWrapper>? ResultSetPool;

    public sealed override string Name { get; set; } = "NpOn-V2.ClickHouseDriver";
    public sealed override string Version { get; set; } = "1.0";

    public override bool IsValidSession => Connection is { State: ConnectionState.Open };
    public override EDbPoolStrategy? PreferredPoolStrategy => EDbPoolStrategy.NativeDriverPool;

    public ClickHouseDriver(INpOnConnectOption option, IObjectPoolStore? objectPoolStore = null) : base(option)
    {
        if (objectPoolStore != null)
        {
            ResultSetPool = objectPoolStore.GetPool(() => new ClickHouseResultSetWrapper());
        }
    }

    public override async Task ConnectAsync(CancellationToken cancellationToken)
    {
        if (IsValidSession) return;

        var stale = Interlocked.Exchange(ref Connection, null);
        if (stale != null)
        {
            try
            {
                await stale.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore errors disposing stale connection.
            }
        }

        Connection = new ClickHouseConnection(Option.ConnectionString);
        Connection.SetFormDataParameters(true);
        await Connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        Version = Connection.ServerVersion.AsEmptyString();
        Name = $"ClickHouse Server {Connection.DataSource}";
    }

    public override async Task DisconnectAsync()
    {
        var conn = Interlocked.Exchange(ref Connection, null);
        if (conn != null)
        {
            try
            {
                await conn.CloseAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore close errors on dropped sockets.
            }
            finally
            {
                try
                {
                    await conn.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Ignore dispose errors on dropped sockets.
                }
            }
        }
    }

    public override async Task<INpOnWrapperResult> Execute(IBaseNpOnDbCommand? command)
    {
        if (!IsValidSession || Connection == null)
            return CreateFailResult(EDbError.Connection);

        var (commandText, parameters) = CommandCustomBuilder(command);
        if (command == null || string.IsNullOrWhiteSpace(commandText))
            return CreateFailResult(EDbError.Command);

        return await ExecuteReaderInternalAsync(commandText, parameters, null, command.IsFetchKeyInfo);
    }

    /// <summary>
    /// High-throughput ClickHouse Native RowBinary bulk copy (zero SQL parameter parsing overhead).
    /// Streams thousands of rows in a single binary HTTP POST body.
    /// </summary>
    public async Task<INpOnWrapperResult> BulkInsertAsync(
        string tableName,
        IReadOnlyList<string> columnNames,
        IReadOnlyList<object?[]> rows,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tableName) || columnNames.Count == 0 || rows.Count == 0)
            return CreateFailResult(EDbError.Command);

        if (!IsValidSession) await ConnectAsync(cancellationToken).ConfigureAwait(false);
        if (!IsValidSession || Connection == null) return CreateFailResult(EDbError.Connection);

        try
        {
            using var bulkCopy = new ClickHouseBulkCopy(Connection)
            {
                DestinationTableName = tableName,
                ColumnNames = columnNames,
                BatchSize = Math.Max(rows.Count, 10_000),
                MaxDegreeOfParallelism = 4
            };

            await bulkCopy.InitAsync().ConfigureAwait(false);
            await bulkCopy.WriteToServerAsync(rows, cancellationToken).ConfigureAwait(false);

            ClickHouseResultSetWrapper resultSet;
            if (ResultSetPool != null)
            {
                resultSet = ResultSetPool.Get();
                resultSet.Reset();
                resultSet.ReturnToPool = w => ResultSetPool.Return(w);
            }
            else
            {
                resultSet = new ClickHouseResultSetWrapper();
            }

            resultSet.SetSuccess();
            return resultSet;
        }
        catch (ObjectDisposedException)
        {
            throw;
        }
        catch (InvalidOperationException) when (!IsValidSession)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return CreateFailResult(ex);
        }
        finally
        {
            ResetSessionTimeout();
        }
    }

    public override Task<Dictionary<IBaseNpOnDbCommand, INpOnWrapperResult>> ExecuteWithTransaction(
        IEnumerable<IBaseNpOnDbCommand> commands,
        CancellationToken cancellationToken = default)
    {
        // ClickHouse does not support ACID transactions.
        throw new NotSupportedException("ClickHouse does not support standard ACID transactions.");
    }

    protected override Task<INpOnDbTransaction> CreateTransaction(CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException("ClickHouse does not support standard ACID transactions.");
    }

    #region protected helpers

    protected INpOnWrapperResult CreateFailResult(EDbError error)
    {
        if (ResultSetPool != null)
        {
            var wrapper = ResultSetPool.Get();
            wrapper.Reset();
            wrapper.SetFail(error);
            wrapper.ReturnToPool = w => ResultSetPool.Return(w);
            return wrapper;
        }
        return new ClickHouseResultSetWrapper().SetFail(error);
    }

    protected INpOnWrapperResult CreateFailResult(Exception ex)
    {
        if (ResultSetPool != null)
        {
            var wrapper = ResultSetPool.Get();
            wrapper.Reset();
            wrapper.SetFail(ex);
            wrapper.ReturnToPool = w => ResultSetPool.Return(w);
            return wrapper;
        }
        return new ClickHouseResultSetWrapper().SetFail(ex);
    }

    protected async Task<INpOnWrapperResult> ExecuteReaderInternalAsync(
        string commandText,
        IEnumerable<INpOnDbCommandParam>? parameters,
        INpOnDbTransaction? transaction = null,
        bool fetchKeyInfo = false)
    {
        if (!IsValidSession) await ConnectAsync(default);
        if (!IsValidSession) return CreateFailResult(EDbError.Connection);

        try
        {
            using var chCommand = Connection!.CreateCommand();
            chCommand.CommandText = commandText;

            if (parameters != null)
            {
                foreach (var param in parameters)
                {
                    var chParam = new ClickHouseDbParameter { ParameterName = param.ParamName };
                    
                    EClickHouseDbType? targetChType = null;
                    if (param is INpOnDbCommandParam<EClickHouseDbType> typedParam)
                        targetChType = typedParam.ParamType;
                    else if (param.ParamType is EClickHouseDbType directEnum)
                        targetChType = directEnum;
                    else if (param.ParamType is int rawInt && Enum.IsDefined(typeof(EClickHouseDbType), rawInt))
                        targetChType = (EClickHouseDbType)rawInt;

                    var adoNetValue = ClickHouseUtils.ConvertToClickHouseType(param.ParamValue, targetChType);

                    string? clickHouseTypeName = ResolveClickHouseTypeName(targetChType, adoNetValue);
                    if (!string.IsNullOrEmpty(clickHouseTypeName))
                        chParam.ClickHouseType = clickHouseTypeName;

                    chParam.Value = adoNetValue ?? DBNull.Value;
                    chCommand.Parameters.Add(chParam);
                }
            }

            // ClickHouse doesn't use CommandBehavior the same way as SQL Server (KeyInfo etc.)
            // but we use ExecuteReaderAsync to get a stream.
            using var reader = (ClickHouseDataReader)await chCommand.ExecuteReaderAsync();

            ClickHouseResultSetWrapper resultSet;
            if (ResultSetPool != null)
            {
                resultSet = ResultSetPool.Get();
                resultSet.Reset();
                resultSet.ReturnToPool = w => ResultSetPool.Return(w);
            }
            else
            {
                resultSet = new ClickHouseResultSetWrapper();
            }

            resultSet.Init(reader);
            return resultSet;
        }
        catch (ClickHouseServerException)
        {
            throw; // System.Data.Common.DbException
        }
        catch (ObjectDisposedException)
        {
            throw;
        }
        catch (InvalidOperationException) when (!IsValidSession)
        {
            throw;
        }
        catch (Exception ex)
        {
            return CreateFailResult(ex);
        }
        finally
        {
            ResetSessionTimeout();
        }
    }

    private static (string CommandText, List<INpOnDbCommandParam>? Parameters) CommandCustomBuilder(
        IBaseNpOnDbCommand? command)
    {
        switch (command)
        {
            case INpOnDbCommand execCommand:
                return (execCommand.CommandText, execCommand.Parameters);

            case INpOnDbExecFuncCommand execFuncCommand:
            {
                List<string>? paramNames = execFuncCommand.Parameters?.Select(p => $"@{p.ParamName}").ToList();
                string paramNamesJoin = (paramNames != null && paramNames.Any())
                    ? string.Join(",", paramNames)
                    : string.Empty;
                string funcName = execFuncCommand.FuncName.Trim();
                // ClickHouse function call syntax: SELECT funcName(args)
                string commandText = $"SELECT {funcName}({paramNamesJoin})";
                return (commandText, execFuncCommand.Parameters);
            }
            default:
                return (string.Empty, null);
        }
    }

    internal static string? ResolveClickHouseTypeName(EClickHouseDbType? targetType, object? adoNetValue)
    {
        if (!targetType.HasValue || targetType.Value == EClickHouseDbType.Unknown)
            return null;

        bool isNull = adoNetValue == null || adoNetValue == DBNull.Value;

        string? baseType = targetType.Value switch
        {
            EClickHouseDbType.Int8 => "Int8",
            EClickHouseDbType.Int16 => "Int16",
            EClickHouseDbType.Int32 => "Int32",
            EClickHouseDbType.Int64 => "Int64",
            EClickHouseDbType.UInt8 => "UInt8",
            EClickHouseDbType.UInt16 => "UInt16",
            EClickHouseDbType.UInt32 => "UInt32",
            EClickHouseDbType.UInt64 => "UInt64",
            EClickHouseDbType.Float32 => "Float32",
            EClickHouseDbType.Float64 => "Float64",
            EClickHouseDbType.Decimal => "Decimal(18, 4)",
            EClickHouseDbType.String => "String",
            EClickHouseDbType.FixedString => adoNetValue is byte[] bytes
                ? $"FixedString({Math.Max(1, bytes.Length)})"
                : "String",
            EClickHouseDbType.Date => "Date",
            EClickHouseDbType.Date32 => "Date32",
            EClickHouseDbType.DateTime => "DateTime('UTC')",
            EClickHouseDbType.DateTime64 => "DateTime64(3, 'UTC')",
            EClickHouseDbType.UUID => "UUID",
            EClickHouseDbType.IPv4 => "IPv4",
            EClickHouseDbType.IPv6 => "IPv6",
            EClickHouseDbType.Bool => "Bool",
            EClickHouseDbType.Object => adoNetValue is string ? "String" : null,
            EClickHouseDbType.Enum8 or EClickHouseDbType.Enum16 => adoNetValue is string ? "String" : null,
            // Composite parameterized types (Array(T), Tuple(...), Map(K,V)) cannot be parsed without inner type args;
            // returning null lets ClickHouse.Client infer the exact parameterized type from the CLR value.
            EClickHouseDbType.Array or EClickHouseDbType.Tuple or EClickHouseDbType.Map => null,
            _ => null
        };

        if (baseType == null)
            return null;

        return isNull ? $"Nullable({baseType})" : baseType;
    }

    #endregion
}
