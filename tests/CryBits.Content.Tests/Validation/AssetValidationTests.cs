using CryBits.Content.Assets;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Math;

namespace CryBits.Content.Tests.Validation;

/// <summary>Verifies the asset diagnostic codes.</summary>
public sealed class AssetValidationTests
{
    /// <summary>A visual asset without positive dimensions is rejected.</summary>
    [Fact]
    public void Invalid_descriptor_dimensions_are_reported()
    {
        var asset = new AssetDescriptor(
            ValidationTestData.UnknownAssetId,
            AssetKind.Texture,
            ContentHash.FromUtf8("empty-texture"),
            0,
            0,
            0,
            0,
            0
        );

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(assets: [.. ValidationTestData.CreateAssets(), asset])
        );

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidDescriptor,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"asset/{ValidationTestData.UnknownAssetId.Value:D}")
        );
    }

    /// <summary>Animation frames on an asset without sheet dimensions are rejected.</summary>
    [Fact]
    public void Invalid_frame_is_reported()
    {
        var asset = new AssetDescriptor(
            ValidationTestData.UnknownAssetId,
            AssetKind.Animation,
            ContentHash.FromUtf8("framed-texture"),
            0,
            0,
            0,
            0,
            0,
            [new AnimationFrame(0, 0, 32, 32, 4)]
        );

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(assets: [.. ValidationTestData.CreateAssets(), asset])
        );

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidFrame,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"asset/{ValidationTestData.UnknownAssetId.Value:D}")
        );
    }

    /// <summary>An asset without frames is not reported.</summary>
    [Fact]
    public void Asset_without_frames_is_valid()
    {
        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot());

        ValidationAssertions.AssertDoesNotContain(report, ValidationCodes.InvalidFrame);
        ValidationAssertions.AssertDoesNotContain(report, ValidationCodes.InvalidDescriptor);
        ValidationAssertions.AssertDoesNotContain(report, ValidationCodes.AnimatedWithoutFrames);
    }

    /// <summary>An Animation asset that declares no frames is rejected.</summary>
    [Fact]
    public void Animation_asset_without_frames_is_reported()
    {
        var asset = new AssetDescriptor(
            ValidationTestData.UnknownAssetId,
            AssetKind.Animation,
            ContentHash.FromUtf8("empty-animation"),
            32,
            32,
            0,
            0,
            0
        );

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(assets: [.. ValidationTestData.CreateAssets(), asset])
        );

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.AnimatedWithoutFrames,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"asset/{ValidationTestData.UnknownAssetId.Value:D}")
        );
    }

    /// <summary>A tile flagged animated must resolve an asset that declares frames.</summary>
    [Fact]
    public void Animated_tile_with_a_frameless_asset_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition();
        var layer = ValidationTestData.CreateLayer(1, TileFlags.Animated);
        var chunks = new[]
        {
            ValidationTestData.CreateChunkForDefinition(definition, new ChunkCoord(0, 0), ground: layer),
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition, chunks));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.AnimatedWithoutFrames,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/chunk/0,0")
        );
    }

    /// <summary>An animated tile that resolves an animation asset with frames is accepted.</summary>
    [Fact]
    public void Animated_tile_with_a_framed_asset_is_accepted()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with
        {
            AssetPalette = [Core.Ids.AssetId.Empty, ValidationTestData.SpriteAssetId],
        };

        var layer = ValidationTestData.CreateLayer(1, TileFlags.Animated);
        var chunks = new[]
        {
            ValidationTestData.CreateChunkForDefinition(definition, new ChunkCoord(0, 0), ground: layer),
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition, chunks));

        ValidationAssertions.AssertDoesNotContain(report, ValidationCodes.AnimatedWithoutFrames);
    }

    /// <summary>An asset kind outside the defined enum is rejected.</summary>
    [Fact]
    public void Undefined_asset_kind_is_reported()
    {
        var asset = new AssetDescriptor(
            ValidationTestData.UnknownAssetId,
            (AssetKind)99,
            ContentHash.FromUtf8("unknown-kind"),
            32,
            32,
            0,
            0,
            0
        );

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(assets: [.. ValidationTestData.CreateAssets(), asset])
        );

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.UndefinedEnum,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"asset/{ValidationTestData.UnknownAssetId.Value:D}")
        );
    }
}
