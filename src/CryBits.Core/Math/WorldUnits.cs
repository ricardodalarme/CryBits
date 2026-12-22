namespace CryBits.Core.Math;

/// <summary>
/// Integer constants that define the relationship between tiles, world units, and chunks.
/// </summary>
/// <remarks>
/// Authoritative simulation positions never use floating point. One tile edge is
/// <see cref="PerTile"/> world units, and one chunk edge is <see cref="TilesPerChunk"/> tiles.
/// </remarks>
public static class WorldUnits
{
    /// <summary>Number of world units along one tile edge.</summary>
    public const int PerTile = 1024;

    /// <summary>The farthest a character may move in one tick.</summary>
    public const int MaxSpeedPerTick = 16 * PerTile;

    /// <summary>Number of tiles along one chunk edge.</summary>
    public const int TilesPerChunk = 32;

    /// <summary>Number of world units along one chunk edge.</summary>
    public const int ChunkSize = PerTile * TilesPerChunk;
}
