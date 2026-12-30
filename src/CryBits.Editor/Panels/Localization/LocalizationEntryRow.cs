using CryBits.Content.Localization;

namespace CryBits.Editor.Panels.Localization;

/// <summary>One key row in the selected locale table.</summary>
/// <param name="Key">The localization key.</param>
/// <param name="Locale">The selected locale.</param>
/// <param name="HasValue">Whether the selected locale defines the key.</param>
/// <param name="Value">The value in the selected locale, or empty when absent.</param>
/// <param name="HasFallback">Whether the fallback locale defines the key.</param>
/// <param name="FallbackValue">The fallback-locale value, or empty when absent.</param>
public sealed record LocalizationEntryRow(
    LocalizationKey Key,
    string Locale,
    bool HasValue,
    string Value,
    bool HasFallback,
    string FallbackValue
)
{
    /// <summary>The key text.</summary>
    public string KeyText => Key.Value;

    /// <summary>The value, or the fallback text when the row is a gap.</summary>
    public string DisplayValue => HasValue ? Value : FallbackValue;

    /// <summary>Whether the selected locale is missing this key.</summary>
    public bool IsMissing => !HasValue;

    /// <summary>Whether the translation has other placeholders than the fallback text.</summary>
    public bool HasPlaceholderProblem =>
        HasValue && HasFallback && LocalizationPlaceholders.Mismatch(FallbackValue, Value, out _, out _);

    /// <summary>What is wrong with the row, or empty.</summary>
    public string State =>
        IsMissing ? "Missing"
        : HasPlaceholderProblem ? "Placeholders"
        : string.Empty;

    /// <summary>Whether there is a <see cref="State"/>.</summary>
    public bool HasState => State.Length > 0;

    /// <inheritdoc />
    public override string ToString() => KeyText;
}
