using System.Collections.Immutable;

namespace CryBits.Content.Formulas;

/// <summary>
/// One completion entry shown to makers when authoring a <see cref="Formula"/>.
/// </summary>
/// <param name="Name">The identifier or function name.</param>
/// <param name="Kind">Whether the entry is a variable or a function.</param>
/// <param name="Description">Short help text explaining what it evaluates to.</param>
public readonly record struct FormulaCompletion(string Name, FormulaCompletionKind Kind, string Description);

/// <summary>The kind of a formula completion entry.</summary>
public enum FormulaCompletionKind
{
    /// <summary>An identifier resolved from the actor, target, item or variable store.</summary>
    Variable = 0,

    /// <summary>A built-in formula function.</summary>
    Function = 1,
}

/// <summary>
/// Built-in completion suggestions for formula editor fields.
/// </summary>
public static class FormulaCompletions
{
    /// <summary>The standard variables and functions available in gameplay formulas.</summary>
    public static ImmutableArray<FormulaCompletion> BuiltIn { get; } =
    [
        new("level", FormulaCompletionKind.Variable, "Actor's current level."),
        new("hp", FormulaCompletionKind.Variable, "Actor's current hit points."),
        new("max_hp", FormulaCompletionKind.Variable, "Actor's maximum hit points."),
        new("mp", FormulaCompletionKind.Variable, "Actor's current magic points."),
        new("max_mp", FormulaCompletionKind.Variable, "Actor's maximum magic points."),
        new("strength", FormulaCompletionKind.Variable, "Actor's strength attribute."),
        new("endurance", FormulaCompletionKind.Variable, "Actor's endurance attribute."),
        new("intelligence", FormulaCompletionKind.Variable, "Actor's intelligence attribute."),
        new("agility", FormulaCompletionKind.Variable, "Actor's agility attribute."),
        new("will", FormulaCompletionKind.Variable, "Actor's will attribute."),
        new("attack", FormulaCompletionKind.Variable, "Actor's effective attack."),
        new("defense", FormulaCompletionKind.Variable, "Actor's effective defense."),
        new("party.size", FormulaCompletionKind.Variable, "Number of members in the actor's party (1 when solo)."),
        new("map.monsters", FormulaCompletionKind.Variable, "Living monsters on the actor's map."),
        new("day", FormulaCompletionKind.Variable, "Current game day (resets daily)."),
        new("tick", FormulaCompletionKind.Variable, "Current world tick."),
        new("hertz", FormulaCompletionKind.Variable, "Simulation ticks per second."),
        new("target.level", FormulaCompletionKind.Variable, "Target's current level."),
        new("target.hp", FormulaCompletionKind.Variable, "Target's current hit points."),
        new("target.max_hp", FormulaCompletionKind.Variable, "Target's maximum hit points."),
        new("target.mp", FormulaCompletionKind.Variable, "Target's current magic points."),
        new("target.max_mp", FormulaCompletionKind.Variable, "Target's maximum magic points."),
        new("target.defense", FormulaCompletionKind.Variable, "Target's effective defense."),
        new("min(a, b)", FormulaCompletionKind.Function, "Returns the smallest argument."),
        new("max(a, b)", FormulaCompletionKind.Function, "Returns the largest argument."),
        new("clamp(v, lo, hi)", FormulaCompletionKind.Function, "Clamps v into [lo, hi]."),
        new("abs(x)", FormulaCompletionKind.Function, "Absolute value of x."),
        new("if(cond, a, b)", FormulaCompletionKind.Function, "Returns a when cond is non-zero, otherwise b."),
        new("random(min, max)", FormulaCompletionKind.Function, "Deterministic seeded integer in [min, max]."),
    ];
}
