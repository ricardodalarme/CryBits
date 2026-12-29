using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Text;

/// <summary>
/// One glyph inside a baked font atlas.
/// </summary>
/// <remarks>
/// The offsets are relative to the top-left pen position of the line, already resolved against the
/// font's ascent and bearing. A renderer therefore never has to interpret font metrics to place a
/// glyph: it draws <see cref="Source"/> at <c>(pen + Offset)</c> and advances by
/// <see cref="Advance"/>.
/// </remarks>
/// <param name="Codepoint">The Unicode codepoint the glyph draws.</param>
/// <param name="Page">The atlas page asset, or <see cref="AssetId.Empty"/> to use the font asset.</param>
/// <param name="Source">The glyph rectangle inside the page, in pixels.</param>
/// <param name="OffsetX">The horizontal offset from the pen to the glyph's left edge, in pixels.</param>
/// <param name="OffsetY">The vertical offset from the line top to the glyph's top edge, in pixels.</param>
/// <param name="Advance">The horizontal advance in pixels.</param>
public readonly record struct RenderFontGlyph(
    int Codepoint,
    AssetId Page,
    RectF Source,
    int OffsetX,
    int OffsetY,
    int Advance
);

/// <summary>
/// A kerning adjustment applied between two adjacent codepoints.
/// </summary>
/// <param name="Left">The left codepoint.</param>
/// <param name="Right">The right codepoint.</param>
/// <param name="Adjustment">The signed advance adjustment in pixels.</param>
public readonly record struct RenderFontKerning(int Left, int Right, int Adjustment);
