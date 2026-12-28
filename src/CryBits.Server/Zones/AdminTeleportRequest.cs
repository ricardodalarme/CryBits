using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Server.Zones;

/// <summary>One queued administrative teleport request.</summary>
/// <param name="AccountId">The account that owns the character.</param>
/// <param name="CharacterId">The character to move.</param>
/// <param name="Map">The destination map.</param>
/// <param name="Tile">The destination tile.</param>
public readonly record struct AdminTeleportRequest(Guid AccountId, Guid CharacterId, MapId Map, TilePosition Tile);
