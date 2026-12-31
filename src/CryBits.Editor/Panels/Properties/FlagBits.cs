using System.Globalization;

namespace CryBits.Editor.Panels.Properties;

/// <summary>Reads and builds flags enum values as raw bits.</summary>
internal static class FlagBits
{
    /// <summary>Reads the raw bits of a flags enum value without overflowing on high unsigned bits.</summary>
    /// <param name="value">The enum value.</param>
    /// <returns>The raw bits.</returns>
    internal static ulong ToBits(object value)
    {
        var underlying = Enum.GetUnderlyingType(value.GetType());
        return Type.GetTypeCode(underlying) switch
        {
            TypeCode.SByte => unchecked((ulong)Convert.ToSByte(value, CultureInfo.InvariantCulture)),
            TypeCode.Int16 => unchecked((ulong)Convert.ToInt16(value, CultureInfo.InvariantCulture)),
            TypeCode.Int32 => unchecked((ulong)Convert.ToInt32(value, CultureInfo.InvariantCulture)),
            TypeCode.Int64 => unchecked((ulong)Convert.ToInt64(value, CultureInfo.InvariantCulture)),
            TypeCode.Byte => Convert.ToByte(value, CultureInfo.InvariantCulture),
            TypeCode.UInt16 => Convert.ToUInt16(value, CultureInfo.InvariantCulture),
            TypeCode.UInt32 => Convert.ToUInt32(value, CultureInfo.InvariantCulture),
            TypeCode.UInt64 => Convert.ToUInt64(value, CultureInfo.InvariantCulture),
            _ => 0UL,
        };
    }

    /// <summary>Creates the enum value from raw bits of the right underlying width.</summary>
    /// <param name="enumType">The flags enum type.</param>
    /// <param name="bits">The raw bits.</param>
    /// <returns>The enum value.</returns>
    internal static object FromBits(Type enumType, ulong bits)
    {
        var underlying = Enum.GetUnderlyingType(enumType);
        return Enum.ToObject(
            enumType,
            Type.GetTypeCode(underlying) switch
            {
                TypeCode.SByte => unchecked((sbyte)bits),
                TypeCode.Int16 => unchecked((short)bits),
                TypeCode.Int32 => unchecked((int)bits),
                TypeCode.Int64 => unchecked((long)bits),
                TypeCode.Byte => (byte)bits,
                TypeCode.UInt16 => (ushort)bits,
                TypeCode.UInt32 => (uint)bits,
                TypeCode.UInt64 => bits,
                _ => unchecked((int)bits),
            }
        );
    }
}
