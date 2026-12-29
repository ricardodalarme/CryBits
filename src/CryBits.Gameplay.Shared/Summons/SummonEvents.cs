using CryBits.Content.Definitions.Npcs;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Summons;

/// <summary>Why a summon ended.</summary>
public enum SummonEndReason : byte
{
    /// <summary>Its duration ran out.</summary>
    Expired = 0,

    /// <summary>Its owner died, left the map or disconnected.</summary>
    OwnerGone = 1,

    /// <summary>It was defeated.</summary>
    Defeated = 2,

    /// <summary>Its definition or binding was removed.</summary>
    Removed = 3,
}

/// <summary>A fact: a summon was created.</summary>
/// <param name="Summon">The zone-local handle of the summon.</param>
/// <param name="Owner">The entity that owns it.</param>
/// <param name="Definition">The summon definition.</param>
/// <param name="ExpiresAtTick">The tick at which it disappears.</param>
/// <param name="Map">The map it appeared on.</param>
/// <param name="At">The point it appeared at, in world units.</param>
/// <param name="Tick">When it was created.</param>
[Event("rpg.summon_spawned")]
public readonly partial record struct SummonSpawnedEvent(
    EntityHandle Summon,
    EntityHandle Owner,
    ContentId<SummonDefinition> Definition,
    long ExpiresAtTick,
    MapId Map,
    WorldPosition At,
    Tick Tick
);

/// <summary>A fact: a summon ended and is about to leave the world.</summary>
/// <param name="Summon">The zone-local handle of the summon.</param>
/// <param name="Owner">The entity that owned it, or none when it is gone.</param>
/// <param name="Definition">The summon definition.</param>
/// <param name="Reason">Why it ended.</param>
/// <param name="Tick">When it ended.</param>
[Event("rpg.summon_ended")]
public readonly partial record struct SummonEndedEvent(
    EntityHandle Summon,
    EntityHandle Owner,
    ContentId<SummonDefinition> Definition,
    SummonEndReason Reason,
    Tick Tick
);
