using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Common.Extensions.NpOn.CommonDb.DbCommands;

public class NpOnDbCommand : INpOnDbCommand
{
    private readonly EDb _eDb;
    private readonly EDbLanguage? _dbLanguage;
    private readonly ILogger<NpOnDbCommand> _logger = new Logger<NpOnDbCommand>(new NullLoggerFactory());
    private List<INpOnDbCommandParam>? _parameters;
    private readonly bool _isFetchKeyInfo;
    private EDbAccessMode _accessMode = EDbAccessMode.Unspecified;
    private bool? _isIdempotentRead;

    public NpOnDbCommand(EDb eDb, string? commandText, bool isFetchKeyInfo = false)
    {
        CommandText = commandText ?? string.Empty;
        _isFetchKeyInfo = isFetchKeyInfo;
        try
        {
            _eDb = eDb;
            _dbLanguage = _eDb.ChooseLanguage();
            CommandText = commandText;
        }
        catch (NotSupportedException ex)
        {
            _logger.LogError(ex.Message);
        }
    }


    public NpOnDbCommand(EDb eDb, string? commandText, List<INpOnDbCommandParam>? parameters, bool isFetchKeyInfo = false)
    {
        CommandText = commandText ?? string.Empty;
        _isFetchKeyInfo = isFetchKeyInfo;
        try
        {
            _eDb = eDb;
            _dbLanguage = _eDb.ChooseLanguage();
            CommandText = commandText;
            _parameters = parameters;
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

    public string CommandText => field ?? string.Empty;

    public EDb DataBaseType => _eDb;

    public EDbLanguage? DatabaseLanguage => _dbLanguage;

    public List<INpOnDbCommandParam>? Parameters => _parameters;
    
    public bool IsFetchKeyInfo => _isFetchKeyInfo;

    public virtual EDbAccessMode AccessMode => _accessMode;

    public virtual bool IsIdempotentRead => _isIdempotentRead ?? (AccessMode == EDbAccessMode.Read);

    /// <summary>
    /// Sets the runtime access mode (<see cref="EDbAccessMode.Read"/> or <see cref="EDbAccessMode.Write"/>) on this command.
    /// </summary>
    public NpOnDbCommand WithAccessMode(EDbAccessMode accessMode, bool? isIdempotentRead = null)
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
    public NpOnDbCommand WithQueryAccessMode(EQueryAccessMode queryAccessMode)
    {
        _accessMode = queryAccessMode.ToDbAccessMode();
        _isIdempotentRead = queryAccessMode is EQueryAccessMode.Read or EQueryAccessMode.ReadPrimary;
        return this;
    }
}
