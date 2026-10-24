namespace CryBits.UI.Theme;

/// <summary>
/// The stable identity of one theme.
/// </summary>
/// <remarks>
/// Theme identity is text, not an integer, so a content document can name a theme without a shared
/// enum that the editors, the client, and the content compiler all have to renumber together. The value
/// is compared ordinally and is normalized like <see cref="CryBits.Content.Localization.LocalizationKey"/>:
/// <see langword="null"/> and the empty string are the same identity.
/// </remarks>
public readonly record struct UiThemeId : IComparable<UiThemeId>
{
    private readonly string? _value;

    /// <summary>Creates a theme identity.</summary>
    /// <param name="value">The identity text; <see langword="null"/> means the empty identity.</param>
    public UiThemeId(string? value) => _value = value;

    /// <summary>The empty identity.</summary>
    public static readonly UiThemeId Empty = default;

    /// <summary>Returns <see langword="true"/> when the identity carries no text.</summary>
    public bool IsEmpty => string.IsNullOrEmpty(_value);

    /// <summary>The identity text. Never <see langword="null"/>.</summary>
    public string Value => _value ?? string.Empty;

    /// <inheritdoc />
    public int CompareTo(UiThemeId other) => string.CompareOrdinal(Value, other.Value);

    /// <inheritdoc />
    public bool Equals(UiThemeId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    /// <inheritdoc />
    public override string ToString() => Value;
}
