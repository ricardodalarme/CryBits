namespace CryBits.Core.Math;

/// <summary>
/// A chunk coordinate on the chunk grid.
/// </summary>
/// <remarks>
/// A chunk is a square block of <see cref="SizeInTiles"/> tiles per edge. Coordinates may be
/// negative; conversion from tiles uses floor division.
/// </remarks>
/// <param name="X">The horizontal chunk index.</param>
/// <param name="Y">The vertical chunk index.</param>
public readonly record struct ChunkCoord(int X, int Y)
{
    /// <summary>Number of tiles along one chunk edge.</summary>
    public const int SizeInTiles = WorldUnits.TilesPerChunk;

    /// <summary>Number of world units along one chunk edge.</summary>
    public const int SizeInWorldUnits = WorldUnits.ChunkSize;

    /// <summary>Gets the chunk that contains a tile, flooring negative coordinates.</summary>
    /// <param name="tile">The tile position to convert.</param>
    /// <returns>The containing chunk.</returns>
    public static ChunkCoord FromTile(TilePosition tile) =>
        new(
            IntegerMath.FloorDiv(tile.X, SizeInTiles),
            IntegerMath.FloorDiv(tile.Y, SizeInTiles));

    /// <summary>Converts this chunk to the tile rectangle it covers.</summary>
    /// <returns>The chunk's tile bounds.</returns>
    /// <exception cref="OverflowException">The bounds are outside the <see cref="int"/> range.</exception>
    public TileRect ToTileRect() =>
        new(checked(X * SizeInTiles), checked(Y * SizeInTiles), SizeInTiles, SizeInTiles);

    /// <inheritdoc />
    public override string ToString() => $"{X},{Y}";
}
