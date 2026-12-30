using CryBits.Rendering.Assets;

namespace CryBits.Editor.Panels.Maps.Thumbnails;

/// <summary>The average colour of every tile of one tileset picture: four bytes a tile.</summary>
public sealed class SheetColors
{
    private readonly byte[] _colors;
    private readonly int _columns;
    private readonly int _tileSize;

    /// <summary>Averages a straight-alpha RGBA picture.</summary>
    public SheetColors(AssetImage image, int tileSize)
    {
        _tileSize = tileSize;
        _columns = image.Width / tileSize;
        var rows = image.Height / tileSize;
        _colors = new byte[_columns * rows * 4];
        var source = image.Pixels.Span;
        Span<long> sum = stackalloc long[4];
        for (var tile = 0; tile < _columns * rows; tile++)
        {
            sum.Clear();
            var left = tile % _columns * tileSize;
            var top = tile / _columns * tileSize;
            for (var y = top; y < top + tileSize; y++)
            {
                for (var x = left; x < left + tileSize; x++)
                {
                    var at = ((y * image.Width) + x) * 4;
                    var alpha = source[at + 3];
                    sum[0] += source[at] * alpha / 255;
                    sum[1] += source[at + 1] * alpha / 255;
                    sum[2] += source[at + 2] * alpha / 255;
                    sum[3] += alpha;
                }
            }

            for (var channel = 0; channel < 4; channel++)
            {
                _colors[(tile * 4) + channel] = (byte)(sum[channel] / (tileSize * tileSize));
            }
        }
    }

    /// <summary>The premultiplied colour of the tile at a pixel of the picture; transparent outside it.</summary>
    public (byte R, byte G, byte B, byte A) At(int sourceX, int sourceY)
    {
        var column = sourceX / _tileSize;
        var at = ((sourceY / _tileSize * _columns) + column) * 4;
        return column < _columns && at < _colors.Length
            ? (_colors[at], _colors[at + 1], _colors[at + 2], _colors[at + 3])
            : default;
    }
}
