namespace CryBits.Content.Localization;

/// <summary>
/// The stable key of one localized text entry.
/// </summary>
/// <remarks>
/// Definitions store keys rather than translated text, so a content snapshot never depends on the
/// active locale. The key text is compared ordinally.
/// </remarks>
/// <param name="Value">The key text, such as <c>item.potion.name</c>.</param>
public readonly record struct LocalizationKey(string Value) : IComparable<LocalizationKey>
{
    /// <summary>The empty key.</summary>
    public static readonly LocalizationKey Empty = new(string.Empty);

    /// <summary>Returns <see langword="true"/> when the key carries no text.</summary>
    public bool IsEmpty => string.IsNullOrEmpty(Value);

    /// <summary>Compares two keys by ordinal text order.</summary>
    /// <param name="other">The key to compare against.</param>
    /// <returns>A negative value when this key sorts first, zero when equal, and a positive value otherwise.</returns>
    public int CompareTo(LocalizationKey other) => string.CompareOrdinal(Value, other.Value);

    /// <summary>Returns the key text.</summary>
    /// <returns>The key text, or the empty string when no text was supplied.</returns>
    public override string ToString() => Value ?? string.Empty;
}
