using System.Collections.Immutable;
using CryBits.Content.Definitions.Tilesets;

namespace CryBits.Content.Maps.Tiles;

/// <summary>
/// A layer of a 32×32-tile chunk, stored as structure-of-arrays.
/// </summary>
/// <remarks>
/// <para>
/// The four arrays are parallel: index <c>i</c> of every array describes the same tile. A layer is
/// either empty (all arrays have length zero, meaning the layer was never authored) or complete
/// (every array has exactly <see cref="Length"/> entries). The constructor rejects mixed lengths, so
/// readers never have to guard against a partially populated layer.
/// </para>
/// <para>
/// The layer is immutable and holds no coordinates of its own; its position is the owning chunk's
/// <see cref="Core.Math.ChunkCoord"/>. <see cref="TileFlags.Animated"/> refers to the
/// animation frames of the asset selected by <see cref="AssetIndex"/>; there is no per-tile frame
/// sequence.
/// </para>
/// </remarks>
public sealed class TileLayer
{
    /// <summary>Creates a tile layer from parallel tile arrays.</summary>
    /// <param name="assetIndex">The asset palette indices, empty or exactly <see cref="Length"/> entries.</param>
    /// <param name="sourceX">The horizontal source offsets, empty or exactly <see cref="Length"/> entries.</param>
    /// <param name="sourceY">The vertical source offsets, empty or exactly <see cref="Length"/> entries.</param>
    /// <param name="flags">The tile flags, empty or exactly <see cref="Length"/> entries.</param>
    /// <exception cref="ArgumentException">
    /// The arrays do not have the same length, or the shared length is neither zero nor
    /// <see cref="Length"/>.
    /// </exception>
    public TileLayer(
        ImmutableArray<ushort> assetIndex,
        ImmutableArray<ushort> sourceX,
        ImmutableArray<ushort> sourceY,
        ImmutableArray<TileFlags> flags
    )
    {
        assetIndex = ContentArrays.Normalize(assetIndex);
        sourceX = ContentArrays.Normalize(sourceX);
        sourceY = ContentArrays.Normalize(sourceY);
        flags = ContentArrays.Normalize(flags);

        Validate(assetIndex, sourceX, sourceY, flags);

        AssetIndex = assetIndex;
        SourceX = sourceX;
        SourceY = sourceY;
        Flags = flags;
    }

    /// <summary>The number of tiles in a complete layer.</summary>
    public const int Length = TileGeometry.TilesPerChunk;

    /// <summary>The layer that carries no authored tiles.</summary>
    /// <remarks>
    /// Empty chunks are absent from a map instead of being stored as dense zero arrays, so an
    /// unauthored layer is represented by this shared instance.
    /// </remarks>
    public static TileLayer Empty { get; } = new(default, default, default, default);

    /// <summary>The asset palette indices of the tiles.</summary>
    public ImmutableArray<ushort> AssetIndex { get; }

    /// <summary>The horizontal source offsets in pixels inside the referenced assets.</summary>
    public ImmutableArray<ushort> SourceX { get; }

    /// <summary>The vertical source offsets in pixels inside the referenced assets.</summary>
    public ImmutableArray<ushort> SourceY { get; }

    /// <summary>The rendering and authoring flags of the tiles.</summary>
    public ImmutableArray<TileFlags> Flags { get; }

    /// <summary>Returns <see langword="true"/> when the layer carries no authored tiles.</summary>
    public bool IsEmpty => AssetIndex.Length == 0;

    /// <summary>Whether no cell shows anything: no tiles at all, or only the default see-through cell.</summary>
    public bool IsBlank
    {
        get
        {
            for (var i = 0; i < AssetIndex.Length; i++)
            {
                if (AssetIndex[i] != 0 || SourceX[i] != 0 || SourceY[i] != 0 || Flags[i] != TileFlags.None)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>Gets one tile by chunk-local index.</summary>
    /// <param name="localIndex">The local tile index in the range 0 through 1023.</param>
    /// <returns>The tile stored at <paramref name="localIndex"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="localIndex"/> is outside the chunk, or the layer is empty.
    /// </exception>
    public MapTile this[int localIndex]
    {
        get
        {
            if (IsEmpty)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(localIndex),
                    localIndex,
                    "An empty tile layer carries no tiles to read."
                );
            }

            TileGeometry.ValidateLocalIndex(localIndex);
            return new MapTile(AssetIndex[localIndex], SourceX[localIndex], SourceY[localIndex], Flags[localIndex]);
        }
    }

    /// <summary>Gets one tile by chunk-local coordinates.</summary>
    /// <param name="localX">The horizontal tile index inside the chunk, from 0 through 31.</param>
    /// <param name="localY">The vertical tile index inside the chunk, from 0 through 31.</param>
    /// <returns>The tile stored at the coordinate.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A coordinate is outside the chunk, or the layer is empty.
    /// </exception>
    public MapTile GetTile(int localX, int localY) => this[TileGeometry.LocalIndex(localX, localY)];

    /// <summary>Validates that the layer arrays are parallel and either empty or complete.</summary>
    /// <param name="assetIndex">The asset palette indices to validate.</param>
    /// <param name="sourceX">The horizontal source offsets to validate.</param>
    /// <param name="sourceY">The vertical source offsets to validate.</param>
    /// <param name="flags">The tile flags to validate.</param>
    /// <exception cref="ArgumentException">
    /// The arrays do not have the same length, or the shared length is neither zero nor
    /// <see cref="Length"/>.
    /// </exception>
    public static void Validate(
        ImmutableArray<ushort> assetIndex,
        ImmutableArray<ushort> sourceX,
        ImmutableArray<ushort> sourceY,
        ImmutableArray<TileFlags> flags
    )
    {
        assetIndex = ContentArrays.Normalize(assetIndex);
        sourceX = ContentArrays.Normalize(sourceX);
        sourceY = ContentArrays.Normalize(sourceY);
        flags = ContentArrays.Normalize(flags);

        var length = assetIndex.Length;
        if (sourceX.Length != length || sourceY.Length != length || flags.Length != length)
        {
            throw new ArgumentException("Every tile layer array must have the same length.", nameof(assetIndex));
        }

        if (length is not 0 and not Length)
        {
            throw new ArgumentException(
                FormattableString.Invariant(
                    $"A tile layer must be empty or contain exactly {Length} tiles, but it contains {length}."
                ),
                nameof(assetIndex)
            );
        }
    }
}
