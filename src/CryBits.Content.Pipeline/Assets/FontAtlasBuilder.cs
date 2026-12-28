using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text;
using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Core.Hashing;
using HarfBuzzSharp;
using SkiaSharp;

namespace CryBits.Content.Pipeline.Assets;

/// <summary>The result of compiling one font asset.</summary>
/// <param name="Descriptor">The font descriptor for the content catalog.</param>
/// <param name="Font">The glyph and kerning metadata.</param>
/// <param name="Pages">The glyph atlas pages, already indexed globally.</param>
internal sealed record FontBuildResult(AssetDescriptor Descriptor, CompiledFont Font, ImmutableArray<AtlasPage> Pages);

/// <summary>
/// Rasterizes a TrueType/OpenType font into deterministic glyph atlases and metrics.
/// </summary>
/// <remarks>
/// <para>
/// Skia maps codepoints to glyph indices and rasterizes glyph outlines; HarfBuzz supplies advances,
/// kerning, and font extents in font units. Both run with fixed settings: no hinting, antialiased
/// edges, no subpixel positioning, and linear metrics. Glyph order is ascending codepoint order, page
/// order follows the packer, and every page is a fixed 512×512 alpha bitmap.
/// </para>
/// <para>
/// The requested glyph set is ASCII, the explicit authoring codepoints and ranges, and every codepoint
/// used by authored localization or UI text. A missing glyph used by authored text is an error because
/// the text would render as a blank box; a missing glyph that was only requested explicitly is a
/// warning.
/// </para>
/// <para>
/// Rasterization is deterministic for one Skia/HarfBuzz build on one machine. A package version bump
/// is a content format event because it may change pixel coverage.
/// </para>
/// </remarks>
internal static class FontAtlasBuilder
{
    /// <summary>The fixed glyph atlas page width in pixels.</summary>
    public const int PageWidth = AssetSectionCodec.FontPageWidth;

    /// <summary>The fixed glyph atlas page height in pixels.</summary>
    public const int PageHeight = AssetSectionCodec.FontPageHeight;

    /// <summary>The inclusive first ASCII codepoint every font covers.</summary>
    public const int AsciiFirst = 0x20;

    /// <summary>The inclusive last ASCII codepoint every font covers.</summary>
    public const int AsciiLast = 0x7E;

    /// <summary>The codepoint count above which kerning is limited to ASCII pairs.</summary>
    private const int FullKerningCodepointLimit = 512;

    /// <summary>Compiles one font asset.</summary>
    /// <param name="request">The asset request.</param>
    /// <param name="textCodepoints">The codepoints used by authored text.</param>
    /// <param name="firstPageIndex">The first atlas page index available to this font.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns>The compiled font, or <see langword="null"/> when the file cannot be used.</returns>
    internal static FontBuildResult? Build(
        AssetRequest request,
        ImmutableArray<int> textCodepoints,
        int firstPageIndex,
        CompileDiagnosticBag diagnostics
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var source = CompileSources.CompiledAsset(request.Id.Value);

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(request.SourcePath);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.MissingAssetFile,
                "The font cannot be read.",
                source,
                "Check that the path is correct and the file is readable."
            );
            return null;
        }

        using var typeface = SKTypeface.FromFile(request.SourcePath, 0);
        if (typeface is null)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.AssetDecode,
                "The font file is not a readable TrueType or OpenType font.",
                source,
                "Replace the file with a valid .ttf or .otf font."
            );
            return null;
        }

        using var blob = Blob.FromFile(request.SourcePath);
        using var face = new Face(blob, 0);
        using var hbFont = new Font(face);
        // OpenType functions expose the font's advances, extents, and legacy kern table.
        hbFont.SetFunctionsOpenType();
        var unitsPerEm = typeface.UnitsPerEm > 0 ? typeface.UnitsPerEm : face.UnitsPerEm;
        if (unitsPerEm <= 0)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.FontInvalid,
                "The font declares no usable units-per-em.",
                source,
                "Use a font whose head table declares a positive unitsPerEm."
            );
            return null;
        }

        hbFont.SetScale(unitsPerEm, unitsPerEm);

        var text = new HashSet<int>(textCodepoints);
        var codepoints = CollectCodepoints(request, text);
        var pages = ImmutableArray.CreateBuilder<AtlasPage>();
        var sizes = ImmutableArray.CreateBuilder<FontSize>(request.FontSizes.Length);
        var pageIndex = firstPageIndex;

        foreach (var size in request.FontSizes)
        {
            using var font = new SKFont(typeface, size)
            {
                Edging = SKFontEdging.Antialias,
                Hinting = SKFontHinting.None,
                Subpixel = false,
                LinearMetrics = true,
            };

            var metrics = BuildSize(request.Id.Value, size, unitsPerEm, hbFont, font, codepoints, text, diagnostics);
            if (metrics is null)
            {
                continue;
            }

            var items = new List<AtlasItem<int>>(metrics.Count);
            for (var i = 0; i < metrics.Count; i++)
            {
                var glyph = metrics[i];
                if (glyph.Width > 0 && glyph.Height > 0)
                {
                    items.Add(new AtlasItem<int>(i, glyph.Width, glyph.Height));
                }
            }

            var placements = AtlasPacker.Pack(items, PageWidth, PageHeight);
            if (placements is null)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.AtlasOverflow,
                    FormattableString.Invariant(
                        $"A glyph at size {size} does not fit inside a {PageWidth}x{PageHeight} atlas page."
                    ),
                    source,
                    "Use a smaller font size."
                );
                continue;
            }

            var pageCount = 0;
            foreach (var placement in placements.Value)
            {
                pageCount = Math.Max(pageCount, placement.Page + 1);
            }

            var buffers = new byte[pageCount][];
            for (var i = 0; i < pageCount; i++)
            {
                buffers[i] = new byte[PageWidth * PageHeight];
            }

            var finalGlyphs = new FontGlyph[metrics.Count];
            for (var i = 0; i < metrics.Count; i++)
            {
                var glyph = metrics[i];
                var page = pageIndex;
                var x = 0;
                var y = 0;
                if (glyph.Width > 0 && glyph.Height > 0)
                {
                    var placement = FindPlacement(placements.Value, i);
                    page = pageIndex + placement.Page;
                    x = placement.X;
                    y = placement.Y;
                    Blit(glyph.Pixels!, glyph.Width, glyph.Height, buffers[placement.Page], x, y);
                }

                finalGlyphs[i] = new FontGlyph(
                    glyph.Codepoint,
                    glyph.GlyphId,
                    page,
                    x,
                    y,
                    glyph.Width,
                    glyph.Height,
                    glyph.Advance,
                    glyph.BearingX,
                    glyph.BearingY
                );
            }

            for (var i = 0; i < pageCount; i++)
            {
                var pixels = ImmutableArray.Create(buffers[i]);
                pages.Add(
                    new AtlasPage(
                        pageIndex + i,
                        PageWidth,
                        PageHeight,
                        AtlasPageFormat.Alpha8,
                        ContentHash.From(pixels.AsSpan()),
                        pixels
                    )
                );
            }

            pageIndex += pageCount;

            var extents = hbFont.GetFontExtentsForDirection(Direction.LeftToRight);
            var ascent = ScaleToPixels(extents.Ascender, size, unitsPerEm);
            var descent = ScaleToPixels(-extents.Descender, size, unitsPerEm);
            var lineGap = ScaleToPixels(extents.LineGap, size, unitsPerEm);
            if (ascent <= 0 && descent <= 0)
            {
                ascent = ScaleToPixels(unitsPerEm, size, unitsPerEm);
            }

            sizes.Add(
                new FontSize(
                    size,
                    unitsPerEm,
                    ascent,
                    descent,
                    ascent + descent + lineGap,
                    ImmutableArray.Create(finalGlyphs),
                    BuildKerning(hbFont, font, face, codepoints, size, unitsPerEm)
                )
            );
        }

        var descriptor = new AssetDescriptor(
            request.Id,
            AssetKind.Font,
            ContentHash.From(bytes),
            0,
            0,
            request.PivotX,
            request.PivotY,
            firstPageIndex
        );

        return new FontBuildResult(
            descriptor,
            new CompiledFont(request.Id, typeface.FamilyName ?? "unknown", sizes.ToImmutable()),
            pages.ToImmutable()
        );
    }

    private static List<int> CollectCodepoints(AssetRequest request, HashSet<int> text)
    {
        var codepoints = new HashSet<int>();
        for (var codepoint = AsciiFirst; codepoint <= AsciiLast; codepoint++)
        {
            codepoints.Add(codepoint);
        }

        foreach (var codepoint in request.FontCodepoints)
        {
            codepoints.Add(codepoint);
        }

        foreach (var codepoint in text)
        {
            codepoints.Add(codepoint);
        }

        var ordered = new List<int>(codepoints.Count);
        foreach (var codepoint in codepoints)
        {
            if (Rune.IsValid(codepoint))
            {
                ordered.Add(codepoint);
            }
        }

        ordered.Sort();
        return ordered;
    }

    private static List<GlyphBitmap>? BuildSize(
        Guid fontId,
        int size,
        int unitsPerEm,
        Font hbFont,
        SKFont font,
        List<int> codepoints,
        HashSet<int> text,
        CompileDiagnosticBag diagnostics
    )
    {
        var glyphs = new List<GlyphBitmap>(codepoints.Count);
        foreach (var codepoint in codepoints)
        {
            var glyphId = font.GetGlyph(codepoint);
            if (glyphId == 0)
            {
                var glyphSource = CompileSources.Glyph(fontId, codepoint);
                if (text.Contains(codepoint))
                {
                    diagnostics.Error(
                        CompileDiagnosticCodes.MissingGlyph,
                        FormattableString.Invariant(
                            $"The font has no glyph for the authored text codepoint {GlyphText(codepoint)}."
                        ),
                        glyphSource,
                        "Use a font that covers the codepoint or change the localized text."
                    );
                }
                else
                {
                    diagnostics.Warning(
                        CompileDiagnosticCodes.MissingGlyph,
                        FormattableString.Invariant(
                            $"The font has no glyph for the requested codepoint {GlyphText(codepoint)}."
                        ),
                        glyphSource,
                        "Remove the codepoint from the font request or use a font that covers it."
                    );
                }

                continue;
            }

            var advanceUnits = hbFont.GetHorizontalGlyphAdvance(glyphId);
            var advance = ScaleToPixels(advanceUnits, size, unitsPerEm);

            using var path = font.GetGlyphPath(glyphId);
            if (path is null || path.IsEmpty)
            {
                glyphs.Add(new GlyphBitmap(codepoint, glyphId, advance, 0, 0, 0, 0, null));
                continue;
            }

            var bounds = path.Bounds;
            var left = (int)MathF.Floor(bounds.Left);
            var top = (int)MathF.Floor(bounds.Top);
            var right = (int)MathF.Ceiling(bounds.Right);
            var bottom = (int)MathF.Ceiling(bounds.Bottom);
            var width = right - left;
            var height = bottom - top;
            if (width <= 0 || height <= 0)
            {
                glyphs.Add(new GlyphBitmap(codepoint, glyphId, advance, 0, 0, 0, 0, null));
                continue;
            }

            using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Alpha8, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.Transparent);
                canvas.Translate(-left, -top);
                using var paint = new SKPaint
                {
                    IsAntialias = true,
                    Style = SKPaintStyle.Fill,
                    Color = SKColors.White,
                };
                canvas.DrawPath(path, paint);
            }

            var pixels = new byte[width * height];
            var span = bitmap.GetPixelSpan();
            var rowBytes = bitmap.RowBytes;
            for (var y = 0; y < height; y++)
            {
                span.Slice(y * rowBytes, width).CopyTo(pixels.AsSpan(y * width, width));
            }

            glyphs.Add(new GlyphBitmap(codepoint, glyphId, advance, width, height, left, -top, pixels));
        }

        return glyphs;
    }

    private static ImmutableArray<FontKerning> BuildKerning(
        Font hbFont,
        SKFont font,
        Face face,
        List<int> codepoints,
        int size,
        int unitsPerEm
    )
    {
        var pairs = new List<FontKerning>();
        var legacyKerning = ReadLegacyKerning(face);
        var limited = codepoints.Count > FullKerningCodepointLimit;
        foreach (var left in codepoints)
        {
            if (limited && left > AsciiLast)
            {
                continue;
            }

            var leftGlyph = font.GetGlyph(left);
            if (leftGlyph == 0)
            {
                continue;
            }

            foreach (var right in codepoints)
            {
                if (limited && right > AsciiLast)
                {
                    continue;
                }

                var rightGlyph = font.GetGlyph(right);
                if (rightGlyph == 0)
                {
                    continue;
                }

                // HarfBuzz reports OpenType feature kerning; the legacy kern table is read directly
                // because not every font build exposes it through the font functions.
                var adjustmentUnits = hbFont.GetHorizontalGlyphKerning(leftGlyph, rightGlyph);
                if (legacyKerning.TryGetValue((leftGlyph, rightGlyph), out var legacyValue))
                {
                    adjustmentUnits += legacyValue;
                }

                var adjustment = ScaleToPixels(adjustmentUnits, size, unitsPerEm);
                if (adjustment != 0)
                {
                    pairs.Add(new FontKerning(left, right, adjustment));
                }
            }
        }

        return [.. pairs];
    }

    /// <summary>Reads the legacy horizontal <c>kern</c> table (version 0, format 0 subtables).</summary>
    /// <param name="face">The HarfBuzz face.</param>
    /// <returns>The glyph-pair adjustments in font units.</returns>
    private static Dictionary<(ushort Left, ushort Right), int> ReadLegacyKerning(Face face)
    {
        var pairs = new Dictionary<(ushort Left, ushort Right), int>();
        using var blob = face.ReferenceTable(new Tag('k', 'e', 'r', 'n'));
        var data = blob.AsSpan();
        if (data.Length < 4 || BinaryPrimitives.ReadUInt16BigEndian(data) != 0)
        {
            return pairs;
        }

        var tableCount = BinaryPrimitives.ReadUInt16BigEndian(data[2..]);
        var offset = 4;
        for (var table = 0; table < tableCount; table++)
        {
            if (offset + 6 > data.Length)
            {
                break;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 2)..]);
            var coverage = BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 4)..]);
            var format = (coverage >> 8) & 0xFF;
            var subtable = offset + 6;
            if (format == 0 && (coverage & 1) != 0 && subtable + 8 <= data.Length)
            {
                var pairCount = BinaryPrimitives.ReadUInt16BigEndian(data[subtable..]);
                var pairOffset = subtable + 8;
                for (var i = 0; i < pairCount; i++)
                {
                    if (pairOffset + 6 > data.Length)
                    {
                        break;
                    }

                    var left = BinaryPrimitives.ReadUInt16BigEndian(data[pairOffset..]);
                    var right = BinaryPrimitives.ReadUInt16BigEndian(data[(pairOffset + 2)..]);
                    var value = BinaryPrimitives.ReadInt16BigEndian(data[(pairOffset + 4)..]);
                    pairs[(left, right)] = value;
                    pairOffset += 6;
                }
            }

            if (length == 0)
            {
                break;
            }

            offset += length;
        }

        return pairs;
    }

    private static int ScaleToPixels(int fontUnits, int size, int unitsPerEm)
    {
        var scaled = (long)fontUnits * size;
        var half = unitsPerEm / 2;
        var rounded = scaled >= 0 ? (scaled + half) / unitsPerEm : -((-scaled + half) / unitsPerEm);
        return checked((int)rounded);
    }

    private static AtlasPlacement<int> FindPlacement(ImmutableArray<AtlasPlacement<int>> placements, int key)
    {
        foreach (var placement in placements)
        {
            if (placement.Key == key)
            {
                return placement;
            }
        }

        throw new InvalidOperationException(
            FormattableString.Invariant($"No atlas placement exists for glyph index {key}.")
        );
    }

    private static void Blit(byte[] source, int width, int height, byte[] destination, int x, int y)
    {
        for (var row = 0; row < height; row++)
        {
            source.AsSpan(row * width, width).CopyTo(destination.AsSpan(((y + row) * PageWidth) + x, width));
        }
    }

    private static string GlyphText(int codepoint) => FormattableString.Invariant($"U+{codepoint:X4}");

    private sealed record GlyphBitmap(
        int Codepoint,
        int GlyphId,
        int Advance,
        int Width,
        int Height,
        int BearingX,
        int BearingY,
        byte[]? Pixels
    );
}
