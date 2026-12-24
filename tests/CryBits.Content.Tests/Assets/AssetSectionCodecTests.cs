using System.Buffers.Binary;
using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Tests.Definitions;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Assets;

/// <summary>Verifies asset section compatibility, sheet decoding, and malformed payload handling.</summary>
public sealed class AssetSectionCodecTests
{
    private const int SheetOffset = 24 + 16 + 2 + 2 + (5 * 4) + 16 + 32 + 2 + (4 * 21);

    /// <summary>An assets section without sprite sheet metadata round-trips byte for byte.</summary>
    [Fact]
    public void Section_without_sheets_round_trips_through_the_current_format()
    {
        var section = Section(sheet: null);
        var bytes = AssetSectionCodec.Write(section);

        Assert.Equal(AssetSectionCodec.CurrentVersion, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4)));

        var read = AssetSectionCodec.Read(bytes);

        var asset = Assert.Single(read.Assets);
        Assert.Null(asset.Descriptor.SpriteSheet);
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(24 + 16 + 2)) & 4);
        Assert.Equal(bytes, AssetSectionCodec.Write(read));
    }

    /// <summary>A version 1 assets section with old no-sheet bytes is rejected as an unsupported version.</summary>
    [Fact]
    public void Legacy_version_1_section_is_unsupported()
    {
        var bytes = AssetSectionCodec.Write(Section(sheet: null));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 1);

        Assert.False(AssetSectionCodec.TryRead(bytes, out _, out var error));
        Assert.Contains("version 1", error, StringComparison.Ordinal);
        var exception = Assert.Throws<InvalidDataException>(() => AssetSectionCodec.Read(bytes));
        Assert.Contains("version 1", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>A truncated sprite sheet block is reported as malformed bytes.</summary>
    [Fact]
    public void Truncated_sheet_block_is_rejected()
    {
        var bytes = ValidSheetSection();
        var truncated = bytes[..^1];

        Assert.False(AssetSectionCodec.TryRead(truncated, out _, out _));
    }

    /// <summary>An unknown direction count in a sheet block is rejected.</summary>
    [Fact]
    public void Sheet_with_an_unknown_direction_count_is_rejected()
    {
        var bytes = ValidSheetSection();
        bytes[SheetOffset] = 3;

        Assert.False(AssetSectionCodec.TryRead(bytes, out _, out var error));
        Assert.Contains("direction count", error, StringComparison.Ordinal);
    }

    /// <summary>A sheet payload without an idle animation is rejected by the model.</summary>
    [Fact]
    public void Sheet_without_idle_is_rejected()
    {
        var bytes = ValidSheetSection();
        "walk"u8.CopyTo(bytes.AsSpan(SheetOffset + 6));

        Assert.False(AssetSectionCodec.TryRead(bytes, out _, out var error));
        Assert.Contains("idle", error, StringComparison.Ordinal);
    }

    /// <summary>A negative frame duration in a sheet payload is rejected.</summary>
    [Fact]
    public void Sheet_with_a_negative_frame_duration_is_rejected()
    {
        var bytes = ValidSheetSection();
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(SheetOffset + 11), -1);

        Assert.False(AssetSectionCodec.TryRead(bytes, out _, out var error));
        Assert.Contains("negative", error, StringComparison.Ordinal);
    }

    /// <summary>A sheet frame index outside the sheet is rejected.</summary>
    [Fact]
    public void Sheet_with_an_out_of_range_frame_index_is_rejected()
    {
        var bytes = ValidSheetSection();
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(SheetOffset + 17), 99);

        Assert.False(AssetSectionCodec.TryRead(bytes, out _, out var error));
        Assert.Contains("frame 99", error, StringComparison.Ordinal);
    }

    /// <summary>A sheet flag on a non-sheet asset kind is rejected.</summary>
    [Fact]
    public void Sheet_flag_on_a_non_sheet_kind_is_rejected()
    {
        var bytes = ValidSheetSection();
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(24 + 16), (ushort)AssetKind.Texture);

        Assert.False(AssetSectionCodec.TryRead(bytes, out _, out var error));
        Assert.Contains("cannot carry", error, StringComparison.Ordinal);
    }

    private static byte[] ValidSheetSection()
    {
        var sheet = new SpriteSheetDefinition(
            SpriteSheetDirections.One,
            [new SpriteSheetAnimation("idle", [0, 1, 2, 3], loop: true, frameTicks: 7)]);
        var bytes = AssetSectionCodec.Write(Section(sheet));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(SheetOffset + 2)));
        return bytes;
    }

    private static AssetSection Section(SpriteSheetDefinition? sheet)
    {
        var id = DefinitionTestData.AssetId;
        AnimationFrame[] frames =
        [
            new AnimationFrame(0, 0, 16, 16, 4),
            new AnimationFrame(16, 0, 16, 16, 4),
            new AnimationFrame(0, 16, 16, 16, 4),
            new AnimationFrame(16, 16, 16, 16, 4),
        ];
        var descriptor = new AssetDescriptor(
            id,
            AssetKind.SpriteSheet,
            ContentHash.FromUtf8(sheet is null ? "legacy-sheet" : "named-sheet"),
            32,
            32,
            0,
            0,
            0,
            [.. frames],
            sheet);
        return new AssetSection(
            [new CompiledAsset(id, descriptor, new TextureRect(0, 0, 32, 32), null, [])],
            [],
            []);
    }
}
