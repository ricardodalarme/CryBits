using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Editor.Panels.Maps.Thumbnails;

/// <summary>A small picture of a map as premultiplied RGBA pixels.</summary>
public sealed record MapPicture(int Width, int Height, ReadOnlyMemory<byte> Pixels);

/// <summary>Draws a map with one averaged colour per tile; the work follows the picture size, not the map size.</summary>
public static class MapThumbnailRenderer
{
    /// <summary>The widest picture.</summary>
    public const int MaxWidth = 80;

    /// <summary>The tallest picture.</summary>
    public const int MaxHeight = 60;

    /// <summary>Draws the map.</summary>
    /// <param name="map">The map.</param>
    /// <param name="sheet">The tile colours of a tileset picture, or <see langword="null"/> when unreadable.</param>
    public static MapPicture Render(MapContent map, Func<AssetId, SheetColors?> sheet)
    {
        var bounds = map.Definition.Bounds;
        if (bounds.IsEmpty)
        {
            return new MapPicture(1, 1, new byte[4]);
        }

        // Whole pixels per tile stay sharp; a map larger than the picture is sampled.
        var scale = Math.Min((double)MaxWidth / bounds.Width, (double)MaxHeight / bounds.Height);
        scale = scale >= 1 ? Math.Floor(scale) : scale;
        var width = Math.Max(1, (int)(bounds.Width * scale));
        var height = Math.Max(1, (int)(bounds.Height * scale));
        var pixels = new byte[width * height * 4];
        var palette = map.Definition.AssetPalette;
        var sheets = palette.Select(asset => asset.IsEmpty ? null : sheet(asset)).ToArray();

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var tile = new TilePosition(bounds.X + (int)(x / scale), bounds.Y + (int)(y / scale));
                if (!map.Chunks.TryGetValue(ChunkCoord.FromTile(tile), out var chunk))
                {
                    continue;
                }

                var index = TileGeometry.LocalIndex(tile);
                var at = pixels.AsSpan(((y * width) + x) * 4, 4);
                foreach (var layer in map.Definition.DrawOrder())
                {
                    Blend(at, chunk.Layer(layer.Id), index, sheets);
                }
            }
        }

        return new MapPicture(width, height, pixels);
    }

    private static void Blend(Span<byte> at, TileLayer layer, int index, SheetColors?[] sheets)
    {
        if (layer.IsEmpty)
        {
            return;
        }

        var tile = layer[index];
        if (tile.AssetIndex >= sheets.Length || sheets[tile.AssetIndex] is not { } colors)
        {
            return;
        }

        var (r, g, b, a) = colors.At(tile.SourceX, tile.SourceY);
        var under = 255 - a;
        at[0] = (byte)(r + (at[0] * under / 255));
        at[1] = (byte)(g + (at[1] * under / 255));
        at[2] = (byte)(b + (at[2] * under / 255));
        at[3] = (byte)(a + (at[3] * under / 255));
    }
}
