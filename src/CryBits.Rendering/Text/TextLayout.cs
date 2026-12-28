using System.Collections.Immutable;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Text;

/// <summary>
/// Expands a <see cref="DrawText"/> command into glyph sprites, identically for every backend.
/// </summary>
/// <remarks>
/// <para>
/// Laying text out in the shared project is what makes the backends agree. A glyph is an ordinary
/// sprite drawn from a baked atlas page, so a backend needs no text shaper, no font file, and no
/// platform metric: it resolves the page asset like any other sprite.
/// </para>
/// <para>
/// The anchor is the top-left of the first line, rounded to a whole pixel. <see cref="TextAlign"/>
/// shifts each line horizontally around the anchor. A newline advances by
/// <see cref="FontAtlas.LineHeight"/> without drawing anything.
/// </para>
/// <para>
/// Glyph metrics are in draw-list units, one per font pixel. World-space text therefore needs a font
/// atlas baked at the render scale, or a screen-space pass with an identity camera; the backends do not
/// guess a world scale for text.
/// </para>
/// </remarks>
public static class TextLayout
{
    /// <summary>Lays out a text run as glyph sprites.</summary>
    /// <param name="atlas">The atlas that supplies the glyphs.</param>
    /// <param name="text">The text to lay out.</param>
    /// <param name="position">The anchor position, in draw-list space.</param>
    /// <param name="color">The glyph color.</param>
    /// <param name="layer">The render layer of every glyph.</param>
    /// <param name="ySort">The Y sort value of every glyph.</param>
    /// <param name="align">How each line is aligned around the anchor.</param>
    /// <returns>The glyph sprites in draw order.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="atlas"/> or <paramref name="text"/> is <see langword="null"/>.
    /// </exception>
    public static ImmutableArray<DrawSprite> Layout(
        FontAtlas atlas,
        string text,
        PointF position,
        Rgba color,
        int layer,
        int ySort,
        TextAlign align
    )
    {
        ArgumentNullException.ThrowIfNull(atlas);
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length == 0)
        {
            return [];
        }

        var builder = ImmutableArray.CreateBuilder<DrawSprite>();
        var anchorX = (int)MathF.Round(position.X);
        var penY = (int)MathF.Round(position.Y);

        var lineStart = 0;
        while (lineStart <= text.Length)
        {
            var lineEnd = text.IndexOf('\n', lineStart, StringComparison.Ordinal);
            if (lineEnd < 0)
            {
                lineEnd = text.Length;
            }

            LayoutLine(
                atlas,
                text.AsSpan(lineStart, lineEnd - lineStart),
                anchorX,
                penY,
                color,
                layer,
                ySort,
                align,
                builder
            );
            penY += atlas.LineHeight;

            if (lineEnd == text.Length)
            {
                break;
            }

            lineStart = lineEnd + 1;
        }

        return builder.ToImmutable();
    }

    /// <summary>Lays out one line at a fixed baseline row.</summary>
    /// <param name="atlas">The atlas that supplies the glyphs.</param>
    /// <param name="line">The line to lay out.</param>
    /// <param name="anchorX">The anchor X in pixels.</param>
    /// <param name="penY">The line top in pixels.</param>
    /// <param name="color">The glyph color.</param>
    /// <param name="layer">The render layer of every glyph.</param>
    /// <param name="ySort">The Y sort value of every glyph.</param>
    /// <param name="align">How the line is aligned around the anchor.</param>
    /// <param name="builder">The destination buffer.</param>
    private static void LayoutLine(
        FontAtlas atlas,
        ReadOnlySpan<char> line,
        int anchorX,
        int penY,
        Rgba color,
        int layer,
        int ySort,
        TextAlign align,
        ImmutableArray<DrawSprite>.Builder builder
    )
    {
        var width = MeasureSpan(atlas, line);
        var penX = align switch
        {
            TextAlign.Center => anchorX - (width / 2),
            TextAlign.Right => anchorX - width,
            _ => anchorX,
        };

        var previous = -1;
        foreach (var rune in line.EnumerateRunes())
        {
            if (!atlas.TryGetGlyph(rune.Value, out var glyph))
            {
                continue;
            }

            if (previous >= 0)
            {
                penX += atlas.GetKerning(previous, rune.Value);
            }

            if (!glyph.Source.IsEmpty)
            {
                var page = glyph.Page.IsEmpty ? atlas.Font : glyph.Page;
                builder.Add(
                    new DrawSprite(
                        page,
                        new RectF(penX + glyph.OffsetX, penY + glyph.OffsetY, glyph.Source.Width, glyph.Source.Height),
                        glyph.Source,
                        layer,
                        ySort,
                        color,
                        SpriteFlip.None
                    )
                );
            }

            penX += glyph.Advance;
            previous = rune.Value;
        }
    }

    /// <summary>Measures one line without allocating a string.</summary>
    /// <param name="atlas">The atlas that supplies the glyphs.</param>
    /// <param name="line">The line to measure.</param>
    /// <returns>The width in whole pixels.</returns>
    private static int MeasureSpan(FontAtlas atlas, ReadOnlySpan<char> line)
    {
        var width = 0;
        var previous = -1;
        foreach (var rune in line.EnumerateRunes())
        {
            if (!atlas.TryGetGlyph(rune.Value, out var glyph))
            {
                continue;
            }

            if (previous >= 0)
            {
                width += atlas.GetKerning(previous, rune.Value);
            }

            width += glyph.Advance;
            previous = rune.Value;
        }

        return width;
    }
}
