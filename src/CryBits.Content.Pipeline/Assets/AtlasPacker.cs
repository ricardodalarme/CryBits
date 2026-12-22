using CryBits.Content.Assets;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Assets;

/// <summary>One item offered to the atlas packer.</summary>
/// <param name="Key">The caller's item key, used to map placements back.</param>
/// <param name="Width">The item width in pixels.</param>
/// <param name="Height">The item height in pixels.</param>
internal readonly record struct AtlasItem<T>(T Key, int Width, int Height);

/// <summary>One packed placement.</summary>
/// <param name="Key">The caller's item key.</param>
/// <param name="Page">The zero-based page index.</param>
/// <param name="X">The left pixel coordinate.</param>
/// <param name="Y">The top pixel coordinate.</param>
/// <param name="Width">The placed width.</param>
/// <param name="Height">The placed height.</param>
internal readonly record struct AtlasPlacement<T>(T Key, int Page, int X, int Y, int Width, int Height);

/// <summary>
/// Packs rectangles into fixed-size atlas pages with a deterministic shelf algorithm.
/// </summary>
/// <remarks>
/// <para>
/// Items are placed in the order the caller supplies — the caller sorts by stable identity — into
/// shelves that fill left to right and top to bottom. There is no padding, no random jitter, and no
/// hash-order iteration, so the layout is a pure function of the sorted item list. Placements never
/// overlap: a shelf advances the cursor by the placed width and the next shelf starts below the
/// tallest item of the previous shelf.
/// </para>
/// <para>
/// Every page has the fixed page size, even when it is only partially filled, so page dimensions never
/// depend on the item set.
/// </para>
/// </remarks>
internal static class AtlasPacker
{
    /// <summary>Packs items into pages.</summary>
    /// <typeparam name="T">The item key type.</typeparam>
    /// <param name="items">The items in stable order.</param>
    /// <param name="pageWidth">The fixed page width.</param>
    /// <param name="pageHeight">The fixed page height.</param>
    /// <returns>
    /// The placements in input order, or <see langword="null"/> when one item is larger than a page.
    /// </returns>
    internal static ImmutableArray<AtlasPlacement<T>>? Pack<T>(
        IReadOnlyList<AtlasItem<T>> items,
        int pageWidth,
        int pageHeight)
    {
        ArgumentNullException.ThrowIfNull(items);

        var placements = ImmutableArray.CreateBuilder<AtlasPlacement<T>>(items.Count);
        var page = 0;
        var x = 0;
        var y = 0;
        var rowHeight = 0;

        foreach (var item in items)
        {
            if (item.Width <= 0 || item.Height <= 0 || item.Width > pageWidth || item.Height > pageHeight)
            {
                return null;
            }

            if (x + item.Width > pageWidth)
            {
                x = 0;
                y += rowHeight;
                rowHeight = 0;
            }

            if (y + item.Height > pageHeight)
            {
                page++;
                x = 0;
                y = 0;
                rowHeight = 0;
            }

            placements.Add(new AtlasPlacement<T>(item.Key, page, x, y, item.Width, item.Height));
            x += item.Width;
            rowHeight = Math.Max(rowHeight, item.Height);
        }

        return placements.ToImmutable();
    }
}
