using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// The respawn binding of a spawned non-player character.
/// </summary>
/// <remarks>
/// The component is server-only: it describes where and when the spawn point recreates the entity.
/// A default value has no definition and an empty spawn tile, which no spawn point can match.
/// </remarks>
/// <param name="Definition">The NPC definition to respawn.</param>
/// <param name="SpawnTile">The tile the entity respawns on.</param>
/// <param name="RespawnSeconds">The number of seconds the spawn point waits before respawning.</param>
/// <param name="RespawnAtTick">The tick at which the entity may respawn, or zero when it is alive.</param>
public readonly record struct Spawn(
    ContentId<NpcDefinition> Definition,
    TilePosition SpawnTile,
    int RespawnSeconds,
    long RespawnAtTick);
