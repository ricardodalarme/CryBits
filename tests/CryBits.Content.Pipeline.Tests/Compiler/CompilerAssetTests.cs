using CryBits.Content.Tests;
using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Assets;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>Additional asset pipeline coverage: JPEG, multi-page atlases, fonts, and kerning.</summary>
public sealed class CompilerAssetTests
{
    private static readonly Guid JpegAssetId = Guid.Parse("66666666-0000-0000-0000-0000000000c1");
    private static readonly Guid SecondFontAssetId = Guid.Parse("66666666-0000-0000-0000-0000000000c2");
    private static readonly Guid SpillFontAssetId = Guid.Parse("66666666-0000-0000-0000-0000000000c3");
    private static readonly Guid LargeTextureAId = Guid.Parse("66666666-0000-0000-0000-0000000000c4");
    private static readonly Guid LargeTextureBId = Guid.Parse("66666666-0000-0000-0000-0000000000c5");

    /// <summary>A JPEG texture is decoded like a PNG texture.</summary>
    [Fact]
    public void Compile_decodes_a_jpeg_texture()
    {
        using var workspace = CompilerTestWorkspace.Create(
            static files =>
            {
                files.Assets["textures/photo.jpg"] = WorkspaceFiles.JpegTexture(24, 18, 30, 90, 150);
                AppendAsset(
                    files,
                    $$"""
                    {
                      "id": "{{JpegAssetId}}",
                      "kind": "texture",
                      "path": "textures/photo.jpg"
                    }
                    """);
            });

        var (bytes, result) = workspace.CompileToBytes();
        var assets = CompilerTestWorkspace.ReadAssets(bytes, result.SchemaHash);
        var photo = assets.Get(new AssetId(JpegAssetId));

        Assert.Equal(24, photo.Descriptor.Width);
        Assert.Equal(18, photo.Descriptor.Height);
        Assert.NotNull(photo.Rect);
    }

    /// <summary>Textures that do not fit on one shelf open additional fixed-size pages.</summary>
    [Fact]
    public void Compile_packs_a_multi_page_texture_atlas()
    {
        using var workspace = CompilerTestWorkspace.Create(
            static files =>
            {
                files.Assets["textures/large.png"] = WorkspaceFiles.Texture(640, 640, 10, 20, 30);
                AppendAsset(
                    files,
                    $$"""
                    {
                      "id": "{{LargeTextureAId}}",
                      "kind": "texture",
                      "path": "textures/large.png"
                    }
                    """);
                AppendAsset(
                    files,
                    $$"""
                    {
                      "id": "{{LargeTextureBId}}",
                      "kind": "texture",
                      "path": "textures/large.png"
                    }
                    """);
            });

        var (bytes, result) = workspace.CompileToBytes();
        var assets = CompilerTestWorkspace.ReadAssets(bytes, result.SchemaHash);

        var first = assets.Get(new AssetId(LargeTextureAId));
        var second = assets.Get(new AssetId(LargeTextureBId));
        Assert.NotEqual(first.Descriptor.AtlasPage, second.Descriptor.AtlasPage);
        Assert.True(assets.Pages.Length >= 2);
        foreach (var page in assets.Pages)
        {
            if (page.Format == AtlasPageFormat.Rgba8888)
            {
                Assert.Equal(AssetSectionCodec.TexturePageWidth, page.Width);
                Assert.Equal(AssetSectionCodec.TexturePageHeight, page.Height);
            }
        }
    }

    /// <summary>Two font assets compile into two independent font records.</summary>
    [Fact]
    public void Compile_builds_two_fonts()
    {
        using var workspace = CompilerTestWorkspace.Create(
            static files =>
            {
                files.Assets["fonts/alt.ttf"] = MinimalFontBuilder.Create();
                AppendAsset(
                    files,
                    $$"""
                    {
                      "id": "{{SecondFontAssetId}}",
                      "kind": "font",
                      "path": "fonts/alt.ttf",
                      "font": { "sizes": [32] }
                    }
                    """);
            });

        var (bytes, result) = workspace.CompileToBytes();
        var assets = CompilerTestWorkspace.ReadAssets(bytes, result.SchemaHash);

        Assert.Equal(2, assets.Fonts.Length);
        Assert.Equal(32, assets.GetFont(new AssetId(SecondFontAssetId)).Sizes[0].Size);
    }

    /// <summary>A font whose glyphs do not fit one page spills onto additional pages.</summary>
    [Fact]
    public void Compile_spills_a_font_atlas_onto_multiple_pages()
    {
        using var workspace = CompilerTestWorkspace.Create(
            static files =>
            {
                files.Assets["fonts/large.ttf"] = MinimalFontBuilder.Create();
                AppendAsset(
                    files,
                    $$"""
                    {
                      "id": "{{SpillFontAssetId}}",
                      "kind": "font",
                      "path": "fonts/large.ttf",
                      "font": { "sizes": [300] }
                    }
                    """);
            });

        var (bytes, result) = workspace.CompileToBytes();
        var assets = CompilerTestWorkspace.ReadAssets(bytes, result.SchemaHash);
        var font = assets.GetFont(new AssetId(SpillFontAssetId));
        var pages = font.Sizes[0].Glyphs
            .Where(static glyph => glyph.Width > 0 && glyph.Height > 0)
            .Select(static glyph => glyph.Page)
            .Distinct()
            .ToArray();

        Assert.True(pages.Length > 1, $"The font uses {pages.Length} page(s).");
        foreach (var page in pages)
        {
            Assert.Contains(assets.Pages, candidate => candidate.Index == page && candidate.Format == AtlasPageFormat.Alpha8);
        }
    }

    /// <summary>The fixture font carries real kerning pairs into the compiled metrics.</summary>
    [Fact]
    public void Compile_emits_non_empty_kerning_pairs()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();
        var assets = CompilerTestWorkspace.ReadAssets(bytes, result.SchemaHash);
        var font = assets.GetFont(new AssetId(CompilerTestWorkspace.FontAssetId));

        Assert.All(font.Sizes, static size => Assert.NotEmpty(size.Kerning));
        Assert.Contains(
            font.Sizes[0].Kerning,
            static pair => pair.LeftCodepoint == 0x41
                && pair.RightCodepoint == 0x56
                && pair.Adjustment != 0);
    }

    /// <summary>Every non-empty glyph references an existing page and stays inside it.</summary>
    [Fact]
    public void Compile_glyph_pages_and_rectangles_are_valid()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();
        var assets = CompilerTestWorkspace.ReadAssets(bytes, result.SchemaHash);
        var font = assets.GetFont(new AssetId(CompilerTestWorkspace.FontAssetId));

        foreach (var size in font.Sizes)
        {
            foreach (var glyph in size.Glyphs)
            {
                if (glyph.Width <= 0 || glyph.Height <= 0)
                {
                    Assert.Equal(0, glyph.Width);
                    Assert.Equal(0, glyph.Height);
                    continue;
                }

                var page = assets.Pages.FirstOrDefault(candidate => candidate.Index == glyph.Page);
                Assert.NotNull(page);
                Assert.Equal(AtlasPageFormat.Alpha8, page.Format);
                Assert.True(glyph.X >= 0 && glyph.Y >= 0);
                Assert.True(glyph.X + glyph.Width <= page.Width);
                Assert.True(glyph.Y + glyph.Height <= page.Height);
            }
        }
    }

    private static void AppendAsset(WorkspaceFiles files, string entry)
    {
        const string marker = "\n  ]\n}";
        var manifest = files.Authoring["assets.json"];
        var index = manifest.LastIndexOf(marker, StringComparison.Ordinal);
        Assert.True(index >= 0, "The fixture asset manifest changed shape.");
        files.Authoring["assets.json"] = string.Concat(
            manifest.AsSpan(0, index),
            ",\n    ",
            entry,
            marker);
    }
}
