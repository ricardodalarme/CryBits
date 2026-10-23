using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// The server-side state of a non-player character.
/// </summary>
/// <remarks>
/// The component holds a process-local <see cref="EntityHandle"/>, so it is server-only and never
/// replicated. <see cref="EntityHandle.None"/> is the explicit "no target" sentinel: construct the
/// component with it instead of relying on <c>default</c>.
/// </remarks>
/// <param name="Definition">The NPC definition the entity was spawned from.</param>
/// <param name="Target">The entity this NPC currently focuses, or <see cref="EntityHandle.None"/>.</param>
/// <param name="SpawnIndex">The spawn point index this NPC belongs to, or a negative value when it is not spawned.</param>
/// <param name="RespawnTick">The tick at which the spawn point may respawn this NPC, or zero when it does not respawn.</param>
public readonly record struct NpcState(
    ContentId<NpcDefinition> Definition,
    EntityHandle Target,
    int SpawnIndex,
    long RespawnTick);
