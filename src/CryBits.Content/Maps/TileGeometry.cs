using CryBits.Core.Math;

namespace CryBits.Content.Maps;

/// <summary>
/// Integer helpers for converting between chunk-local tile indices and global tile positions.
/// </summary>
/// <remarks>
/// <para>
/// A chunk is a square block of <see cref="ChunkSizeInTiles"/> tiles per edge. Tiles inside a chunk
/// are addressed by a local index in row-major order, so local index <c>(y * 32) + x</c> maps to the
/// local coordinate <c>(x, y)</c>.
/// </para>
/// <para>
/// All helpers are integer-only and mirror <see cref="ChunkCoord.FromTile"/> and
/// <see cref="ChunkCoord.ToTileRect"/>, so negative chunk coordinates work without special cases.
/// Global-to-local conversion floors negative tiles through <see cref="ChunkCoord.FromTile"/>;
/// it never uses the remainder operator, which truncates toward zero.
/// </para>
/// <para>
/// The conversions round-trip: for any chunk and local index,
/// <c>ChunkOf(GlobalTile(chunk, index)) == chunk</c> and
/// <c>LocalIndex(GlobalTile(chunk, index)) == index</c>. <see cref="GlobalTile(ChunkCoord, int)"/>
/// is checked, so a chunk origin outside the <see cref="int"/> range is an
/// <see cref="OverflowException"/> rather than a wrapped tile.
/// </para>
/// </remarks>
public static class TileGeometry
{
    /// <summary>Number of tiles along one chunk edge.</summary>
    public const int ChunkSizeInTiles = ChunkCoord.SizeInTiles;

    /// <summary>Number of tiles in one chunk.</summary>
    public const int TilesPerChunk = ChunkSizeInTiles * ChunkSizeInTiles;

    /// <summary>Converts chunk-local coordinates to a row-major local tile index.</summary>
    /// <param name="localX">The horizontal tile index inside the chunk, from 0 through 31.</param>
    /// <param name="localY">The vertical tile index inside the chunk, from 0 through 31.</param>
    /// <returns>The local tile index in the range 0 through 1023.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="localX"/> or <paramref name="localY"/> is outside the chunk.
    /// </exception>
    public static int LocalIndex(int localX, int localY)
    {
        ValidateLocalCoordinate(localX, nameof(localX));
        ValidateLocalCoordinate(localY, nameof(localY));
        return (localY * ChunkSizeInTiles) + localX;
    }

    /// <summary>Gets the horizontal chunk-local coordinate of a local tile index.</summary>
    /// <param name="localIndex">The local tile index in the range 0 through 1023.</param>
    /// <returns>The horizontal coordinate in the range 0 through 31.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="localIndex"/> is outside the chunk.</exception>
    public static int LocalX(int localIndex)
    {
        ValidateLocalIndex(localIndex);
        return localIndex % ChunkSizeInTiles;
    }

    /// <summary>Gets the vertical chunk-local coordinate of a local tile index.</summary>
    /// <param name="localIndex">The local tile index in the range 0 through 1023.</param>
    /// <returns>The vertical coordinate in the range 0 through 31.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="localIndex"/> is outside the chunk.</exception>
    public static int LocalY(int localIndex)
    {
        ValidateLocalIndex(localIndex);
        return localIndex / ChunkSizeInTiles;
    }

    /// <summary>Determines whether a global tile belongs to a chunk.</summary>
    /// <param name="chunk">The chunk to test.</param>
    /// <param name="position">The global tile position to test.</param>
    /// <returns><see langword="true"/> when <paramref name="position"/> lies inside <paramref name="chunk"/>.</returns>
    public static bool ChunkContains(ChunkCoord chunk, TilePosition position) =>
        ChunkCoord.FromTile(position) == chunk;

    /// <summary>Gets the chunk that contains a global tile.</summary>
    /// <param name="position">The global tile position.</param>
    /// <returns>The containing chunk, computed with floor division for negative tiles.</returns>
    public static ChunkCoord ChunkOf(TilePosition position) => ChunkCoord.FromTile(position);

    /// <summary>Converts a global tile position to an index inside its chunk.</summary>
    /// <param name="position">The global tile position.</param>
    /// <returns>The row-major local tile index in the range 0 through 1023.</returns>
    public static int LocalIndex(TilePosition position) =>
        (LocalY(position) * ChunkSizeInTiles) + LocalX(position);

    /// <summary>Gets the horizontal chunk-local coordinate of a global tile.</summary>
    /// <param name="position">The global tile position.</param>
    /// <returns>The horizontal coordinate in the range 0 through 31.</returns>
    public static int LocalX(TilePosition position) =>
        position.X - (ChunkCoord.FromTile(position).X * ChunkSizeInTiles);

    /// <summary>Gets the vertical chunk-local coordinate of a global tile.</summary>
    /// <param name="position">The global tile position.</param>
    /// <returns>The vertical coordinate in the range 0 through 31.</returns>
    public static int LocalY(TilePosition position) =>
        position.Y - (ChunkCoord.FromTile(position).Y * ChunkSizeInTiles);

    /// <summary>Converts chunk-local coordinates to a global tile position.</summary>
    /// <param name="chunk">The chunk that owns the tile.</param>
    /// <param name="localX">The horizontal tile index inside the chunk, from 0 through 31.</param>
    /// <param name="localY">The vertical tile index inside the chunk, from 0 through 31.</param>
    /// <returns>The global tile position.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="localX"/> or <paramref name="localY"/> is outside the chunk.
    /// </exception>
    /// <exception cref="OverflowException">
    /// The global coordinate is outside the <see cref="int"/> range.
    /// </exception>
    public static TilePosition GlobalTile(ChunkCoord chunk, int localX, int localY) =>
        GlobalTile(chunk, LocalIndex(localX, localY));

    /// <summary>Converts a chunk-local tile index to a global tile position.</summary>
    /// <param name="chunk">The chunk that owns the tile.</param>
    /// <param name="localIndex">The local tile index in the range 0 through 1023.</param>
    /// <returns>The global tile position.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="localIndex"/> is outside the chunk.</exception>
    /// <exception cref="OverflowException">
    /// The global coordinate is outside the <see cref="int"/> range.
    /// </exception>
    /// <remarks>
    /// The result round-trips through <see cref="ChunkOf"/> and <see cref="LocalIndex(TilePosition)"/>.
    /// The multiplication and addition are checked, so an extreme chunk index such as
    /// <c>int.MaxValue / 32 + 1</c> throws instead of wrapping to a negative tile.
    /// </remarks>
    public static TilePosition GlobalTile(ChunkCoord chunk, int localIndex)
    {
        var localX = LocalX(localIndex);
        var localY = LocalY(localIndex);

        checked
        {
            return new TilePosition(
                (chunk.X * ChunkSizeInTiles) + localX,
                (chunk.Y * ChunkSizeInTiles) + localY);
        }
    }

    /// <summary>Validates a chunk-local coordinate.</summary>
    /// <param name="value">The local coordinate to validate.</param>
    /// <param name="parameterName">The parameter name reported by the exception.</param>
    /// <exception cref="ArgumentOutOfRangeException">The coordinate is outside the chunk.</exception>
    internal static void ValidateLocalCoordinate(int value, string parameterName)
    {
        if ((uint)value >= ChunkSizeInTiles)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                value,
                FormattableString.Invariant($"A chunk-local coordinate must be between 0 and {ChunkSizeInTiles - 1}."));
        }
    }

    /// <summary>Validates a chunk-local tile index.</summary>
    /// <param name="localIndex">The local index to validate.</param>
    /// <exception cref="ArgumentOutOfRangeException">The index is outside the chunk.</exception>
    internal static void ValidateLocalIndex(int localIndex)
    {
        if ((uint)localIndex >= TilesPerChunk)
        {
            throw new ArgumentOutOfRangeException(
                nameof(localIndex),
                localIndex,
                FormattableString.Invariant($"A chunk-local tile index must be between 0 and {TilesPerChunk - 1}."));
        }
    }
}
