using CryBits.Content.Assets;
using CryBits.Content.Tests.Definitions;
using CryBits.Core.Hashing;

namespace CryBits.Content.Tests.Assets;

/// <summary>Verifies sprite sheet definitions, their validation, and asset section round-trips.</summary>
public sealed class SpriteSheetDefinitionTests
{
    /// <summary>A sprite sheet definition preserves directions and named animations.</summary>
    [Fact]
    public void Sprite_sheet_definition_exposes_named_animations()
    {
        var idle = new SpriteSheetAnimation("idle", [0, 1, 2, 3], loop: true, frameTicks: 8);
        var walk = new SpriteSheetAnimation("walk", [0, 1, 2, 3, 4, 5, 6, 7], loop: true);
        var sheet = new SpriteSheetDefinition(SpriteSheetDirections.Four, [idle, walk]);

        Assert.Equal(SpriteSheetDirections.Four, sheet.Directions);
        Assert.Equal(2, sheet.Animations.Length);
        Assert.True(sheet.TryGetAnimation("walk", out var found));
        Assert.Same(walk, found);
        Assert.Equal(2, found!.FramesPerDirection(sheet.Directions));
        Assert.False(sheet.TryGetAnimation("cast", out _));
    }

    /// <summary>A one-direction sheet repeats or references a single direction.</summary>
    [Fact]
    public void One_direction_sheet_accepts_any_frame_count()
    {
        var animation = new SpriteSheetAnimation("idle", [0, 1], loop: true);
        var sheet = new SpriteSheetDefinition(SpriteSheetDirections.One, [animation]);

        Assert.Equal(2, animation.FramesPerDirection(sheet.Directions));
    }

    /// <summary>An animation frame count must divide into the sheet's directions.</summary>
    [Fact]
    public void Sprite_sheet_definition_rejects_an_uneven_frame_count()
    {
        var animation = new SpriteSheetAnimation("walk", [0, 1], loop: true);

        Assert.Throws<ArgumentException>(() => new SpriteSheetDefinition(SpriteSheetDirections.Four, [animation]));
    }

    /// <summary>Animation names must be unique on a sheet.</summary>
    [Fact]
    public void Sprite_sheet_definition_rejects_duplicate_names()
    {
        var first = new SpriteSheetAnimation("idle", [0], loop: true);
        var second = new SpriteSheetAnimation("idle", [1], loop: false);

        Assert.Throws<ArgumentException>(() => new SpriteSheetDefinition(SpriteSheetDirections.One, [first, second]));
    }

    /// <summary>An animation cannot reference a frame outside the sheet.</summary>
    [Fact]
    public void Sprite_sheet_definition_rejects_an_out_of_range_frame()
    {
        var animation = new SpriteSheetAnimation("walk", [0, 1], loop: true);
        var idle = new SpriteSheetAnimation("idle", [0], loop: true);
        var sheet = new SpriteSheetDefinition(SpriteSheetDirections.One, [idle, animation]);

        Assert.Throws<ArgumentException>(() => sheet.ValidateFrames(1));
    }

    /// <summary>Every sprite sheet definition requires an idle animation for fallback.</summary>
    [Fact]
    public void Sprite_sheet_definition_requires_an_idle_animation()
    {
        var walk = new SpriteSheetAnimation("walk", [0, 1], loop: true);

        var exception = Assert.Throws<ArgumentException>(() =>
            new SpriteSheetDefinition(SpriteSheetDirections.One, [walk])
        );

        Assert.Contains("idle", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>Only a sprite sheet asset may carry a sprite sheet definition.</summary>
    [Fact]
    public void Asset_descriptor_rejects_a_sheet_on_another_kind()
    {
        var sheet = new SpriteSheetDefinition(
            SpriteSheetDirections.One,
            [new SpriteSheetAnimation("idle", [0], loop: true)]
        );

        Assert.Throws<ArgumentException>(() =>
            new AssetDescriptor(
                DefinitionTestData.AssetId,
                AssetKind.Texture,
                ContentHash.FromUtf8("texture-with-sheet"),
                16,
                16,
                0,
                0,
                0,
                [new AnimationFrame(0, 0, 16, 16, 4)],
                sheet
            )
        );
    }

    /// <summary>An asset descriptor carries the sheet definition and validates frame references.</summary>
    [Fact]
    public void Asset_descriptor_carries_a_sprite_sheet_definition()
    {
        var sheet = new SpriteSheetDefinition(
            SpriteSheetDirections.Four,
            [new SpriteSheetAnimation("idle", [0, 1, 2, 3], loop: true)]
        );
        var descriptor = new AssetDescriptor(
            DefinitionTestData.AssetId,
            AssetKind.SpriteSheet,
            ContentHash.FromUtf8("sheet"),
            64,
            64,
            0,
            0,
            0,
            [.. Enumerable.Repeat(new AnimationFrame(0, 0, 16, 16, 6), 4)],
            sheet
        );

        Assert.Same(sheet, descriptor.SpriteSheet);

        Assert.Throws<ArgumentException>(() =>
            new AssetDescriptor(
                DefinitionTestData.AssetId,
                AssetKind.SpriteSheet,
                ContentHash.FromUtf8("sheet"),
                64,
                64,
                0,
                0,
                0,
                [new AnimationFrame(0, 0, 16, 16, 6)],
                sheet
            )
        );
    }

    /// <summary>The asset section codec preserves the named sheet metadata.</summary>
    [Fact]
    public void Asset_section_codec_round_trips_sprite_sheet_metadata()
    {
        var id = DefinitionTestData.AssetId;
        var animationFrames = new[]
        {
            new AnimationFrame(0, 0, 16, 16, 5),
            new AnimationFrame(16, 0, 16, 16, 5),
            new AnimationFrame(0, 16, 16, 16, 5),
            new AnimationFrame(16, 16, 16, 16, 5),
        };
        var sheet = new SpriteSheetDefinition(
            SpriteSheetDirections.Four,
            [new SpriteSheetAnimation("idle", [0, 1, 2, 3], loop: true, frameTicks: 7)]
        );
        var descriptor = new AssetDescriptor(
            id,
            AssetKind.SpriteSheet,
            ContentHash.FromUtf8("sheet-bytes"),
            32,
            32,
            8,
            10,
            0,
            [.. animationFrames],
            sheet
        );
        var section = new AssetSection(
            [new CompiledAsset(id, descriptor, new TextureRect(0, 0, 32, 32), null, [])],
            [],
            []
        );

        var bytes = AssetSectionCodec.Write(section);
        var read = AssetSectionCodec.Read(bytes);

        var asset = Assert.Single(read.Assets);
        var restored = asset.Descriptor.SpriteSheet;
        Assert.NotNull(restored);
        Assert.Equal(SpriteSheetDirections.Four, restored.Directions);
        var clip = Assert.Single(restored.Animations);
        Assert.Equal("idle", clip.Name);
        Assert.Equal([0, 1, 2, 3], [.. clip.FrameIndices]);
        Assert.True(clip.Loop);
        Assert.Equal(7, clip.FrameTicks);
        Assert.Equal(descriptor.Frames.ToArray(), asset.Descriptor.Frames.ToArray());
    }
}
