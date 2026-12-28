using CryBits.Content.Definitions;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Gameplay.Shared.Areas;

/// <summary>
/// A request from a spell, effect, script or module to leave a persistent ground area. Append it to the
/// tick's command buffer with <c>context.Commands.Add(...)</c> and the area system creates the area later
/// in the same tick.
/// </summary>
/// <param name="Definition">The area definition to create.</param>
/// <param name="Source">The entity that caused it, or <see cref="EntityHandle.None"/> for an environment.</param>
/// <param name="Map">The map the area is on.</param>
/// <param name="At">The area's anchor in world units.</param>
/// <param name="Facing">The facing that directional shapes use.</param>
/// <param name="Floor">The floor the area lies on.</param>
public readonly record struct AreaSpawnRequest(
    ContentId<AreaDefinition> Definition,
    EntityHandle Source,
    MapId Map,
    WorldPosition At,
    Direction Facing,
    int Floor);
