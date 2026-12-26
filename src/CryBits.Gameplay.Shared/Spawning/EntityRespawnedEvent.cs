using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Spawning;

/// <summary>
/// A fact: a dead entity came back.
/// </summary>
/// <remarks>
/// The event reports the tile the entity reappears on, so a client does not have to infer a spawn point
/// from content.
/// </remarks>
/// <param name="Entity">The zone-local handle of the respawned entity.</param>
/// <param name="Position">The tile the entity respawned on.</param>
/// <param name="Tick">The tick at which the entity respawned.</param>
[Event("rpg.entity_respawned")]
public readonly partial record struct EntityRespawnedEvent(EntityHandle Entity, TilePosition Position, Tick Tick);
