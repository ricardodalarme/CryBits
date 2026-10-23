using System.Globalization;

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
    /// <exception cref="OverflowException">
    /// The origin or the exclusive edge is outside the <see cref="int"/> range.
    /// </exception>
    /// <remarks>
    /// The whole rectangle is validated before it is returned, so the result never has an
    /// overflowing <see cref="TileRect.Right"/> or <see cref="TileRect.Bottom"/>.
    /// </remarks>
    public TileRect ToTileRect()
    {
        checked
        {
            var x = X * SizeInTiles;
            var y = Y * SizeInTiles;

            _ = x + SizeInTiles;
            _ = y + SizeInTiles;

            return new TileRect(x, y, SizeInTiles, SizeInTiles);
        }
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{X},{Y}");
}
