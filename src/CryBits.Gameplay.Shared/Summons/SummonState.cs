using CryBits.Content.Definitions.Npcs;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Summons;

/// <summary>
/// The server-side binding of a summoned creature to its owner. The summon itself is a normal NPC entity for
/// currency, movement, rendering and replication; this component carries the owner, definition and expiry.
/// </summary>
/// <param name="Definition">The summon definition that created it.</param>
/// <param name="Owner">The entity that owns it, or <see cref="EntityHandle.None"/> when none is recorded.</param>
/// <param name="OwnerKey">The owner's durable key, checked so a recycled handle never credits the wrong entity.</param>
/// <param name="ExpiresAtTick">The tick at which the summon disappears.</param>
/// <param name="Order">Whether the summon follows its owner or stays where it appeared.</param>
[Component("rpg.summon")]
public readonly record struct SummonState(
    ContentId<SummonDefinition> Definition,
    EntityHandle Owner,
    EntityKey OwnerKey,
    long ExpiresAtTick,
    SummonOrder Order
)
{
    /// <summary>The value <c>NpcState.SpawnIndex</c> holds for a summon, distinct from placed NPCs and helpers.</summary>
    public const int SpawnIndex = int.MinValue + 2;

    /// <summary>Gets a value indicating whether a live owner is recorded.</summary>
    public bool HasOwner => !Owner.IsNone;
}
