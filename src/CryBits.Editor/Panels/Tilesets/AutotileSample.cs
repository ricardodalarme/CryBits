using CryBits.Content.Definitions.Tilesets;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>A shape with corners, a hole, a line and a lone tile, to show how an autotile joins up.</summary>
public static class AutotileSample
{
    private static readonly string[] Shape = ["xxxx..x", "x.xx..x", "xxxxxxx", "..xx...", "x.xx.x."];

    /// <summary>The width of the sample in cells.</summary>
    public static int Width => 7;

    /// <summary>The tile index of every cell, row by row; <see langword="null"/> where it is empty.</summary>
    public static IEnumerable<int?> Draw(AutotileDefinition autotile)
    {
        for (var y = 0; y < Shape.Length; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var (cellX, cellY) = (x, y);
                yield return Filled(x, y)
                    ? autotile.ResolveTileIndex(AutotileRules.NeighborMask((dx, dy) => Filled(cellX + dx, cellY + dy)))
                    : null;
            }
        }
    }

    /// <summary>The neighbours of one pattern slot of a layout.</summary>
    public static byte MaskOf(AutotileLayout layout, int slot)
    {
        if (layout == AutotileLayout.Blob47)
        {
            return AutotileRules.Blob47Masks[slot];
        }

        // Sixteen slots count north 1, east 2, south 4 and west 8.
        var mask = AutotileNeighbors.None;
        mask |= (slot & 1) != 0 ? AutotileNeighbors.North : 0;
        mask |= (slot & 2) != 0 ? AutotileNeighbors.East : 0;
        mask |= (slot & 4) != 0 ? AutotileNeighbors.South : 0;
        mask |= (slot & 8) != 0 ? AutotileNeighbors.West : 0;
        return (byte)mask;
    }

    private static bool Filled(int x, int y) => y >= 0 && y < Shape.Length && x >= 0 && x < Width && Shape[y][x] == 'x';
}
