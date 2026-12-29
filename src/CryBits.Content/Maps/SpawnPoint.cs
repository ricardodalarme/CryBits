using CryBits.Content.Maps.Tiles;
using CryBits.Core.Math;

namespace CryBits.Content.Maps;

/// <summary>
/// A named spawn point authored on a map.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="MapDefinition.Spawns"/> holds the authored spawn points and is the source of truth for
/// this type. The per-tile <see cref="TileAttribute.Spawn"/> value is a compiler-materialized mirror
/// used by runtime spawn lookup.
/// </para>
/// <para>
/// For <see cref="SpawnKind.Npc"/> the authored NPC roster lives in
/// <see cref="MapDefinition.Npcs"/>: <see cref="NpcPlacement"/> owns the NPC identity, tile, and
/// respawn override (ADR-026), while a spawn point only marks a spawn site. When both describe the
/// same tile, W2-D resolves the placement as authoritative for the NPC and validates that they agree;
/// a <see cref="SpawnKind.Player"/> or <see cref="SpawnKind.Event"/> spawn never overrides an
/// <see cref="NpcPlacement"/>.
/// </para>
/// </remarks>
/// <param name="Id">The map-local spawn identifier.</param>
/// <param name="Position">The tile the spawn creates the actor on.</param>
/// <param name="Facing">The facing direction applied to the spawned actor.</param>
/// <param name="Kind">The kind of actor or event the spawn creates.</param>
public readonly record struct SpawnPoint(int Id, TilePosition Position, Direction Facing, SpawnKind Kind);
