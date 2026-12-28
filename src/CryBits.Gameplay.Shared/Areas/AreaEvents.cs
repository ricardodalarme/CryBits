using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Areas;

/// <summary>Which transition of an area triggered its effects for a target.</summary>
public enum AreaEffectPhase : byte
{
    /// <summary>The target just entered the active area.</summary>
    Entered = 0,

    /// <summary>The area pulsed while the target was inside.</summary>
    Stayed = 1,

    /// <summary>The target left the area or the area ended.</summary>
    Left = 2,
}

/// <summary>A fact: a persistent ground area was created.</summary>
/// <param name="Area">The zone-local handle of the area entity.</param>
/// <param name="Source">The entity that caused the area, or none for an environment.</param>
/// <param name="Definition">The area definition.</param>
/// <param name="Map">The map the area is on.</param>
/// <param name="At">The area's anchor in world units.</param>
/// <param name="Facing">The facing that directional shapes use.</param>
/// <param name="Floor">The floor the area lies on.</param>
/// <param name="Tick">When it was created.</param>
[Event("rpg.area_spawned")]
public readonly partial record struct AreaSpawnedEvent(
    EntityHandle Area,
    EntityHandle Source,
    ContentId<AreaDefinition> Definition,
    MapId Map,
    WorldPosition At,
    Direction Facing,
    int Floor,
    Tick Tick
);

/// <summary>A fact: an area triggered its enter, stay or leave effects for one target.</summary>
/// <param name="Area">The zone-local handle of the area entity.</param>
/// <param name="Source">The entity the effects belong to, or none when it is gone.</param>
/// <param name="Target">The entity the effects will apply to.</param>
/// <param name="Definition">The area definition.</param>
/// <param name="Phase">Which area transition triggered the effects.</param>
/// <param name="Tick">When the area requested the effects.</param>
[Event("rpg.area_effect")]
public readonly partial record struct AreaEffectEvent(
    EntityHandle Area,
    EntityHandle Source,
    EntityHandle Target,
    ContentId<AreaDefinition> Definition,
    AreaEffectPhase Phase,
    Tick Tick
);
