using CryBits.Content.Assets;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.UI.Hud;
using CryBits.UI.Theme;
using Xunit;

namespace CryBits.Client.UI.Tests;

/// <summary>
/// The HUD validation codes and layout rules not covered by the main document suite.
/// </summary>
public sealed class HudValidationExtraTests
{
    private static readonly HudValidationContext Context = new(AssetCatalog.Empty, UiThemes.Dark);

    [Fact]
    public void MissingDocumentId_IsReported()
    {
        HudDocument document = Doc() with { Id = string.Empty, Elements = [Root()] };

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.MissingDocumentId);
    }

    [Fact]
    public void EmptyDocument_IsReported()
    {
        HudDocument document = Doc();

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.EmptyDocument);
    }

    [Fact]
    public void InvalidDesignSize_IsReported()
    {
        HudDocument document = Doc(Root()) with { DesignWidth = 0, DesignHeight = -1 };

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.InvalidDesignSize);
    }

    [Fact]
    public void InvalidKind_IsReported()
    {
        HudDocument document = Doc(new HudElement
        {
            Id = new HudElementId("hud.weird"),
            Kind = (HudElementKind)9,
            Anchor = HudAnchor.TopLeft,
            Size = HudSize.Fixed(10, 10),
        });

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.InvalidKind);
    }

    [Fact]
    public void ThemeMismatch_IsAWarning()
    {
        HudDocument document = HudDocuments.Classic with { Theme = new UiThemeId("other.theme") };

        HudValidationReport report = HudValidator.Validate(document, Context);

        Diagnostic mismatch = Assert.Single(
            report.Diagnostics,
            d => d.Code == HudValidationCodes.ThemeMismatch);
        Assert.Equal(DiagnosticSeverity.Warning, mismatch.Severity);
        Assert.True(report.IsValid);
    }

    [Fact]
    public void HotbarSlotOutsideTheSupportedRange_IsReported()
    {
        HudDocument document = Doc(new HudElement
        {
            Id = new HudElementId("hud.hotbar"),
            Kind = HudElementKind.Text,
            Anchor = HudAnchor.TopLeft,
            Size = HudSize.Fixed(100, 20),
            Binding = HudBindingKind.Hotbar,
            HotbarSlot = HudLimits.HotbarSlotCount,
            TextStyleToken = UiThemeTokenNames.StyleBody,
        });

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.InvalidHotbarSlot);
    }

    [Fact]
    public void HotbarSlotWithoutAHotbarBinding_IsReported()
    {
        HudDocument document = Doc(new HudElement
        {
            Id = new HudElementId("hud.name"),
            Kind = HudElementKind.Text,
            Anchor = HudAnchor.TopLeft,
            Size = HudSize.Fixed(100, 20),
            Binding = HudBindingKind.PlayerName,
            HotbarSlot = 0,
            TextStyleToken = UiThemeTokenNames.StyleBody,
        });

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.InvalidHotbarSlot);
    }

    [Fact]
    public void OppositeInsetOnAFixedAxis_IsAWarning()
    {
        HudDocument document = Doc(Root(), new HudElement
        {
            Id = new HudElementId("hud.name"),
            Parent = HudElementIds.Root,
            Kind = HudElementKind.Text,
            Anchor = HudAnchor.TopLeft,
            Offset = new HudOffset(0, 0, 4, 0),
            Size = HudSize.Fixed(100, 20),
            Binding = HudBindingKind.PlayerName,
            TextStyleToken = UiThemeTokenNames.StyleBody,
        });

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Diagnostic warning = Assert.Single(report.Diagnostics, d => d.Code == HudValidationCodes.UnusedInset);
        Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
    }

    [Fact]
    public void TextKeyOnABindingTextElement_IsAWarning()
    {
        HudDocument document = Doc(Root(), new HudElement
        {
            Id = new HudElementId("hud.name"),
            Parent = HudElementIds.Root,
            Kind = HudElementKind.Text,
            Anchor = HudAnchor.TopLeft,
            Size = HudSize.Fixed(100, 20),
            Binding = HudBindingKind.PlayerName,
            TextKey = new CryBits.Content.Localization.LocalizationKey("hud.unused"),
            TextStyleToken = UiThemeTokenNames.StyleBody,
        });

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Diagnostic warning = Assert.Single(report.Diagnostics, d => d.Code == HudValidationCodes.UnusedTextKey);
        Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
    }

    [Fact]
    public void ContainerWithAnImage_IsRejected()
    {
        HudDocument document = Doc(new HudElement
        {
            Id = new HudElementId("hud.panel"),
            Kind = HudElementKind.Container,
            Anchor = HudAnchor.TopLeft,
            Size = HudSize.Fixed(100, 100),
            Image = new AssetId(new Guid("33333333-3333-3333-3333-333333333333")),
        });

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.ContainerImage);
    }

    [Fact]
    public void ImageReferencingANonDrawableAsset_IsAnAssetKindMismatch()
    {
        var imageId = new AssetId(new Guid("44444444-4444-4444-4444-444444444444"));
        var catalog = new AssetCatalog(
        [
            new AssetDescriptor(
                imageId,
                AssetKind.Sound,
                ContentHash.FromUtf8("sound"),
                width: 0,
                height: 0,
                pivotX: 0,
                pivotY: 0,
                atlasPage: 0),
        ]);
        HudDocument document = Doc(new HudElement
        {
            Id = new HudElementId("hud.icon"),
            Kind = HudElementKind.Image,
            Anchor = HudAnchor.TopLeft,
            Size = HudSize.Fixed(32, 32),
            Image = imageId,
        });

        HudValidationReport report = HudValidator.Validate(
            document,
            new HudValidationContext(catalog, UiThemes.Dark));

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.AssetKindMismatch);
        Assert.DoesNotContain(report.Diagnostics, d => d.Code == HudValidationCodes.MissingImage);
    }

    [Fact]
    public void StretchedAxis_UsesAsymmetricInsets()
    {
        HudDocument document = Doc(Root(), new HudElement
        {
            Id = new HudElementId("hud.bar"),
            Parent = HudElementIds.Root,
            Kind = HudElementKind.Text,
            Anchor = HudAnchor.TopLeft,
            Offset = new HudOffset(10, 5, 30, 0),
            Size = new HudSize(0, 10, StretchWidth: true),
        });

        HudLayout layout = HudLayoutEngine.Layout(document, new HudViewport(1000, 500));

        Assert.True(layout.TryGet(new HudElementId("hud.bar"), out HudLayoutElement bar));
        Assert.Equal(new HudBounds(10, 5, 960, 10), bar.Bounds);
    }

    [Fact]
    public void BottomRightAnchor_AppliesNegativeOffsets()
    {
        HudDocument document = Doc(Root(), new HudElement
        {
            Id = new HudElementId("hud.corner"),
            Parent = HudElementIds.Root,
            Kind = HudElementKind.Text,
            Anchor = HudAnchor.BottomRight,
            Offset = new HudOffset(-10, -20, 0, 0),
            Size = HudSize.Fixed(100, 20),
        });

        HudLayout layout = HudLayoutEngine.Layout(document, new HudViewport(1000, 500));

        Assert.True(layout.TryGet(new HudElementId("hud.corner"), out HudLayoutElement corner));
        Assert.Equal(new HudBounds(890, 460, 100, 20), corner.Bounds);
    }

    [Fact]
    public void EqualZOrder_IsBrokenById()
    {
        HudDocument document = Doc(
            Root(),
            Text("hud.b", z: 5),
            Text("hud.a", z: 5));

        HudLayout layout = HudLayoutEngine.Layout(document, new HudViewport(1000, 500));

        string[] ids = layout.Elements
            .Where(element => element.Element.Id != HudElementIds.Root)
            .Select(element => element.Element.Id.Value)
            .ToArray();

        Assert.Equal(["hud.a", "hud.b"], ids);
    }

    [Fact]
    public void UnknownParent_FallsBackToTheContentSurface()
    {
        HudDocument document = Doc(new HudElement
        {
            Id = new HudElementId("hud.orphan"),
            Parent = new HudElementId("hud.not-there"),
            Kind = HudElementKind.Text,
            Anchor = HudAnchor.TopLeft,
            Offset = HudOffset.At(5, 5),
            Size = HudSize.Fixed(10, 10),
        });

        HudLayout layout = HudLayoutEngine.Layout(document, new HudViewport(1000, 500));

        Assert.True(layout.TryGet(new HudElementId("hud.orphan"), out HudLayoutElement orphan));
        Assert.Equal(new HudBounds(5, 5, 10, 10), orphan.Bounds);
    }

    [Fact]
    public void Frame_GetMissingId_Throws()
    {
        var binder = new HudBinder(new HudRuntime(HudDocuments.Classic), UiThemes.Dark);
        HudFrame frame = binder.Bind(new HudViewport(1280, 720), HudViewState.Empty);

        Assert.Throws<HudElementMissingException>(
            () => frame.Get(new HudElementId("hud.not-there")));
    }

    private static HudDocument Doc(params HudElement[] elements) => new()
    {
        Id = "hud.test",
        DesignWidth = 1000,
        DesignHeight = 500,
        Elements = [.. elements],
    };

    private static HudElement Root() => new()
    {
        Id = HudElementIds.Root,
        Kind = HudElementKind.Container,
        Anchor = HudAnchor.TopLeft,
        Size = HudSize.Fill,
    };

    private static HudElement Text(string id, int z) => new()
    {
        Id = new HudElementId(id),
        Parent = HudElementIds.Root,
        Kind = HudElementKind.Text,
        Anchor = HudAnchor.TopLeft,
        Size = HudSize.Fixed(100, 20),
        ZOrder = z,
    };
}
