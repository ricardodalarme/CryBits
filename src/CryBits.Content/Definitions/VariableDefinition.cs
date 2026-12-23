using System.Text.RegularExpressions;

namespace CryBits.Content.Definitions;

/// <summary>The data type stored by a game variable.</summary>
public enum VariableType
{
    /// <summary>A boolean on/off switch.</summary>
    Switch = 0,

    /// <summary>A signed 64-bit whole number.</summary>
    Number = 1,

    /// <summary>A short UTF-8 string value.</summary>
    Text = 2,
}

/// <summary>Who owns a variable's value.</summary>
public enum VariableScope
{
    /// <summary>Local to one running event instance.</summary>
    Event = 0,

    /// <summary>Owned by one character and saved with that character.</summary>
    Character = 1,

    /// <summary>Owned by one account across its characters.</summary>
    Account = 2,

    /// <summary>Owned by one party while it exists.</summary>
    Party = 3,

    /// <summary>Owned by one guild.</summary>
    Guild = 4,

    /// <summary>Owned by one map instance/copy.</summary>
    MapCopy = 5,

    /// <summary>Shared by the entire world across all players.</summary>
    World = 6,
}

/// <summary>How long a variable keeps its value before resetting to its default.</summary>
public enum VariableLifetime
{
    /// <summary>Persists indefinitely.</summary>
    Forever = 0,

    /// <summary>Cleared when the owning character logs out.</summary>
    UntilLogout = 1,

    /// <summary>Cleared when the owning map instance closes.</summary>
    UntilMapCloses = 2,

    /// <summary>Resets at the daily boundary.</summary>
    DailyReset = 3,

    /// <summary>Resets at the weekly boundary.</summary>
    WeeklyReset = 4,
}

/// <summary>How an effect or event command mutates a variable.</summary>
public enum VariableOperation
{
    /// <summary>Replaces the variable with the given value.</summary>
    Set = 0,

    /// <summary>Adds the given integer delta to a number variable (saturating).</summary>
    Add = 1,

    /// <summary>Subtracts the given integer delta from a number variable (saturating).</summary>
    Subtract = 2,

    /// <summary>Multiplies a number variable by the given integer factor (saturating).</summary>
    Multiply = 3,

    /// <summary>Flips a switch variable between true and false.</summary>
    Toggle = 4,

    /// <summary>Assigns a deterministic seeded random integer in [min, max].</summary>
    Random = 5,
}

/// <summary>
/// Authoring metadata for a named game variable or switch.
/// </summary>
/// <remarks>
/// Variables are hidden from clients by default (<see cref="ClientVisible"/> is <see langword="false"/>)
/// so internal quest flags and server counters never leak to the player's program unless explicitly marked.
/// </remarks>
public sealed partial record VariableDefinition : Definition<VariableDefinition>
{
    /// <summary>The maximum length of a variable key in characters.</summary>
    public const int MaxKeyLength = 64;

    /// <summary>The maximum length of a text variable value in characters.</summary>
    public const int MaxTextLength = 256;

    private readonly string _key = string.Empty;

    /// <summary>
    /// The stable lowercase key used in conditions, formulas (<c>var.key</c>, <c>world.key</c>) and effects.
    /// </summary>
    public required string Key
    {
        get => _key;
        init
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > MaxKeyLength || !KeyPattern().IsMatch(value))
            {
                throw new ArgumentException(
                    $"Variable key '{value}' must be 1..{MaxKeyLength} lowercase letters, digits, underscores, or dots.",
                    nameof(Key));
            }

            _key = value;
        }
    }

    /// <summary>Optional editor folder path for organizing variables.</summary>
    public string? Folder { get; init; }

    /// <summary>The value type (switch, number, or text).</summary>
    public required VariableType Kind { get; init; }

    /// <summary>Who owns the variable's value.</summary>
    public VariableScope Scope { get; init; } = VariableScope.Character;

    /// <summary>How long the variable persists before resetting.</summary>
    public VariableLifetime Lifetime { get; init; } = VariableLifetime.Forever;

    /// <summary>Default switch value when unset.</summary>
    public bool DefaultSwitch { get; init; }

    /// <summary>Default numeric value when unset.</summary>
    public long DefaultNumber { get; init; }

    /// <summary>Default text value when unset.</summary>
    public string DefaultText { get; init; } = string.Empty;

    /// <summary>Optional inclusive lower bound for numeric variables.</summary>
    public long? MinValue { get; init; }

    /// <summary>Optional inclusive upper bound for numeric variables.</summary>
    public long? MaxValue { get; init; }

    /// <summary>
    /// Whether the client is allowed to read or display this variable. Defaults to <see langword="false"/>.
    /// </summary>
    public bool ClientVisible { get; init; }

    /// <summary>Whether to track top values of this character numeric variable on a leaderboard.</summary>
    public bool TrackLeaderboard { get; init; }

    /// <summary>Validates that <paramref name="key"/> is a legal variable key.</summary>
    public static bool IsValidKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) && key.Length <= MaxKeyLength && KeyPattern().IsMatch(key);

    [GeneratedRegex(@"^[a-z0-9_]+(\.[a-z0-9_]+)*$")]
    private static partial Regex KeyPattern();
}
