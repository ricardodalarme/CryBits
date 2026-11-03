using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editors.Modules.Tilesets;
using System.Buffers.Binary;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>
/// The asset import path: content-addressed identity, image headers, pivots, frames, tile grids, and the
/// atlas/palette checks.
/// </summary>
public sealed class AssetImportTests
{
    [Fact]
    public void IdentityFor_IsStableForIdenticalBytesAndDistinctForDifferentBytes()
    {
        byte[] first = Png(32, 32);
        byte[] second = Png(32, 32);
        byte[] different = Png(64, 16);

        AssetId firstId = AssetImporter.IdentityFor(first);
        AssetId secondId = AssetImporter.IdentityFor(second);
        AssetId differentId = AssetImporter.IdentityFor(different);

        Assert.False(firstId.IsEmpty);
        Assert.Equal(firstId, secondId);
        Assert.NotEqual(firstId, differentId);
        Assert.Equal(ContentHash.From(first), ContentHash.From(second));
    }

    [Fact]
    public void Import_ReadsPngDimensionsAndKeepsTheBytesAsTheIdentity()
    {
        byte[] bytes = Png(48, 24);

        AssetImportResult result = AssetImporter.Import(new AssetImportRequest(bytes, AssetKind.Texture, 4, 6));

        Assert.True(result.Succeeded);
        Assert.Equal(ImageFileFormat.Png, result.Format);
        Assert.Equal(new ImageSize(48, 24), result.Size);
        Assert.Equal(ContentHash.From(bytes), result.Hash);
        Assert.Equal(AssetImporter.IdentityFor(bytes), result.Descriptor!.Id);
        Assert.Equal(48, result.Descriptor.Width);
        Assert.Equal(24, result.Descriptor.Height);
        Assert.Equal(4, result.Descriptor.PivotX);
        Assert.Equal(6, result.Descriptor.PivotY);
        Assert.Empty(result.Issues);
    }

    [Fact]
    public void Import_ReadsJpegDimensions()
    {
        byte[] bytes = Jpeg(32, 16);

        AssetImportResult result = AssetImporter.Import(new AssetImportRequest(bytes, AssetKind.SpriteSheet));

        Assert.True(result.Succeeded);
        Assert.Equal(ImageFileFormat.Jpeg, result.Format);
        Assert.Equal(new ImageSize(32, 16), result.Size);
    }

    [Fact]
    public void Import_RejectsAnUnsupportedPayload()
    {
        byte[] bytes = "this is not an image"u8.ToArray();

        AssetImportResult result = AssetImporter.Import(new AssetImportRequest(bytes));

        Assert.False(result.Succeeded);
        Assert.Null(result.Descriptor);
        Assert.Single(result.Issues);
        Assert.Contains("PNG or JPEG", result.Issues[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Import_RejectsAPivotOutsideThePage()
    {
        AssetImportResult result = AssetImporter.Import(
            new AssetImportRequest(Png(32, 32), PivotX: 40));

        Assert.False(result.Succeeded);
        Assert.Contains(result.Issues, issue => issue.Contains("pivot", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Import_RejectsAFrameOutsideTheSheet()
    {
        AssetImportResult result = AssetImporter.Import(new AssetImportRequest(
            Png(32, 32),
            AssetKind.Animation,
            Frames: [new AnimationFrame(24, 0, 16, 16, 4)]));

        Assert.False(result.Succeeded);
        Assert.Contains(result.Issues, issue => issue.Contains("does not fit", StringComparison.Ordinal));
    }

    [Fact]
    public void TileGridBuilder_BuildsARowMajorGrid()
    {
        var tiles = TileGridBuilder.Build(new ImageSize(256, 64), 32, 32);

        Assert.Equal(16, tiles.Length);
        Assert.Equal(new TilesetTile(0, 0, 0, 32, 32, false, TileFlags.None), tiles[0]);
        Assert.Equal(new TilesetTile(7, 224, 0, 32, 32, false, TileFlags.None), tiles[7]);
        Assert.Equal(new TilesetTile(8, 0, 32, 32, 32, false, TileFlags.None), tiles[8]);
        Assert.Equal(new TilesetTile(15, 224, 32, 32, 32, false, TileFlags.None), tiles[15]);
    }

    [Fact]
    public void Validate_RejectsDuplicateTileIndices()
    {
        TilesetDefinition tileset = Tileset(
            [new TilesetTile(1, 0, 0, 32, 32, false, TileFlags.None),
             new TilesetTile(1, 32, 0, 32, 32, false, TileFlags.None)]);

        var diagnostics = TilesetAtlasValidator.Validate(tileset, new ImageSize(256, 256));

        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == TilesetAtlasValidator.DuplicateTileIndex);
    }

    [Fact]
    public void Validate_RejectsOverlappingTiles()
    {
        TilesetDefinition tileset = Tileset(
            [new TilesetTile(0, 0, 0, 32, 32, false, TileFlags.None),
             new TilesetTile(1, 16, 16, 32, 32, false, TileFlags.None)]);

        var diagnostics = TilesetAtlasValidator.Validate(tileset, new ImageSize(256, 256));

        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == TilesetAtlasValidator.OverlappingTile);
    }

    [Fact]
    public void Validate_RejectsATileOutsideTheImportedPage()
    {
        TilesetDefinition tileset = Tileset(
            [new TilesetTile(0, 224, 224, 64, 64, false, TileFlags.None)]);

        var diagnostics = TilesetAtlasValidator.Validate(tileset, new ImageSize(256, 256));

        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == TilesetAtlasValidator.TileOutOfBounds);
    }

    [Fact]
    public void ValidatePalette_ChecksEveryPaintIndexAgainstTheTilesetTexture()
    {
        var map = new MapDefinition
        {
            Id = EditorTestData.MapId,
            Zone = EditorTestData.ZoneId,
            Name = EditorTestData.MapNameKey,
            Bounds = new TileRect(0, 0, 16, 16),
            Environment = MapEnvironment.Default,
            AssetPalette = [EditorTestData.TextureId, EditorTestData.IconId],
        };
        TilesetDefinition tileset = Tileset(
            [new TilesetTile(0, 0, 0, 32, 32, false, TileFlags.None),
             new TilesetTile(1, 32, 0, 32, 32, false, TileFlags.None),
             new TilesetTile(2, 64, 0, 32, 32, false, TileFlags.None)]);

        var diagnostics = TilesetAtlasValidator.ValidatePalette(map, tileset);

        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == TilesetAtlasValidator.PaletteTextureMismatch);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == TilesetAtlasValidator.PaletteIndexOutOfRange);
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Code == TilesetAtlasValidator.TextureMissingFromPalette);
    }

    [Fact]
    public void ValidatePalette_ReportsATextureThatIsAbsentFromTheMapPalette()
    {
        var map = new MapDefinition
        {
            Id = EditorTestData.MapId,
            Zone = EditorTestData.ZoneId,
            Name = EditorTestData.MapNameKey,
            Bounds = new TileRect(0, 0, 16, 16),
            Environment = MapEnvironment.Default,
            AssetPalette = [EditorTestData.IconId],
        };
        TilesetDefinition tileset = Tileset([new TilesetTile(0, 0, 0, 32, 32, false, TileFlags.None)]);

        var diagnostics = TilesetAtlasValidator.ValidatePalette(map, tileset);

        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == TilesetAtlasValidator.TextureMissingFromPalette);
    }

    internal static byte[] Png(int width, int height)
    {
        var bytes = new byte[33];
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        signature.CopyTo(bytes);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(8, 4), 13);
        "IHDR"u8.CopyTo(bytes.AsSpan(12, 4));
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20, 4), height);
        bytes[24] = 8;
        bytes[25] = 6;
        return bytes;
    }

    internal static byte[] Jpeg(int width, int height)
    {
        var bytes = new byte[23];
        bytes[0] = 0xFF;
        bytes[1] = 0xD8;
        bytes[2] = 0xFF;
        bytes[3] = 0xC0;
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(4, 2), 17);
        bytes[6] = 8;
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(7, 2), (ushort)height);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(9, 2), (ushort)width);
        bytes[11] = 3;
        bytes[21] = 0xFF;
        bytes[22] = 0xD9;
        return bytes;
    }

    private static TilesetDefinition Tileset(System.Collections.Immutable.ImmutableArray<TilesetTile> tiles) =>
        new()
        {
            Id = EditorTestData.TilesetId,
            Name = new CryBits.Content.Localization.LocalizationKey("tileset.test.name"),
            Texture = EditorTestData.TextureId,
            TileWidth = 32,
            TileHeight = 32,
            Tiles = tiles,
        };
}
