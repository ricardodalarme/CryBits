using System.Text.Json.Serialization;

namespace CryBits.Content.Definitions;

/// <summary>Comparison operators used by numeric and variable conditions.</summary>
public enum ComparisonOperator
{
    /// <summary>Left equals right (<c>==</c>).</summary>
    Equal = 0,

    /// <summary>Left does not equal right (<c>!=</c>).</summary>
    NotEqual = 1,

    /// <summary>Left is strictly less than right (<c>&lt;</c>).</summary>
    Less = 2,

    /// <summary>Left is less than or equal to right (<c>&lt;=</c>).</summary>
    LessOrEqual = 3,

    /// <summary>Left is strictly greater than right (<c>&gt;</c>).</summary>
    Greater = 4,

    /// <summary>Left is greater than or equal to right (<c>&gt;=</c>).</summary>
    GreaterOrEqual = 5,
}

/// <summary>Stable JSON discriminator names of the built-in condition kinds.</summary>
public static class ConditionTypes
{
    /// <summary>Checks character level.</summary>
    public const string Level = "level";

    /// <summary>Checks character class.</summary>
    public const string Class = "class";

    /// <summary>Checks a character stat or attribute.</summary>
    public const string Stat = "stat";

    /// <summary>Checks a vital pool percentage (0..100).</summary>
    public const string VitalPercent = "vital_percent";

    /// <summary>Checks whether the character holds at least N of an item.</summary>
    public const string HasItem = "has_item";

    /// <summary>Checks whether the character currently wears an item.</summary>
    public const string ItemEquipped = "item_equipped";

    /// <summary>Checks whether the character has at least N free inventory slots.</summary>
    public const string FreeBagSlots = "free_bag_slots";

    /// <summary>Checks a character's quest state.</summary>
    public const string QuestState = "quest_state";

    /// <summary>Checks a switch or numeric variable against a value or another variable.</summary>
    public const string Variable = "variable";

    /// <summary>Checks which map the character is standing on.</summary>
    public const string Map = "map";

    /// <summary>Checks the size of the character's party.</summary>
    public const string PartySize = "party_size";

    /// <summary>Deterministic seeded percentage chance (0..100).</summary>
    public const string Chance = "chance";

    /// <summary>Evaluates an integer formula and passes when the result is non-zero.</summary>
    public const string Formula = "formula";

    /// <summary>Checks whether the character currently has a status effect (with at least N stacks).</summary>
    public const string HasStatus = "has_status";

    /// <summary>Passes only when every child condition passes.</summary>
    public const string All = "all";

    /// <summary>Passes when at least one child condition passes.</summary>
    public const string Any = "any";

    /// <summary>Passes only when no child condition passes.</summary>
    public const string None = "none";
}

/// <summary>Hard bounds that keep authored condition trees finite and fast.</summary>
public static class ConditionLimits
{
    /// <summary>Maximum nesting depth of composite (<c>all</c>/<c>any</c>/<c>none</c>) conditions.</summary>
    public const int MaxDepth = 8;

    /// <summary>Maximum conditions in one list.</summary>
    public const int MaxConditionsPerList = 32;
}

/// <summary>
/// Base type of every shared gameplay condition used across items, dialogue, quests, doors, and events.
/// </summary>
/// <remarks>
/// Conditions are an open set: modules derive from <see cref="Condition"/> and register their JSON
/// discriminator with <see cref="ContentVocabulary"/>, so a new condition kind works everywhere at once.
/// </remarks>
public abstract record Condition
{
    /// <summary>The stable lowercase JSON discriminator name of this condition kind.</summary>
    public abstract string Type { get; }

    /// <summary>Optional custom message shown to the player when this condition fails.</summary>
    public string? FailureMessage { get; init; }

    /// <summary>When <see langword="true"/>, hides the requirement text from the player on refusal.</summary>
    public bool Hidden { get; init; }

    /// <summary>Returns a plain-language summary of this condition for editor display and default refusals.</summary>
    public abstract string Describe();

    /// <summary>Returns the summary with the names of what it checks, when the condition can read them.</summary>
    /// <param name="content">The content that holds the names.</param>
    public virtual string Describe(Catalogs.ContentSnapshot content) => Describe();

    /// <summary>
    /// Whether the answer can change when another action in the same tick changes a variable. Such a
    /// condition is checked again when its effects apply. A game's condition defaults to
    /// <see langword="true"/>, so its variables are never missed.
    /// </summary>
    [JsonIgnore]
    public virtual bool ReadsVariables => true;

    /// <summary>Evaluates a comparison between two signed 64-bit integers.</summary>
    public static bool Compare(long left, ComparisonOperator op, long right) =>
        op switch
        {
            ComparisonOperator.Equal => left == right,
            ComparisonOperator.NotEqual => left != right,
            ComparisonOperator.Less => left < right,
            ComparisonOperator.LessOrEqual => left <= right,
            ComparisonOperator.Greater => left > right,
            ComparisonOperator.GreaterOrEqual => left >= right,
            _ => false,
        };

    /// <summary>Returns plain English phrasing for a <see cref="ComparisonOperator"/>.</summary>
    public static string DescribeOperator(ComparisonOperator op) =>
        op switch
        {
            ComparisonOperator.Equal => "is",
            ComparisonOperator.NotEqual => "is not",
            ComparisonOperator.Less => "is below",
            ComparisonOperator.LessOrEqual => "is at most",
            ComparisonOperator.Greater => "is above",
            ComparisonOperator.GreaterOrEqual => "is at least",
            _ => "is",
        };
}
