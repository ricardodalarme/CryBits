using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Statuses;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Definitions;

/// <summary>Lowers a target's hit points by <see cref="Amount"/> and stops at zero.</summary>
/// <param name="Amount">The hit points to remove; must be positive.</param>
public sealed record DamageEffect(int Amount = 0) : Effect
{
    /// <summary>
    /// Gets the damage type that decides which resistance, weakness or immunity of the target applies, or
    /// <see langword="null"/> for untyped damage.
    /// </summary>
    public ContentId<DamageTypeDefinition>? DamageType { get; init; }

    /// <inheritdoc />
    public override string Type => EffectTypes.Damage;

    /// <inheritdoc />
    public override bool EventCreditsUser => false;

    /// <inheritdoc />
    public override long ReportAmount => Amount;

    /// <inheritdoc />
    public override Effect WithAmount(long value) =>
        this with
        {
            Amount = (int)Math.Clamp(value, int.MinValue, int.MaxValue),
        };
}

/// <summary>Restores a target's hit points by <see cref="Amount"/> up to its maximum.</summary>
/// <param name="Amount">The hit points to restore; must be positive.</param>
public sealed record HealEffect(int Amount = 0) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.Heal;

    /// <inheritdoc />
    public override long ReportAmount => Amount;

    /// <inheritdoc />
    public override Effect WithAmount(long value) =>
        this with
        {
            Amount = (int)Math.Clamp(value, int.MinValue, int.MaxValue),
        };
}

/// <summary>Changes one vital pool of a target by a signed amount and clamps it into its bounds.</summary>
/// <param name="Vital">The vital pool the effect changes.</param>
/// <param name="Amount">The signed change; positive restores, negative drains.</param>
public sealed record ChangeVitalEffect(VitalKind Vital, int Amount = 0) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.ChangeVital;

    /// <inheritdoc />
    public override long ReportAmount => Amount;

    /// <inheritdoc />
    public override Effect WithAmount(long value) =>
        this with
        {
            Amount = (int)Math.Clamp(value, int.MinValue, int.MaxValue),
        };
}

/// <summary>Adds a stackable amount of one item to a target's inventory.</summary>
/// <param name="Item">The item definition to add.</param>
/// <param name="Amount">The number of items to add; must be positive.</param>
public sealed record GiveItemEffect(ContentId<ItemDefinition> Item, int Amount) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.GiveItem;

    /// <inheritdoc />
    public override long ReportAmount => Amount;

    /// <inheritdoc />
    public override Effect WithAmount(long value) =>
        this with
        {
            Amount = (int)Math.Clamp(value, int.MinValue, int.MaxValue),
        };
}

/// <summary>Removes a stackable amount of one item from a target's inventory.</summary>
/// <param name="Item">The item definition to remove.</param>
/// <param name="Amount">The number of items to remove; must be positive.</param>
public sealed record TakeItemEffect(ContentId<ItemDefinition> Item, int Amount) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.TakeItem;

    /// <inheritdoc />
    public override long ReportAmount => Amount;

    /// <inheritdoc />
    public override Effect WithAmount(long value) =>
        this with
        {
            Amount = (int)Math.Clamp(value, int.MinValue, int.MaxValue),
        };
}

/// <summary>Awards experience points to a target through the experience fact of the tick.</summary>
/// <param name="Amount">The experience to award; must be positive.</param>
public sealed record GiveExperienceEffect(long Amount) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.GiveExperience;

    /// <inheritdoc />
    public override long ReportAmount => Amount;

    /// <inheritdoc />
    public override Effect WithAmount(long value) =>
        this with
        {
            Amount = (int)Math.Clamp(value, int.MinValue, int.MaxValue),
        };
}

/// <summary>Moves a target instantly to a tile on a map.</summary>
/// <param name="Map">The destination map.</param>
/// <param name="Position">The destination tile inside the map bounds.</param>
public sealed record WarpEffect(MapId Map, TilePosition Position) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.Warp;
}

/// <summary>Sets the map and tile where a character returns after dying.</summary>
/// <param name="Map">The respawn map.</param>
/// <param name="Position">The respawn tile inside the map bounds.</param>
public sealed record SetRespawnEffect(MapId Map, TilePosition Position) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.SetRespawn;
}

/// <summary>Applies a named status to a target for a number of ticks.</summary>
/// <param name="Status">The non-empty status name.</param>
/// <param name="DurationTicks">How long the status lasts in simulation ticks; must be positive.</param>
public sealed record ApplyStatusEffect(string Status, int DurationTicks) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.ApplyStatus;

    /// <inheritdoc />
    public override long ReportAmount => DurationTicks;
}

/// <summary>Removes a named status (or all statuses of a <see cref="Category"/>) from a target.</summary>
/// <param name="Status">The status key to remove, or empty when removing by <paramref name="Category"/>.</param>
/// <param name="Category">Optional status category to remove (e.g. <see cref="StatusCategory.Poison"/>).</param>
public sealed record RemoveStatusEffect(string Status = "", StatusCategory Category = StatusCategory.None) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.RemoveStatus;
}

/// <summary>Teaches a player a spell.</summary>
/// <param name="Spell">The key of the spell.</param>
public sealed record LearnSpellEffect(string Spell) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.LearnSpell;
}

/// <summary>Teaches the recipient a recipe that must be learned.</summary>
/// <param name="Recipe">The recipe.</param>
public sealed record LearnRecipeEffect(ContentId<RecipeDefinition> Recipe) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.LearnRecipe;
}

/// <summary>Moves a target up to a number of tiles the way it faces, stopping before anything solid.</summary>
/// <param name="Tiles">The farthest it moves; must be positive.</param>
public sealed record DashEffect(int Tiles) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.Dash;
}

/// <summary>Mutates a character or world variable or switch.</summary>
/// <param name="Key">The variable key to mutate.</param>
/// <param name="Scope">Whether the variable belongs to the character or the whole world.</param>
/// <param name="Operation">The operation to apply (set, add, subtract, multiply, toggle, random).</param>
/// <param name="Value">The operand (or lower bound for <see cref="VariableOperation.Random"/>).</param>
/// <param name="MaxValue">The upper bound when <paramref name="Operation"/> is <see cref="VariableOperation.Random"/>.</param>
public sealed record SetVariableEffect(
    string Key,
    VariableScope Scope = VariableScope.Character,
    VariableOperation Operation = VariableOperation.Set,
    long Value = 1,
    long MaxValue = 0
) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.SetVariable;

    /// <inheritdoc />
    public override Effect WithAmount(long value) => this with { Value = value };
}

/// <summary>Restores a target's hit points and magic points to their maximums.</summary>
public sealed record FullRestoreEffect() : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.FullRestore;
}

/// <summary>Damages a target and heals the applying source for <see cref="HealPercent"/>% of actual damage dealt.</summary>
/// <param name="Amount">The base hit points to remove (may be overridden by <see cref="Effect.AmountFormula"/>).</param>
/// <param name="HealPercent">Percentage (0..200) of actual damage dealt returned to the source as healing.</param>
public sealed record DrainEffect(int Amount = 0, int HealPercent = 100) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.Drain;

    /// <inheritdoc />
    public override bool EventCreditsUser => false;

    /// <inheritdoc />
    public override long ReportAmount => Amount;

    /// <inheritdoc />
    public override Effect WithAmount(long value) =>
        this with
        {
            Amount = (int)Math.Clamp(value, int.MinValue, int.MaxValue),
        };
}

/// <summary>Revives a dead target with <see cref="HpPercent"/>% of its maximum hit points.</summary>
/// <param name="HpPercent">Percentage (1..100) of maximum HP restored on revival.</param>
public sealed record ReviveEffect(int HpPercent = 100) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.Revive;
}

/// <summary>Grants unspent stat points to the target's progression.</summary>
/// <param name="Amount">The number of stat points to grant; must be positive.</param>
public sealed record GiveStatPointsEffect(int Amount) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.GiveStatPoints;

    /// <inheritdoc />
    public override long ReportAmount => Amount;

    /// <inheritdoc />
    public override Effect WithAmount(long value) =>
        this with
        {
            Amount = (int)Math.Clamp(value, int.MinValue, int.MaxValue),
        };
}

/// <summary>Changes the target character's class to <see cref="ClassId"/>.</summary>
/// <param name="ClassId">The destination class definition.</param>
public sealed record ChangeClassEffect(ContentId<ClassDefinition> ClassId) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.ChangeClass;
}

/// <summary>Refunds all allocated primary and custom stat points back to unspent stat points.</summary>
public sealed record ResetStatsEffect() : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.ResetStats;
}

/// <summary>Shows a visual effect on a target. Everyone nearby sees it; the game itself is not changed.</summary>
/// <param name="Visual">The visual effect to show.</param>
public sealed record PlayVisualEffect(ContentId<VisualEffectDefinition> Visual) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.PlayVisual;
}

/// <summary>Calls a temporary summon owned by the applying source near it.</summary>
/// <param name="Summon">The summon definition to call.</param>
public sealed record SummonEffect(ContentId<SummonDefinition> Summon) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.Summon;
}
