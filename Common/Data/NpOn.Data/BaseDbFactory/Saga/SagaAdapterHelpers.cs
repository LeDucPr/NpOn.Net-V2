using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonMode;

namespace Common.Extensions.NpOn.BaseDbFactory.Saga;

/// <summary>
/// Shared engine-neutral helpers for UDAL <see cref="ISagaDbAdapter"/> implementations
/// (64-bit deterministic key hashing, value equality, PII masking, and delta JSON serialization).
/// </summary>
public static class SagaAdapterHelpers
{
    private const ulong K0 = 0xc3a5c85c97cb3127UL;
    private const ulong K1 = 0xb492b66fbe98f273UL;
    private const ulong K2 = 0x9ae16a3b2f90404fUL;
    private const string RedactedLiteral = "***REDACTED***";

    public static long Hash64(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
            return 0;

        int maxByteCount = Encoding.UTF8.GetMaxByteCount(text.Length);
        byte[]? rented = null;
        Span<byte> utf8Bytes = maxByteCount <= 256
            ? stackalloc byte[256]
            : (rented = ArrayPool<byte>.Shared.Rent(maxByteCount));
        try
        {
            int actualBytes = Encoding.UTF8.GetBytes(text, utf8Bytes);
            ulong hash = Hash64Internal(utf8Bytes[..actualBytes]);
            return unchecked((long)hash);
        }
        finally
        {
            if (rented != null)
                ArrayPool<byte>.Shared.Return(rented, clearArray: false);
        }
    }

    public static object? NormalizeDbCell(object? cell) =>
        cell == null || cell == DBNull.Value ? null : cell;

    public static string StripDefaultPostgresSchema(string qualifiedTable)
    {
        if (string.IsNullOrWhiteSpace(qualifiedTable))
            return qualifiedTable;
        const string prefix = "public.";
        return qualifiedTable.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? qualifiedTable[prefix.Length..]
            : qualifiedTable;
    }

    public static bool AreValuesEqual(object? left, object? right)
    {
        left = NormalizeDbCell(left);
        right = NormalizeDbCell(right);
        if (left == null && right == null) return true;
        if (left == null || right == null) return false;
        if (left is byte[] lb && right is byte[] rb) return lb.AsSpan().SequenceEqual(rb.AsSpan());
        if (left is DateTime ldt && right is DateTime rdt) return ldt.ToUniversalTime() == rdt.ToUniversalTime();
        if (left is DateTimeOffset ldto && right is DateTimeOffset rdto) return ldto.UtcDateTime == rdto.UtcDateTime;
        if (left is Guid lg && right is Guid rg) return lg == rg;
        if (left is decimal ld && right is decimal rd) return ld == rd;
        if (IsNumeric(left) && IsNumeric(right))
        {
            if (left is double || left is float || right is double || right is float)
                return Math.Abs(Convert.ToDouble(left, CultureInfo.InvariantCulture) - Convert.ToDouble(right, CultureInfo.InvariantCulture)) < 1e-12;
            return Convert.ToDecimal(left, CultureInfo.InvariantCulture) == Convert.ToDecimal(right, CultureInfo.InvariantCulture);
        }
        return Equals(left, right);
    }

    private static bool IsNumeric(object value) =>
        value is byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal;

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

    public static string? SerializeDeltasJson(IReadOnlyList<SagaMergeDeltaField> deltas)
    {
        if (deltas == null || deltas.Count == 0)
            return null;

        var payload = new Dictionary<string, object?>(deltas.Count, StringComparer.Ordinal);
        for (int i = 0; i < deltas.Count; i++)
        {
            var d = deltas[i];
            payload[d.ColumnName] = new Dictionary<string, object?>(2, StringComparer.Ordinal)
            {
                ["old"] = d.OldValue,
                ["new"] = d.NewValue
            };
        }

        return JsonMode.ToJson(payload);
    }

    public static object? ComputeMergedFieldValue(
        ESagaMergeRule rule,
        object? existingVal,
        object? incomingVal,
        Type memberType)
    {
        existingVal = NormalizeDbCell(existingVal);
        incomingVal = NormalizeDbCell(incomingVal);

        switch (rule)
        {
            case ESagaMergeRule.ImmutableOnUpdate:
                return existingVal;
            case ESagaMergeRule.PreserveExistingWhenNull:
                return incomingVal ?? existingVal;
            case ESagaMergeRule.IncrementOnUpdate:
            {
                Type effective = Nullable.GetUnderlyingType(memberType) ?? memberType;
                if (effective == typeof(decimal))
                    return Convert.ToDecimal(existingVal ?? 0m, CultureInfo.InvariantCulture) +
                           Convert.ToDecimal(incomingVal ?? 0m, CultureInfo.InvariantCulture);
                if (effective == typeof(double))
                    return Convert.ToDouble(existingVal ?? 0d, CultureInfo.InvariantCulture) +
                           Convert.ToDouble(incomingVal ?? 0d, CultureInfo.InvariantCulture);
                if (effective == typeof(float))
                    return Convert.ToSingle(existingVal ?? 0f, CultureInfo.InvariantCulture) +
                           Convert.ToSingle(incomingVal ?? 0f, CultureInfo.InvariantCulture);
                if (effective == typeof(int))
                    return Convert.ToInt32(existingVal ?? 0, CultureInfo.InvariantCulture) +
                           Convert.ToInt32(incomingVal ?? 0, CultureInfo.InvariantCulture);
                if (effective == typeof(short))
                    return (short)(Convert.ToInt16(existingVal ?? 0, CultureInfo.InvariantCulture) +
                                   Convert.ToInt16(incomingVal ?? 0, CultureInfo.InvariantCulture));
                return Convert.ToInt64(existingVal ?? 0L, CultureInfo.InvariantCulture) +
                       Convert.ToInt64(incomingVal ?? 0L, CultureInfo.InvariantCulture);
            }
            default:
                return incomingVal;
        }
    }

    private static ulong Hash64Internal(ReadOnlySpan<byte> s)
    {
        int len = s.Length;
        if (len <= 16)
        {
            if (len >= 8)
            {
                ulong mul = K2 + (ulong)len * 2;
                ulong a = BinaryPrimitives.ReadUInt64LittleEndian(s) + K2;
                ulong b = BinaryPrimitives.ReadUInt64LittleEndian(s[(len - 8)..]);
                ulong c = RotateRight(b, 37) * mul + a;
                ulong d = (RotateRight(a, 25) + b) * mul;
                return HashLen16(c, d, mul);
            }
            if (len >= 4)
            {
                ulong mul = K2 + (ulong)len * 2;
                ulong a = BinaryPrimitives.ReadUInt32LittleEndian(s);
                return HashLen16((ulong)len + (a << 3), BinaryPrimitives.ReadUInt32LittleEndian(s[(len - 4)..]), mul);
            }
            if (len > 0)
            {
                byte a = s[0];
                byte b = s[len >> 1];
                byte c = s[len - 1];
                uint y = a + ((uint)b << 8);
                uint z = (uint)len + ((uint)c << 2);
                return ShiftMix(y * K2 ^ z * K0) * K2;
            }
            return K2;
        }

        ulong x = BinaryPrimitives.ReadUInt64LittleEndian(s);
        ulong y1 = BinaryPrimitives.ReadUInt64LittleEndian(s[(len - 16)..]) ^ K1;
        ulong z1 = BinaryPrimitives.ReadUInt64LittleEndian(s[(len - 8)..]) ^ K0;
        ulong h = HashLen16(x, y1, mul: K2) ^ z1;

        int offset = 0;
        while (offset + 16 <= len)
        {
            ulong w0 = BinaryPrimitives.ReadUInt64LittleEndian(s[offset..]);
            ulong w1 = BinaryPrimitives.ReadUInt64LittleEndian(s[(offset + 8)..]);
            h = RotateRight(h ^ w0, 31) * K1 + w1;
            offset += 16;
        }

        return ShiftMix(h);
    }

    private static ulong RotateRight(ulong val, int shift) => (val >> shift) | (val << (64 - shift));
    private static ulong ShiftMix(ulong val) => val ^ (val >> 47);

    private static ulong HashLen16(ulong u, ulong v, ulong mul)
    {
        ulong a = (u ^ v) * mul;
        a ^= a >> 47;
        ulong b = (v ^ a) * mul;
        b ^= b >> 47;
        b *= mul;
        return b;
    }
}
