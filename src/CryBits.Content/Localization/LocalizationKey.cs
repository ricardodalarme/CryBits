namespace CryBits.Content.Localization;

/// <summary>
/// The stable key of one localized text entry.
/// </summary>
/// <remarks>
/// <para>
/// Definitions store keys rather than translated text, so a content snapshot never depends on the
/// active locale. The key text is compared ordinally.
/// </para>
/// <para>
/// A missing key and an empty key are the same value: <see langword="null"/> and the empty string are
/// normalized to <see cref="string.Empty"/> on construction. Consequently <see langword="default"/>,
/// <c>new LocalizationKey(null)</c>, and <c>new LocalizationKey(string.Empty)</c> compare and hash
/// equally, and <see cref="Value"/> is never <see langword="null"/>.
/// </para>
/// </remarks>
public readonly record struct LocalizationKey : IComparable<LocalizationKey>
{
    private readonly string? _value;

    /// <summary>Creates a key from its text.</summary>
    /// <param name="value">The key text, such as <c>item.potion.name</c>. <see langword="null"/> means no text.</param>
    public LocalizationKey(string? value)
    {
        _value = value;
    }

    /// <summary>The empty key. Equal to <c>default</c> and to <c>new LocalizationKey(string.Empty)</c>.</summary>
    public static readonly LocalizationKey Empty = default;

    /// <summary>Returns <see langword="true"/> when the key carries no text.</summary>
    public bool IsEmpty => string.IsNullOrEmpty(_value);

    /// <summary>The key text. Never <see langword="null"/>; the empty string when no text was supplied.</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>Compares two keys by ordinal text order.</summary>
    /// <param name="other">The key to compare against.</param>
    /// <returns>A negative value when this key sorts first, zero when equal, and a positive value otherwise.</returns>
    public int CompareTo(LocalizationKey other) => string.CompareOrdinal(Value, other.Value);

    /// <summary>Compares two keys by normalized ordinal text.</summary>
    /// <param name="other">The key to compare against.</param>
    /// <returns><see langword="true"/> when both keys carry the same text.</returns>
    public bool Equals(LocalizationKey other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    /// <summary>Returns a hash code derived from the normalized key text.</summary>
    /// <returns>A hash code that is identical for every representation of the same key text.</returns>
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    /// <summary>Returns the key text.</summary>
    /// <returns>The key text, or the empty string when no text was supplied.</returns>
    public override string ToString() => Value;
}
