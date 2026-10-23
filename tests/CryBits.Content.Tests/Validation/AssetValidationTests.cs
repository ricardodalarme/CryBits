using CryBits.Content.Assets;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;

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
            0);

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(assets: [.. ValidationTestData.CreateAssets(), asset]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidDescriptor,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"asset/{ValidationTestData.UnknownAssetId.Value:D}"));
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
            [new AnimationFrame(0, 0, 32, 32, 4)]);

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(assets: [.. ValidationTestData.CreateAssets(), asset]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidFrame,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"asset/{ValidationTestData.UnknownAssetId.Value:D}"));
    }

    /// <summary>An asset without frames is not reported.</summary>
    [Fact]
    public void Asset_without_frames_is_valid()
    {
        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot());

        ValidationAssertions.AssertDoesNotContain(report, ValidationCodes.InvalidFrame);
        ValidationAssertions.AssertDoesNotContain(report, ValidationCodes.InvalidDescriptor);
    }
}
