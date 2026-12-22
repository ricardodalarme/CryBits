using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Definitions;

/// <summary>Lowers a target's hit points by <see cref="Amount"/> and stops at zero.</summary>
/// <param name="Amount">The hit points to remove; must be positive.</param>
public sealed record DamageEffect(int Amount) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.Damage;
}

/// <summary>Restores a target's hit points by <see cref="Amount"/> up to its maximum.</summary>
/// <param name="Amount">The hit points to restore; must be positive.</param>
public sealed record HealEffect(int Amount) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.Heal;
}

/// <summary>Changes one vital pool of a target by a signed amount and clamps it into its bounds.</summary>
/// <param name="Vital">The vital pool the effect changes.</param>
/// <param name="Amount">The signed change; positive restores, negative drains.</param>
public sealed record ChangeVitalEffect(VitalKind Vital, int Amount) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.ChangeVital;
}

/// <summary>Adds a stackable amount of one item to a target's inventory.</summary>
/// <param name="Item">The item definition to add.</param>
/// <param name="Amount">The number of items to add; must be positive.</param>
public sealed record GiveItemEffect(ContentId<ItemDefinition> Item, int Amount) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.GiveItem;
}

/// <summary>Removes a stackable amount of one item from a target's inventory.</summary>
/// <param name="Item">The item definition to remove.</param>
/// <param name="Amount">The number of items to remove; must be positive.</param>
public sealed record TakeItemEffect(ContentId<ItemDefinition> Item, int Amount) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.TakeItem;
}

/// <summary>Awards experience points to a target through the experience fact of the tick.</summary>
/// <param name="Amount">The experience to award; must be positive.</param>
public sealed record GiveExperienceEffect(long Amount) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.GiveExperience;
}

/// <summary>Moves a target instantly to a tile on a map.</summary>
/// <param name="Map">The destination map.</param>
/// <param name="Position">The destination tile inside the map bounds.</param>
public sealed record WarpEffect(MapId Map, TilePosition Position) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.Warp;
}

/// <summary>Applies a named status to a target for a number of ticks.</summary>
/// <param name="Status">The non-empty status name.</param>
/// <param name="DurationTicks">How long the status lasts in simulation ticks; must be positive.</param>
public sealed record ApplyStatusEffect(string Status, int DurationTicks) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.ApplyStatus;
}

/// <summary>Removes a named status from a target.</summary>
/// <param name="Status">The non-empty status name.</param>
public sealed record RemoveStatusEffect(string Status) : Effect
{
    /// <inheritdoc />
    public override string Type => EffectTypes.RemoveStatus;
}
