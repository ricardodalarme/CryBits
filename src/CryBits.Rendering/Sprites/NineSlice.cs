using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;
using System.Collections.Immutable;

namespace CryBits.Rendering.Sprites;

/// <summary>
/// Expands a nine-slice sprite into nine ordinary sprites, identically for every backend.
/// </summary>
/// <remarks>
/// <para>
/// Nine-slice is a layout operation, not a device feature, so the shared project performs it once and
/// both backends draw the result with their normal sprite path. The caller supplies the source size
/// because the draw command identifies the asset by identity while only a backend's upload knows the
/// pixel dimensions.
/// </para>
/// <para>
/// Borders are clamped to the source and to each other, so a destination smaller than its borders
/// still produces a valid, non-overlapping layout with collapsed center or edge slices instead of
/// negative rectangles.
/// </para>
/// </remarks>
public static class NineSlice
{
    /// <summary>Expands a nine-slice sprite.</summary>
    /// <param name="asset">The asset to draw.</param>
    /// <param name="destination">The stretched destination, in draw-list units.</param>
    /// <param name="border">The fixed border widths, in draw-list units.</param>
    /// <param name="tint">The color multiplied into the asset.</param>
    /// <param name="layer">The render layer of every slice.</param>
    /// <param name="ySort">The Y sort value of every slice.</param>
    /// <param name="sourceWidth">The asset width in pixels.</param>
    /// <param name="sourceHeight">The asset height in pixels.</param>
    /// <returns>The slices in draw order; empty slices are omitted.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A source dimension is not positive.</exception>
    public static ImmutableArray<DrawSprite> Expand(
        AssetId asset,
        RectF destination,
        Thickness border,
        Rgba tint,
        int layer,
        int ySort,
        int sourceWidth,
        int sourceHeight)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceHeight);

        if (destination.IsEmpty)
        {
            return [];
        }

        float left = Math.Clamp(border.Left, 0f, MathF.Min(destination.Width, sourceWidth));
        float top = Math.Clamp(border.Top, 0f, MathF.Min(destination.Height, sourceHeight));
        float right = Math.Clamp(border.Right, 0f, MathF.Max(0f, destination.Width - left));
        float bottom = Math.Clamp(border.Bottom, 0f, MathF.Max(0f, destination.Height - top));

        float sourceLeft = Math.Clamp(border.Left, 0f, sourceWidth);
        float sourceTop = Math.Clamp(border.Top, 0f, sourceHeight);
        float sourceRight = Math.Clamp(border.Right, 0f, sourceWidth - sourceLeft);
        float sourceBottom = Math.Clamp(border.Bottom, 0f, sourceHeight - sourceTop);

        float centerWidth = MathF.Max(0f, destination.Width - left - right);
        float centerHeight = MathF.Max(0f, destination.Height - top - bottom);
        float sourceCenterWidth = MathF.Max(0f, sourceWidth - sourceLeft - sourceRight);
        float sourceCenterHeight = MathF.Max(0f, sourceHeight - sourceTop - sourceBottom);

        float[] columns = [0f, left, left + centerWidth];
        float[] columnWidths = [left, centerWidth, right];
        float[] sourceColumns = [0f, sourceLeft, sourceLeft + sourceCenterWidth];
        float[] sourceColumnWidths = [sourceLeft, sourceCenterWidth, sourceRight];

        float[] rows = [0f, top, top + centerHeight];
        float[] rowHeights = [top, centerHeight, bottom];
        float[] sourceRows = [0f, sourceTop, sourceTop + sourceCenterHeight];
        float[] sourceRowHeights = [sourceTop, sourceCenterHeight, sourceBottom];

        var builder = ImmutableArray.CreateBuilder<DrawSprite>(9);
        for (var row = 0; row < 3; row++)
        {
            if (rowHeights[row] <= 0f || sourceRowHeights[row] <= 0f)
            {
                continue;
            }

            for (var column = 0; column < 3; column++)
            {
                if (columnWidths[column] <= 0f || sourceColumnWidths[column] <= 0f)
                {
                    continue;
                }

                builder.Add(new DrawSprite(
                    asset,
                    new RectF(
                        destination.X + columns[column],
                        destination.Y + rows[row],
                        columnWidths[column],
                        rowHeights[row]),
                    new RectF(
                        sourceColumns[column],
                        sourceRows[row],
                        sourceColumnWidths[column],
                        sourceRowHeights[row]),
                    layer,
                    ySort,
                    tint,
                    SpriteFlip.None));
            }
        }

        return builder.ToImmutable();
    }
}
