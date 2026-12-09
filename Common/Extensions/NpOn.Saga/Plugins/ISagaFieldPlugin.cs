using System.Globalization;
using System.Text;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonMode;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// Immutable per-member descriptor compiled once on cold path for a Saga-managed domain type.
/// </summary>
public sealed record SagaColumnDescriptor(
    string ColumnName,
    string MemberName,
    Type MemberType,
    bool IsPrimaryKey,
    bool IsVersion,
    bool IsIgnored,
    ESagaMaskMode MaskMode,
    ESagaMergeRule MergeRule,
    bool IsField);

/// <summary>
/// Represents a single changed column extracted by IL-emitted delta comparison or SQL MERGE RETURNING.
/// </summary>
public readonly record struct SagaFieldDelta(
    string ColumnName,
    object? OldValue,
    object? NewValue,
    ESagaMaskMode MaskMode);

/// <summary>
/// Per-field plugin contract enabling custom transformation/redaction of column values
/// before Audit or Outbox JSON emission without touching business service code.
/// </summary>
public interface ISagaFieldPlugin
{
    string PluginName { get; }
    bool CanHandle(SagaColumnDescriptor column);
    object? Transform(SagaColumnDescriptor column, object? rawValue);
}

public static class SagaMaskingHelper
{
    public const string RedactedLiteral = "***REDACTED***";

    public static object? ApplyMask(object? rawValue, ESagaMaskMode maskMode)
    {
        if (rawValue == null || rawValue == DBNull.Value || maskMode == ESagaMaskMode.None)
            return rawValue;

        if (maskMode == ESagaMaskMode.RedactAll)
            return RedactedLiteral;

        if (maskMode == ESagaMaskMode.KeepLast4)
        {
            string text = Convert.ToString(rawValue, CultureInfo.InvariantCulture) ?? string.Empty;
            if (text.Length == 0)
                return string.Empty;
            if (text.Length <= 4)
                return new string('*', text.Length);

            return string.Concat(new string('*', text.Length - 4), text.AsSpan(text.Length - 4));
        }

        return rawValue;
    }

    public static string? SerializeDeltasJson(
        IReadOnlyList<SagaFieldDelta> deltas,
        IReadOnlyList<ISagaFieldPlugin>? plugins = null,
        IReadOnlyDictionary<string, SagaColumnDescriptor>? descriptorsByColumn = null)
    {
        if (deltas == null || deltas.Count == 0)
            return null;

        var payload = new Dictionary<string, object?>(deltas.Count, StringComparer.Ordinal);
        for (int i = 0; i < deltas.Count; i++)
        {
            var delta = deltas[i];
            object? oldVal = delta.OldValue;
            object? newVal = delta.NewValue;

            if (plugins is { Count: > 0 } && descriptorsByColumn != null &&
                descriptorsByColumn.TryGetValue(delta.ColumnName, out var descriptor))
            {
                for (int p = 0; p < plugins.Count; p++)
                {
                    var plugin = plugins[p];
                    if (plugin.CanHandle(descriptor))
                    {
                        oldVal = plugin.Transform(descriptor, oldVal);
                        newVal = plugin.Transform(descriptor, newVal);
                    }
                }
            }

            payload[delta.ColumnName] = new Dictionary<string, object?>(2, StringComparer.Ordinal)
            {
                ["old"] = oldVal,
                ["new"] = newVal
            };
        }

        return JsonMode.ToJson(payload);
    }
}
