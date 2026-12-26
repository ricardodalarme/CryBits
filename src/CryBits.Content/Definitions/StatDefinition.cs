using CryBits.Content.Localization;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>
/// A stat a game defines, such as Luck or Stamina, or a derived value computed from a formula.
/// </summary>
/// <remarks>
/// <para>
/// A base stat starts at <see cref="StartingValue"/>, can be raised by spending points when
/// <see cref="Spendable"/> is set, and is bounded by <see cref="Minimum"/> and <see cref="Maximum"/>.
/// </para>
/// <para>
/// A derived stat carries a <see cref="Formula"/> over stat keys and <c>level</c>; its value is computed
/// with integer arithmetic and clamped to <see cref="Minimum"/>..<see cref="Maximum"/>. Formulas have no
/// loops, no division by zero and saturating arithmetic.
/// </para>
/// <para>
/// <see cref="Key"/> is the stable name used by saves and formulas, such as <c>luck</c>. The built-in
/// keys <c>strength</c>, <c>endurance</c>, <c>intelligence</c>, <c>agility</c> and <c>will</c> are
/// reserved for the engine's own attributes.
/// </para>
/// </remarks>
[Definition("stat", List = "stats", Title = "Stats")]
public sealed record StatDefinition : Definition<StatDefinition>
{
    /// <summary>The highest number of content-defined stats one game can hold.</summary>
    public const int MaxCount = 27;

    private readonly string _key = string.Empty;
    private readonly string? _formula;

    /// <summary>The stable lowercase key used in saves and formulas, such as <c>luck</c>.</summary>
    public required string Key
    {
        get => _key;
        init => _key = ValidateKey(value);
    }

    /// <summary>The short label shown beside the number, or <see langword="null"/> for the full name.</summary>
    public LocalizationKey? ShortName { get; init; }

    /// <summary>The icon shown beside the stat, or <see langword="null"/> when it has none.</summary>
    public AssetId? Icon { get; init; }

    /// <summary>The smallest value the stat can hold.</summary>
    public int Minimum { get; init; }

    /// <summary>The largest value the stat can hold.</summary>
    public int Maximum { get; init; } = 9999;

    /// <summary>The value a character starts with before spending points.</summary>
    public int StartingValue { get; init; }

    /// <summary>Whether players can spend points on this stat.</summary>
    public bool Spendable { get; init; } = true;

    /// <summary>
    /// The integer formula that derives this stat, or <see langword="null"/> for a base stat.
    /// </summary>
    public string? Formula
    {
        get => _formula;
        init => _formula = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>The order the stat appears in lists and the character window.</summary>
    public int SortOrder { get; init; }

    /// <summary>Whether the value is computed from a formula rather than allocated.</summary>
    public bool IsDerived => Formula is not null;

    private static string ValidateKey(string value)
    {
        var key = value?.Trim() ?? string.Empty;
        if (key.Length == 0 || key.Length > 32)
        {
            throw new ArgumentException("A stat key must be 1 to 32 characters long.", nameof(Key));
        }

        foreach (var character in key)
        {
            if (!char.IsAsciiLetterLower(character) && !char.IsAsciiDigit(character) && character != '_')
            {
                throw new ArgumentException(
                    "A stat key may contain only lowercase ASCII letters, digits and '_'.",
                    nameof(Key));
            }
        }

        return key;
    }
}

/// <summary>A flat or percent change to one content-defined stat, referenced by its stable key.</summary>
/// <param name="StatKey">The stable stat key, such as <c>luck</c>.</param>
/// <param name="Amount">The signed change; a percent change is in parts per thousand of the flat value.</param>
/// <param name="Percent">Whether <paramref name="Amount"/> is a percent change in per mille rather than a flat amount.</param>
/// <param name="PerLevel">Whether the change applies once per level above 1.</param>
public readonly record struct StatModifier(
    string StatKey,
    int Amount,
    bool Percent = false,
    bool PerLevel = false);

/// <summary>
/// The keys and display names of the engine's own five primary attributes.
/// </summary>
/// <remarks>
/// The built-in attributes stay available to every game and every old save. A game adds its own stats
/// beside them through <see cref="StatDefinition"/>.
/// </remarks>
public static class BuiltInStats
{
    /// <summary>The keys of the five built-in attributes, in display order.</summary>
    public static readonly ImmutableArray<string> Keys =
    [
        "strength",
        "endurance",
        "intelligence",
        "agility",
        "will",
    ];

    /// <summary>The localization key of the display name of one built-in attribute.</summary>
    /// <param name="key">A built-in stat key.</param>
    /// <returns>The localization key, such as <c>stat.strength.name</c>.</returns>
    public static LocalizationKey NameKey(string key) => new("stat." + key + ".name");

    /// <summary>The localization key of the short name of one built-in attribute.</summary>
    /// <param name="key">A built-in stat key.</param>
    /// <returns>The localization key, such as <c>stat.strength.short</c>.</returns>
    public static LocalizationKey ShortKey(string key) => new("stat." + key + ".short");

    /// <summary>Returns <see langword="true"/> when a key names one of the built-in attributes.</summary>
    /// <param name="key">The key to test.</param>
    /// <returns><see langword="true"/> when the key is reserved for a built-in attribute.</returns>
    public static bool IsBuiltIn(string key)
    {
        for (var index = 0; index < Keys.Length; index++)
        {
            if (string.Equals(Keys[index], key, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
