using CryBits.Content.Maps.Areas;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Server.Movement;

/// <summary>An entity entered a rectangular event or safe area.</summary>
/// <param name="Entity">The entity that entered.</param>
/// <param name="AreaId">The map-local area identifier.</param>
/// <param name="Kind">The behaviour of the area.</param>
/// <param name="Trigger">The trigger name of an event area, or empty for other kinds.</param>
/// <param name="Tick">The authoritative tick of the entry.</param>
public readonly record struct MapAreaEnteredEvent(
    EntityHandle Entity,
    int AreaId,
    MapAreaKind Kind,
    FixedString32 Trigger,
    Tick Tick
);
