using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Gameplay.Shared.Maps;

/// <summary>
/// A pending transfer of an entity to another zone.
/// </summary>
/// <remarks>
/// The component is server-only: the source zone owns the entity until <see cref="State"/> reaches
/// <see cref="TransferState.Committed"/>. A default value has empty identities and an origin target,
/// so an unset transfer can never resolve to a real zone.
/// </remarks>
/// <param name="TargetZone">The zone the entity is transferring to.</param>
/// <param name="TargetMap">The map the entity will be placed on.</param>
/// <param name="TargetPosition">The tile the entity will be placed on.</param>
/// <param name="State">The stage of the transfer.</param>
[Component("rpg.zone_transfer")]
public readonly record struct ZoneTransfer(
    ZoneId TargetZone,
    MapId TargetMap,
    TilePosition TargetPosition,
    TransferState State
)
{
    /// <summary>Returns <see langword="true"/> when the transfer names both a zone and a map.</summary>
    public bool HasTarget => !TargetZone.IsEmpty && !TargetMap.IsEmpty;
}
