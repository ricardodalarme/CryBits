using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>
/// The neighbour bit order shared by autotile rules.
/// </summary>
/// <remarks>
/// The eight bits run clockwise from the top, the same order as the standard blob and Tiled wang
/// layouts: north 1, north-east 2, east 4, south-east 8, south 16, south-west 32, west 64, north-west
/// 128.
/// </remarks>
[Flags]
public enum AutotileNeighbors : byte
{
    /// <summary>No neighbours belong to the autotile.</summary>
    None = 0,

    /// <summary>The tile to the north belongs to the autotile.</summary>
    North = 1,

    /// <summary>The tile to the north-east belongs to the autotile.</summary>
    NorthEast = 2,

    /// <summary>The tile to the east belongs to the autotile.</summary>
    East = 4,

    /// <summary>The tile to the south-east belongs to the autotile.</summary>
    SouthEast = 8,

    /// <summary>The tile to the south belongs to the autotile.</summary>
    South = 16,

    /// <summary>The tile to the south-west belongs to the autotile.</summary>
    SouthWest = 32,

    /// <summary>The tile to the west belongs to the autotile.</summary>
    West = 64,

    /// <summary>The tile to the north-west belongs to the autotile.</summary>
    NorthWest = 128,
}

/// <summary>
/// Deterministic neighbour-mask resolution for the 16-tile and 47-tile autotile layouts.
/// </summary>
/// <remarks>
/// <para>
/// The 16-tile layout reads the four orthogonal neighbours. Its pattern slot is the four-bit mask
/// <c>north | east &lt;&lt; 1 | south &lt;&lt; 2 | west &lt;&lt; 3</c>, so slot 0 is an isolated tile
/// and slot 15 is a fully surrounded tile.
/// </para>
/// <para>
/// The 47-tile layout reads all eight neighbours and canonicalizes the mask first: a diagonal bit is
/// cleared unless both of its adjacent orthogonal bits are set. The canonical masks are ordered
/// ascending, which gives the 47 pattern slots used by the common blob layout.
/// </para>
/// </remarks>
public static class AutotileRules
{
    /// <summary>The number of pattern slots of the 16-tile layout.</summary>
    public const int SixteenTileCount = 16;

    /// <summary>The number of pattern slots of the 47-tile blob layout.</summary>
    public const int Blob47TileCount = 47;

    private static readonly ImmutableArray<byte> BlobMasks = BuildBlobMasks();
    private static readonly ImmutableArray<byte> BlobIndexByMask = BuildBlobIndex(BlobMasks);

    /// <summary>The 47 canonical blob masks in ascending order.</summary>
    public static ImmutableArray<byte> Blob47Masks => BlobMasks;

    /// <summary>Returns whether a layout value is defined by <see cref="AutotileLayout"/>.</summary>
    /// <param name="layout">The layout to test.</param>
    /// <returns><see langword="true"/> when the layout is defined.</returns>
    public static bool IsDefined(AutotileLayout layout) =>
        layout is AutotileLayout.Sixteen or AutotileLayout.Blob47;

    /// <summary>Returns the number of pattern slots of a layout.</summary>
    /// <param name="layout">The layout.</param>
    /// <returns>16 for <see cref="AutotileLayout.Sixteen"/> and 47 for <see cref="AutotileLayout.Blob47"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The layout is not defined.</exception>
    public static int TileCount(AutotileLayout layout) =>
        layout switch
        {
            AutotileLayout.Sixteen => SixteenTileCount,
            AutotileLayout.Blob47 => Blob47TileCount,
            _ => throw new ArgumentOutOfRangeException(
                nameof(layout),
                layout,
                "The autotile layout is not defined."),
        };

    /// <summary>Folds a raw eight-neighbour mask to the canonical blob mask.</summary>
    /// <param name="rawMask">The raw neighbour bits.</param>
    /// <returns>
    /// The same mask with every diagonal bit cleared unless both of its adjacent orthogonal bits are
    /// set.
    /// </returns>
    public static byte Canonicalize(byte rawMask)
    {
        const byte cardinal =
            (byte)(AutotileNeighbors.North | AutotileNeighbors.East | AutotileNeighbors.South | AutotileNeighbors.West);
        var mask = (byte)(rawMask & cardinal);

        if ((rawMask & (byte)AutotileNeighbors.NorthEast) != 0 &&
            (rawMask & (byte)AutotileNeighbors.North) != 0 &&
            (rawMask & (byte)AutotileNeighbors.East) != 0)
        {
            mask |= (byte)AutotileNeighbors.NorthEast;
        }

        if ((rawMask & (byte)AutotileNeighbors.SouthEast) != 0 &&
            (rawMask & (byte)AutotileNeighbors.South) != 0 &&
            (rawMask & (byte)AutotileNeighbors.East) != 0)
        {
            mask |= (byte)AutotileNeighbors.SouthEast;
        }

        if ((rawMask & (byte)AutotileNeighbors.SouthWest) != 0 &&
            (rawMask & (byte)AutotileNeighbors.South) != 0 &&
            (rawMask & (byte)AutotileNeighbors.West) != 0)
        {
            mask |= (byte)AutotileNeighbors.SouthWest;
        }

        if ((rawMask & (byte)AutotileNeighbors.NorthWest) != 0 &&
            (rawMask & (byte)AutotileNeighbors.North) != 0 &&
            (rawMask & (byte)AutotileNeighbors.West) != 0)
        {
            mask |= (byte)AutotileNeighbors.NorthWest;
        }

        return mask;
    }

    /// <summary>Converts a raw eight-neighbour mask to the four-bit 16-layout mask.</summary>
    /// <param name="rawMask">The raw neighbour bits.</param>
    /// <returns>
    /// The cardinal mask <c>north 1, east 2, south 4, west 8</c>. Diagonals are ignored.
    /// </returns>
    public static int CardinalMask(byte rawMask)
    {
        var mask = 0;
        if ((rawMask & (byte)AutotileNeighbors.North) != 0)
        {
            mask |= 1;
        }

        if ((rawMask & (byte)AutotileNeighbors.East) != 0)
        {
            mask |= 2;
        }

        if ((rawMask & (byte)AutotileNeighbors.South) != 0)
        {
            mask |= 4;
        }

        if ((rawMask & (byte)AutotileNeighbors.West) != 0)
        {
            mask |= 8;
        }

        return mask;
    }

    /// <summary>Builds the raw eight-neighbour mask from a membership test.</summary>
    /// <param name="matches">
    /// Answers whether the tile at an offset relative to the centre belongs to the same autotile. The
    /// offsets are passed in the <see cref="AutotileNeighbors"/> order, starting with north and moving
    /// clockwise.
    /// </param>
    /// <returns>The raw eight-neighbour mask.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matches"/> is <see langword="null"/>.</exception>
    public static byte NeighborMask(Func<int, int, bool> matches)
    {
        ArgumentNullException.ThrowIfNull(matches);

        var mask = 0;
        if (matches(0, -1))
        {
            mask |= (byte)AutotileNeighbors.North;
        }

        if (matches(1, -1))
        {
            mask |= (byte)AutotileNeighbors.NorthEast;
        }

        if (matches(1, 0))
        {
            mask |= (byte)AutotileNeighbors.East;
        }

        if (matches(1, 1))
        {
            mask |= (byte)AutotileNeighbors.SouthEast;
        }

        if (matches(0, 1))
        {
            mask |= (byte)AutotileNeighbors.South;
        }

        if (matches(-1, 1))
        {
            mask |= (byte)AutotileNeighbors.SouthWest;
        }

        if (matches(-1, 0))
        {
            mask |= (byte)AutotileNeighbors.West;
        }

        if (matches(-1, -1))
        {
            mask |= (byte)AutotileNeighbors.NorthWest;
        }

        return (byte)mask;
    }

    /// <summary>Resolves a raw eight-neighbour mask to a pattern slot.</summary>
    /// <param name="layout">The autotile layout.</param>
    /// <param name="rawMask">The raw neighbour bits.</param>
    /// <returns>A slot in the range 0 through <see cref="TileCount"/> minus one.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The layout is not defined.</exception>
    public static int PatternIndex(AutotileLayout layout, byte rawMask)
    {
        if (!TryPatternIndex(layout, rawMask, out var index))
        {
            throw new ArgumentOutOfRangeException(
                nameof(layout),
                layout,
                "The autotile layout is not defined.");
        }

        return index;
    }

    /// <summary>Attempts to resolve a raw eight-neighbour mask to a pattern slot.</summary>
    /// <param name="layout">The autotile layout.</param>
    /// <param name="rawMask">The raw neighbour bits.</param>
    /// <param name="index">The resolved pattern slot when the layout is defined.</param>
    /// <returns><see langword="true"/> when the layout is defined.</returns>
    public static bool TryPatternIndex(AutotileLayout layout, byte rawMask, out int index)
    {
        switch (layout)
        {
            case AutotileLayout.Sixteen:
                index = CardinalMask(rawMask);
                return true;

            case AutotileLayout.Blob47:
                index = BlobIndexByMask[Canonicalize(rawMask)];
                return true;

            default:
                index = -1;
                return false;
        }
    }

    private static ImmutableArray<byte> BuildBlobMasks()
    {
        var seen = new SortedSet<byte>();
        for (var raw = 0; raw < 256; raw++)
        {
            seen.Add(Canonicalize((byte)raw));
        }

        return [.. seen];
    }

    private static ImmutableArray<byte> BuildBlobIndex(ImmutableArray<byte> masks)
    {
        var index = ImmutableArray.CreateBuilder<byte>(256);
        for (var raw = 0; raw < 256; raw++)
        {
            var position = masks.IndexOf(Canonicalize((byte)raw));
            index.Add(checked((byte)position));
        }

        return index.MoveToImmutable();
    }
}
