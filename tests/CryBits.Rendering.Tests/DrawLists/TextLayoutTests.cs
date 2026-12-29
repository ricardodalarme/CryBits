using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Text;

namespace CryBits.Rendering.Tests.DrawLists;

/// <summary>Glyph layout, alignment, kerning, and newline handling.</summary>
public sealed class TextLayoutTests
{
    private static readonly AssetId FontId = new(new Guid(7, 0, 0, new byte[8]));
    private static readonly AssetId PageId = new(new Guid(8, 0, 0, new byte[8]));

    [Fact]
    public void Layout_PlacesGlyphsAtPenAndOffsets()
    {
        var atlas = Atlas(('A', 0, 0, 10), ('B', 2, 1, 12));

        var glyphs = TextLayout.Layout(atlas, "AB", new PointF(100, 50), Rgba.White, 4, 9, TextAlign.Left);

        Assert.Equal(2, glyphs.Length);
        Assert.Equal(new RectF(100, 50, 8, 8), glyphs[0].Destination);
        Assert.Equal(new RectF(112, 51, 8, 8), glyphs[1].Destination);
        Assert.Equal(4, glyphs[0].Layer);
        Assert.Equal(9, glyphs[0].YSort);
        Assert.Equal(PageId, glyphs[0].Asset);
    }

    [Fact]
    public void Layout_CenterAndRightAlignAroundTheAnchor()
    {
        var atlas = Atlas(('A', 0, 0, 10), ('B', 0, 0, 10));

        var centered = TextLayout.Layout(atlas, "AB", new PointF(100, 0), Rgba.White, 0, 0, TextAlign.Center);
        var right = TextLayout.Layout(atlas, "AB", new PointF(100, 0), Rgba.White, 0, 0, TextAlign.Right);

        Assert.Equal(90f, centered[0].Destination.X);
        Assert.Equal(80f, right[0].Destination.X);
    }

    [Fact]
    public void Layout_AppliesKerningToTheNextGlyph()
    {
        FontAtlas atlas = new(
            FontId,
            lineHeight: 16,
            ascent: 12,
            descent: 4,
            [Glyph('A', 0, 0, 10), Glyph('B', 0, 0, 10)],
            [new RenderFontKerning('A', 'B', -2)]
        );

        var glyphs = TextLayout.Layout(atlas, "AB", new PointF(0, 0), Rgba.White, 0, 0, TextAlign.Left);

        Assert.Equal(8f, glyphs[1].Destination.X);
        Assert.Equal(18, atlas.Measure("AB"));
    }

    [Fact]
    public void Layout_AdvancesByLineHeightForEachNewline()
    {
        var atlas = Atlas(('A', 0, 0, 10));

        var glyphs = TextLayout.Layout(atlas, "A\nA", new PointF(0, 0), Rgba.White, 0, 0, TextAlign.Left);

        Assert.Equal(2, glyphs.Length);
        Assert.Equal(0f, glyphs[0].Destination.Y);
        Assert.Equal(16f, glyphs[1].Destination.Y);
    }

    [Fact]
    public void Layout_FallsBackToQuestionMarkForUnknownCodepoints()
    {
        var atlas = Atlas(('?', 0, 0, 6));

        var glyphs = TextLayout.Layout(atlas, "z", new PointF(0, 0), Rgba.White, 0, 0, TextAlign.Left);

        Assert.Single(glyphs);
        Assert.Equal(6, atlas.Measure("z"));
        Assert.Equal(8f, glyphs[0].Destination.Width);
    }

    [Fact]
    public void Layout_SkipsUnknownCodepointsWhenThereIsNoFallback()
    {
        var atlas = Atlas(('A', 0, 0, 10));

        var glyphs = TextLayout.Layout(atlas, "AzA", PointF.Zero, Rgba.White, 0, 0, TextAlign.Left);

        Assert.Equal(2, glyphs.Length);
        Assert.Equal(0f, glyphs[0].Destination.X);
        Assert.Equal(10f, glyphs[1].Destination.X);
    }

    [Fact]
    public void Layout_EmptyTextProducesNoGlyphs()
    {
        Assert.Empty(
            TextLayout.Layout(Atlas(('A', 0, 0, 10)), string.Empty, PointF.Zero, Rgba.White, 0, 0, TextAlign.Left)
        );
    }

    [Fact]
    public void Atlas_RejectsDuplicateCodepoints()
    {
        Assert.Throws<ArgumentException>(() => Atlas(('A', 0, 0, 10), ('A', 0, 0, 12)));
    }

    private static FontAtlas Atlas(params (char Codepoint, int OffsetX, int OffsetY, int Advance)[] glyphs) =>
        new(
            FontId,
            16,
            12,
            4,
            glyphs.Select(glyph => Glyph(glyph.Codepoint, glyph.OffsetX, glyph.OffsetY, glyph.Advance))
        );

    private static RenderFontGlyph Glyph(char codepoint, int offsetX, int offsetY, int advance) =>
        new(codepoint, PageId, new RectF(0, 0, 8, 8), offsetX, offsetY, advance);
}
