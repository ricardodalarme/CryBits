using CryBits.Content.Tests;
using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Assets;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>
/// Texture atlas and font atlas tests over a compiled bundle.
/// </summary>
public sealed class AtlasAndFontTests
{
    /// <summary>Textures are packed with their pivot, frames, and a stable page rectangle.</summary>
    [Fact]
    public void Compile_packs_textures_with_metadata()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();
        var assets = CompilerTestWorkspace.ReadAssets(bytes, result.SchemaHash);

        var sprite = assets.Get(new AssetId(CompilerTestWorkspace.SpriteAssetId));
        Assert.Equal(AssetKind.Animation, sprite.Descriptor.Kind);
        Assert.Equal(64, sprite.Descriptor.Width);
        Assert.Equal(32, sprite.Descriptor.Height);
        Assert.Equal(16, sprite.Descriptor.PivotX);
        Assert.Equal(24, sprite.Descriptor.PivotY);
        Assert.Equal(2, sprite.Descriptor.Frames.Length);
        Assert.Equal(4, sprite.Descriptor.Frames[0].DurationTicks);
        Assert.NotNull(sprite.Rect);
        AssertPageContains(assets, sprite.Descriptor.AtlasPage, sprite.Rect!.Value);

        var icon = assets.Get(new AssetId(CompilerTestWorkspace.IconAssetId));
        Assert.Equal(16, icon.Descriptor.Width);
        Assert.Equal(16, icon.Descriptor.Height);
        Assert.NotNull(icon.Rect);
        AssertPageContains(assets, icon.Descriptor.AtlasPage, icon.Rect!.Value);

        var tileset = assets.Get(new AssetId(CompilerTestWorkspace.TilesetTextureAssetId));
        Assert.Equal(64, tileset.Descriptor.Width);
        Assert.Equal(64, tileset.Descriptor.Height);
        Assert.NotNull(tileset.Rect);
        AssertPageContains(assets, tileset.Descriptor.AtlasPage, tileset.Rect!.Value);
    }

    /// <summary>Atlas rectangles never overlap on a shared page.</summary>
    [Fact]
    public void Compile_packs_textures_without_overlap()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();
        var assets = CompilerTestWorkspace.ReadAssets(bytes, result.SchemaHash);

        var rects = new[]
        {
            assets.Get(new AssetId(CompilerTestWorkspace.SpriteAssetId)),
            assets.Get(new AssetId(CompilerTestWorkspace.IconAssetId)),
            assets.Get(new AssetId(CompilerTestWorkspace.TilesetTextureAssetId)),
        };

        for (var i = 0; i < rects.Length; i++)
        {
            for (var j = i + 1; j < rects.Length; j++)
            {
                var left = rects[i];
                var right = rects[j];
                if (left.Descriptor.AtlasPage != right.Descriptor.AtlasPage)
                {
                    continue;
                }

                Assert.False(
                    left.Rect!.Value.Intersects(right.Rect!.Value),
                    $"'{left.Id.Value:D}' overlaps '{right.Id.Value:D}'.");
            }
        }
    }

    /// <summary>Atlas pages are fixed-size raw RGBA images with a matching hash.</summary>
    [Fact]
    public void Compile_emits_fixed_size_rgba_pages()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();
        var assets = CompilerTestWorkspace.ReadAssets(bytes, result.SchemaHash);

        Assert.NotEmpty(assets.Pages);
        foreach (var page in assets.Pages)
        {
            if (page.Format != AtlasPageFormat.Rgba8888)
            {
                continue;
            }

            Assert.Equal(AssetSectionCodec.TexturePageWidth, page.Width);
            Assert.Equal(AssetSectionCodec.TexturePageHeight, page.Height);
            Assert.Equal(page.Width * page.Height * 4, page.Pixels.Length);
            Assert.Equal(ContentHash.From(page.Pixels.AsSpan()), page.Hash);
        }
    }

    /// <summary>The font atlas covers ASCII and the accented codepoint, at both sizes.</summary>
    [Fact]
    public void Compile_builds_font_glyphs_and_metrics()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();
        var assets = CompilerTestWorkspace.ReadAssets(bytes, result.SchemaHash);

        var font = assets.GetFont(new AssetId(CompilerTestWorkspace.FontAssetId));
        Assert.False(string.IsNullOrEmpty(font.Family));
        Assert.Equal(2, font.Sizes.Length);
        Assert.Equal(16, font.Sizes[0].Size);
        Assert.Equal(24, font.Sizes[1].Size);

        var size = font.Sizes[0];
        Assert.True(size.Ascent > 0);
        Assert.True(size.LineHeight >= size.Ascent);

        var codepoints = size.Glyphs.Select(static glyph => glyph.Codepoint).ToArray();
        Assert.Equal(codepoints.Order(), codepoints);
        Assert.Contains(0x41, codepoints);
        Assert.Contains(0xE9, codepoints);

        var letter = size.Glyphs.First(static glyph => glyph.Codepoint == 0x41);
        Assert.True(letter.Width > 0);
        Assert.True(letter.Height > 0);
        Assert.True(letter.Advance > 0);

        var accented = size.Glyphs.First(static glyph => glyph.Codepoint == 0xE9);
        Assert.True(accented.Width > 0);
        Assert.True(accented.Height > 0);

        var space = size.Glyphs.First(static glyph => glyph.Codepoint == 0x20);
        Assert.Equal(0, space.Width);
        Assert.True(space.Advance > 0, $"space advance={space.Advance} glyphId={space.GlyphId} codepoints={codepoints.Length} first={string.Join(",", size.Glyphs.Take(5).Select(g => g.Codepoint))}");

        var page = assets.Pages.First(candidate => candidate.Index == letter.Page);
        Assert.Equal(AtlasPageFormat.Alpha8, page.Format);
        Assert.Equal(AssetSectionCodec.FontPageWidth, page.Width);
        Assert.Equal(AssetSectionCodec.FontPageHeight, page.Height);
        Assert.Equal(page.Width * page.Height, page.Pixels.Length);
        Assert.True(letter.X >= 0 && letter.Y >= 0);
        Assert.True(letter.X + letter.Width <= page.Width);
        Assert.True(letter.Y + letter.Height <= page.Height);
    }

    /// <summary>Authored text that uses a codepoint the font lacks is a blocking diagnostic.</summary>
    [Fact]
    public void Compile_reports_a_missing_glyph_for_authored_text()
    {
        using var workspace = CompilerTestWorkspace.Create(
            static files => files.Authoring[CompilerTestWorkspace.LocalizationPath] =
                files.Authoring[CompilerTestWorkspace.LocalizationPath]
                    .Replace("\"Café Potion\"", "\"漢 Potion\"", StringComparison.Ordinal));

        var result = workspace.Compile(strict: false);

        Assert.False(result.Success);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == "content.compile.font-missing-glyph"
                && diagnostic.Source!.Contains("U+6F22", StringComparison.Ordinal)
                && diagnostic.Severity == CryBits.Core.Diagnostics.DiagnosticSeverity.Error);
    }

    private static void AssertPageContains(AssetSection assets, int pageIndex, TextureRect rect)
    {
        var page = assets.Pages.First(candidate => candidate.Index == pageIndex);
        Assert.True(rect.X >= 0);
        Assert.True(rect.Y >= 0);
        Assert.True(rect.Width > 0);
        Assert.True(rect.Height > 0);
        Assert.True(rect.X + rect.Width <= page.Width);
        Assert.True(rect.Y + rect.Height <= page.Height);
    }
}
