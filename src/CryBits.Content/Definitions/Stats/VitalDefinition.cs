using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions.Stats;

/// <summary>What happens to an actor when a vital reaches zero.</summary>
public enum VitalZeroBehaviour
{
    /// <summary>The actor dies.</summary>
    Die = 0,

    /// <summary>Nothing special happens.</summary>
    Nothing = 1,

    /// <summary>A named event runs.</summary>
    Event = 2,
}

/// <summary>How one vital regenerates or decays in one situation.</summary>
/// <param name="Amount">The flat points restored (or removed, when negative) per pass.</param>
/// <param name="PercentPerMille">The share of the maximum restored per pass, in parts per thousand.</param>
/// <param name="IntervalTicks">The number of ticks between passes; zero disables it.</param>
public readonly record struct VitalRegenRules(int Amount = 0, int PercentPerMille = 0, int IntervalTicks = 0)
{
    /// <summary>Rules that do nothing.</summary>
    public static readonly VitalRegenRules None = new(0, 0, 0);
}

/// <summary>
/// A vital pool a game defines, such as health, mana, stamina or hunger.
/// </summary>
/// <remarks>
/// The built-in pools <c>hp</c> and <c>mp</c> remain the engine's own. A game adds its own vitals with
/// this definition; each has a colour, a maximum, a starting amount, what happens at zero, regeneration
/// rules for combat, resting and moving, and optional decay.
/// </remarks>
[Definition("vital", List = "vitals", Title = "Vitals")]
public sealed record VitalDefinition : Definition<VitalDefinition>
{
    /// <summary>The highest number of content-defined vitals one game can hold.</summary>
    public const int MaxCount = 14;

    /// <summary>The stable lowercase key used in saves and effects, such as <c>stamina</c>.</summary>
    public required string Key
    {
        get;
        init => field = ValidateKey(value);
    } = string.Empty;

    /// <summary>The short label shown beside the bar, or <see langword="null"/> for the full name.</summary>
    public LocalizationKey? ShortName { get; init; }

    /// <summary>The icon shown beside the bar, or <see langword="null"/> when it has none.</summary>
    [Form(Asset = AssetFamily.Image)]
    public AssetId? Icon { get; init; }

    /// <summary>The colour of the bar, used by the default interface.</summary>
    public LookTint Color { get; init; } = LookTint.White;

    /// <summary>The largest value the pool can hold.</summary>
    public int Maximum { get; init; } = 100;

    /// <summary>The value a character starts with.</summary>
    public int StartingAmount { get; init; } = 100;

    /// <summary>What happens when the pool reaches zero.</summary>
    public VitalZeroBehaviour AtZero { get; init; } = VitalZeroBehaviour.Nothing;

    /// <summary>The event key run at zero when <see cref="AtZero"/> is <see cref="VitalZeroBehaviour.Event"/>.</summary>
    public string? ZeroEventKey { get; init; }

    /// <summary>The regeneration rule while in combat.</summary>
    public VitalRegenRules CombatRegen { get; init; } = VitalRegenRules.None;

    /// <summary>The regeneration rule while resting.</summary>
    public VitalRegenRules RestingRegen { get; init; } = VitalRegenRules.None;

    /// <summary>The regeneration rule while moving.</summary>
    public VitalRegenRules MovingRegen { get; init; } = VitalRegenRules.None;

    /// <summary>The points lost per decay pass, or zero for no decay.</summary>
    public int DecayAmount { get; init; }

    /// <summary>The number of ticks between decay passes, or zero for no decay.</summary>
    [Form(Unit = FormUnit.Ticks)]
    public int DecayIntervalTicks { get; init; }

    /// <summary>The order the vital appears in lists and bars.</summary>
    public int SortOrder { get; init; }

    private static string ValidateKey(string value)
    {
        var key = value?.Trim() ?? string.Empty;
        if (key.Length is 0 or > 32)
        {
            throw new ArgumentException("A vital key must be 1 to 32 characters long.", nameof(Key));
        }

        foreach (var character in key)
        {
            if (!char.IsAsciiLetterLower(character) && !char.IsAsciiDigit(character) && character != '_')
            {
                throw new ArgumentException(
                    "A vital key may contain only lowercase ASCII letters, digits and '_'.",
                    nameof(Key)
                );
            }
        }

        return key;
    }
}
