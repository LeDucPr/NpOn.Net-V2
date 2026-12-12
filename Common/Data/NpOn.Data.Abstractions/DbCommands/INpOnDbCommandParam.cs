namespace Common.Extensions.NpOn.ICommonDb.DbCommands;

public interface INpOnDbCommandParam
{
    public string ParamName { get; set; }
    public object? ParamValue { get; set; }
    public object? ParamType => null;
}

public interface INpOnDbCommandParam<TEnum> : INpOnDbCommandParam where TEnum : Enum
{
    public new TEnum ParamType { get; set; }
}