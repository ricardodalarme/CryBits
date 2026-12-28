using CryBits.Content.Definitions;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Gameplay.Shared.Summons;

/// <summary>
/// A request from a spell effect, item, script or module to call a summon. Append it to the tick's command
/// buffer with <c>context.Commands.Add(...)</c> and the summon system creates it later in the same tick.
/// </summary>
/// <param name="Definition">The summon definition to call.</param>
/// <param name="Owner">The entity that owns the summon.</param>
/// <param name="Map">The map the summon appears on.</param>
/// <param name="At">The point the summon appears near, in world units.</param>
/// <param name="Facing">The facing the summon starts with.</param>
/// <param name="Floor">The floor the summon appears on.</param>
public readonly record struct SummonRequest(
    ContentId<SummonDefinition> Definition,
    EntityHandle Owner,
    MapId Map,
    WorldPosition At,
    Direction Facing,
    int Floor);
