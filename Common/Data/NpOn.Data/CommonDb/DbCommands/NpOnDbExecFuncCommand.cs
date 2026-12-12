using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Common.Extensions.NpOn.CommonDb.DbCommands;

public class NpOnDbExecFuncCommand : INpOnDbExecFuncCommand
{
    private readonly EDb _eDb;
    private readonly string? _funcName;
    private readonly EDbLanguage? _dbLanguage;
    private readonly ILogger<NpOnDbCommand> _logger = new Logger<NpOnDbCommand>(new NullLoggerFactory());
    public List<INpOnDbCommandParam>? Parameters { get; }
    private bool _isFetchKeyInfo = false;
    private EDbAccessMode _accessMode = EDbAccessMode.Unspecified;
    private bool? _isIdempotentRead;
    public bool IsFetchKeyInfo => _isFetchKeyInfo;
    public virtual EDbAccessMode AccessMode => _accessMode;
    public virtual bool IsIdempotentRead => _isIdempotentRead ?? (AccessMode == EDbAccessMode.Read);

    /// <summary>
    /// Sets the runtime access mode (<see cref="EDbAccessMode.Read"/> or <see cref="EDbAccessMode.Write"/>) on this function command.
    /// </summary>
    public NpOnDbExecFuncCommand WithAccessMode(EDbAccessMode accessMode, bool? isIdempotentRead = null)
    {
        _accessMode = accessMode;
        if (isIdempotentRead.HasValue)
            _isIdempotentRead = isIdempotentRead.Value;
        return this;
    }

    /// <summary>
    /// Applies declarative <see cref="EQueryAccessMode"/> from <c>tblmaster</c>, keeping <c>ReadPrimary</c>
    /// pinned to Primary while preserving idempotent read retry safety.
    /// </summary>
    public NpOnDbExecFuncCommand WithQueryAccessMode(EQueryAccessMode queryAccessMode)
    {
        _accessMode = queryAccessMode.ToDbAccessMode();
        _isIdempotentRead = queryAccessMode is EQueryAccessMode.Read or EQueryAccessMode.ReadPrimary;
        return this;
    }

    public NpOnDbExecFuncCommand(EDb eDb, string? funcName, IEnumerable<INpOnDbCommandParam>? parameters,
        bool isFetchKeyInfo = false)
    {
        if (string.IsNullOrWhiteSpace(funcName))
            return; // funcName endpoint does not null or empty
        Parameters = parameters?.ToList();
        _isFetchKeyInfo = isFetchKeyInfo;
        _funcName = funcName;
        try
        {
            _eDb = eDb;
            _dbLanguage = _eDb.ChooseLanguage();
        }
        catch (NotSupportedException ex)
        {
            _logger.LogError(ex.Message);
        }
    }

    protected virtual bool CheckValid()
    {
        return true; // default 
    }

    // implements
    public bool IsValidCommandText => CheckValid();

    public string FuncName => _funcName ?? string.Empty;

    public EDb DataBaseType => _eDb;

    public EDbLanguage? DatabaseLanguage => _dbLanguage;
}