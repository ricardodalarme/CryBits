using CryBits.Content.Definitions.Npcs;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Gameplay.Shared.Spawning;

/// <summary>
/// The respawn binding of a spawned non-player character.
/// </summary>
/// <remarks>
/// The component is server-only: it describes where and when the spawn point recreates the entity.
/// A default value has no definition and an empty spawn tile, which no spawn point can match.
/// <see cref="SpawnMap"/> is the authoritative spawn-side map; the current <c>Position.Map</c> may differ
/// after a warp and never redefines the slot.
/// </remarks>
/// <param name="Definition">The NPC definition to respawn.</param>
/// <param name="SpawnTile">The tile the entity respawns on.</param>
/// <param name="RespawnSeconds">The number of seconds the spawn point waits before respawning.</param>
/// <param name="RespawnAtTick">The tick at which the entity may respawn, or zero when it is alive.</param>
/// <param name="SpawnMap">
/// The map the entity respawns on, or <see cref="MapId.Empty"/> when the binding predates the field and the
/// current position map is the fallback. A warped NPC keeps its authored spawn map here, which is what
/// makes the slot identity stable across a zone transfer.
/// </param>
[Component("rpg.spawn")]
public readonly record struct Spawn(
    ContentId<NpcDefinition> Definition,
    TilePosition SpawnTile,
    int RespawnSeconds,
    long RespawnAtTick,
    MapId SpawnMap = default
);
