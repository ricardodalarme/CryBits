using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Gameplay.Shared.Death;

/// <summary>Where a player last died, kept until they walk back to that spot.</summary>
/// <param name="Map">The map where the character fell.</param>
/// <param name="Tile">The tile where the character fell.</param>
/// <param name="HasPlace">Whether a death place is currently recorded.</param>
[Component("rpg.death_place", Saved = true, Version = 1, EveryPlayer = true)]
public readonly record struct DeathLocation(MapId Map, TilePosition Tile, bool HasPlace);

/// <summary>Where a player chose to return after dying, such as a respawn shrine.</summary>
/// <param name="Map">The bound respawn map.</param>
/// <param name="Tile">The bound respawn tile.</param>
/// <param name="HasPlace">Whether a respawn place is currently bound.</param>
[Component("rpg.respawn_place", Saved = true, Version = 1, EveryPlayer = true)]
public readonly record struct RespawnLocation(MapId Map, TilePosition Tile, bool HasPlace);
