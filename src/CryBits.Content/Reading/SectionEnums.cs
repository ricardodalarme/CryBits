namespace CryBits.Content.Format.Reading;

/// <summary>
/// Derives section-level enum masks from the content model instead of restating them.
/// </summary>
/// <remarks>
/// A hand-copied flag mask silently accepts a flag that the model later adds to an enum, and silently
/// rejects one it removes. Deriving the mask from <see cref="Enum.GetValues{TEnum}"/> makes the reader
/// agree with the model by construction.
/// </remarks>
internal static class SectionEnums
{
    /// <summary>Returns the OR of every declared value of a byte-sized flag enum.</summary>
    /// <typeparam name="TEnum">The flag enum type.</typeparam>
    /// <returns>The mask of every declared flag.</returns>
    /// <exception cref="OverflowException">A declared value does not fit in one byte.</exception>
    internal static byte DefinedByteFlags<TEnum>()
        where TEnum : struct, Enum
    {
        var mask = 0UL;
        foreach (var value in Enum.GetValues<TEnum>())
        {
            mask |= Convert.ToUInt64(value, System.Globalization.CultureInfo.InvariantCulture);
        }

        return checked((byte)mask);
    }
}
