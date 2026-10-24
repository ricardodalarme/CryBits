using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.UI.Hud;
using CryBits.UI.Theme;
using System.Collections.Immutable;
using Xunit;

namespace CryBits.Client.UI.Tests;

/// <summary>
/// The typed HUD document, validator, layout, and binder.
/// </summary>
public sealed class HudDocumentTests
{
    private static readonly HudValidationContext EmptyContext =
        new(AssetCatalog.Empty, UiThemes.Dark);

    [Fact]
    public void ClassicDocument_IsStructurallyValidAndFullyValidAgainstAnEmptyCatalog()
    {
        HudValidationReport structure = HudValidator.ValidateStructure(HudDocuments.Classic);
        HudValidationReport full = HudValidator.Validate(HudDocuments.Classic, EmptyContext);

        Assert.True(structure.IsValid, Describe(structure));
        Assert.Equal(0, structure.WarningCount);
        Assert.True(full.IsValid, Describe(full));
        Assert.Equal(0, full.WarningCount);
    }

    [Fact]
    public void DuplicateIds_AreReported()
    {
        HudDocument document = Document(
            Container("hud.root", HudSize.Fill),
            Text("hud.name", "hud.root", HudBindingKind.PlayerName),
            Text("hud.name", "hud.root", HudBindingKind.PlayerLevel));

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.DuplicateElementId);
    }

    [Fact]
    public void UnknownParent_IsReported()
    {
        HudDocument document = Document(Text("hud.name", "hud.missing", HudBindingKind.PlayerName));

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.UnknownParent);
    }

    [Fact]
    public void ParentCycle_IsReported()
    {
        HudDocument document = Document(
            Container("hud.a", HudSize.Fill, parent: "hud.b"),
            Container("hud.b", HudSize.Fill, parent: "hud.a"));

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.ParentCycle);
    }

    [Fact]
    public void SelfParent_IsReported()
    {
        HudDocument document = Document(Container("hud.a", HudSize.Fill, parent: "hud.a"));

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.SelfParent);
    }

    [Fact]
    public void ParentThatIsNotAContainer_IsReported()
    {
        HudDocument document = Document(
            Text("hud.name", null, HudBindingKind.PlayerName),
            Text("hud.level", "hud.name", HudBindingKind.PlayerLevel));

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.ParentNotContainer);
    }

    [Fact]
    public void AnchorOutsideTheNinePoints_IsReported()
    {
        HudDocument document = Document(new HudElement
        {
            Id = new HudElementId("hud.root"),
            Kind = HudElementKind.Container,
            Anchor = (HudAnchor)9,
            Size = HudSize.Fill,
        });

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.InvalidAnchor);
    }

    [Fact]
    public void NonPositiveFixedSize_IsReported()
    {
        HudDocument document = Document(new HudElement
        {
            Id = new HudElementId("hud.name"),
            Kind = HudElementKind.Text,
            Anchor = HudAnchor.TopLeft,
            Size = HudSize.Fixed(0, 0),
            Binding = HudBindingKind.PlayerName,
            TextStyleToken = UiThemeTokenNames.StyleBody,
        });

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Equal(2, report.Diagnostics.Count(d => d.Code == HudValidationCodes.InvalidSize));
    }

    [Fact]
    public void InvalidElementId_IsReported()
    {
        HudDocument document = Document(new HudElement
        {
            Id = new HudElementId("HUD Name!"),
            Kind = HudElementKind.Container,
            Size = HudSize.Fill,
        });

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.InvalidElementId);
    }

    [Fact]
    public void MissingFontReference_IsReportedAgainstTheAssetCatalog()
    {
        HudDocument document = Document(new HudElement
        {
            Id = new HudElementId("hud.name"),
            Kind = HudElementKind.Text,
            Anchor = HudAnchor.TopLeft,
            Size = HudSize.Fixed(100, 20),
            Binding = HudBindingKind.PlayerName,
            TextStyleToken = UiThemeTokenNames.StyleBody,
            Font = new AssetId(new Guid("11111111-1111-1111-1111-111111111111")),
        });

        HudValidationReport report = HudValidator.Validate(document, EmptyContext);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.MissingFont);
        Assert.False(report.IsValid);
    }

    [Fact]
    public void FontReferenceOfTheWrongKind_IsReported()
    {
        var fontId = new AssetId(new Guid("22222222-2222-2222-2222-222222222222"));
        var catalog = new AssetCatalog(
        [
            new AssetDescriptor(
                fontId,
                AssetKind.Sound,
                ContentHash.FromUtf8("sound"),
                width: 0,
                height: 0,
                pivotX: 0,
                pivotY: 0,
                atlasPage: 0),
        ]);

        HudDocument document = Document(new HudElement
        {
            Id = new HudElementId("hud.name"),
            Kind = HudElementKind.Text,
            Anchor = HudAnchor.TopLeft,
            Size = HudSize.Fixed(100, 20),
            Binding = HudBindingKind.PlayerName,
            TextStyleToken = UiThemeTokenNames.StyleBody,
            Font = fontId,
        });

        HudValidationReport report = HudValidator.Validate(document, new HudValidationContext(catalog, UiThemes.Dark));

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.AssetKindMismatch);
    }

    [Fact]
    public void ImageElementWithoutAnImage_IsReported()
    {
        HudDocument document = Document(new HudElement
        {
            Id = new HudElementId("hud.icon"),
            Kind = HudElementKind.Image,
            Anchor = HudAnchor.TopLeft,
            Size = HudSize.Fixed(32, 32),
        });

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.MissingImage);
    }

    [Fact]
    public void UnknownStyleToken_IsReportedAgainstTheTheme()
    {
        HudDocument document = Document(new HudElement
        {
            Id = new HudElementId("hud.name"),
            Kind = HudElementKind.Text,
            Anchor = HudAnchor.TopLeft,
            Size = HudSize.Fixed(100, 20),
            Binding = HudBindingKind.PlayerName,
            TextStyleToken = "does.not.exist",
        });

        HudValidationReport report = HudValidator.Validate(document, EmptyContext);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.UnknownStyleToken);
    }

    [Fact]
    public void TextElementWithoutBindingOrKey_IsReported()
    {
        HudDocument document = Document(new HudElement
        {
            Id = new HudElementId("hud.label"),
            Kind = HudElementKind.Text,
            Anchor = HudAnchor.TopLeft,
            Size = HudSize.Fixed(100, 20),
            TextStyleToken = UiThemeTokenNames.StyleBody,
        });

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.MissingTextKey);
    }

    [Fact]
    public void BarWithANonResourceBinding_IsReported()
    {
        HudDocument document = Document(new HudElement
        {
            Id = new HudElementId("hud.bar"),
            Kind = HudElementKind.Bar,
            Anchor = HudAnchor.TopLeft,
            Size = HudSize.Fixed(100, 10),
            Binding = HudBindingKind.PlayerName,
            TextStyleToken = UiThemeTokenNames.StyleHudBar,
        });

        HudValidationReport report = HudValidator.ValidateStructure(document);

        Assert.Contains(report.Diagnostics, d => d.Code == HudValidationCodes.InvalidBinding);
    }

    [Fact]
    public void ElementsAreOrderedCanonicallyInTheReport()
    {
        HudDocument document = Document(
            Text("hud.b", null, HudBindingKind.PlayerName),
            Text("hud.a", null, HudBindingKind.PlayerLevel));

        HudValidationReport first = HudValidator.Validate(document, new HudValidationContext(
            AssetCatalog.Empty,
            UiThemes.Dark));
        HudValidationReport second = HudValidator.Validate(document, new HudValidationContext(
            AssetCatalog.Empty,
            UiThemes.Dark));

        Assert.Equal(first.Diagnostics, second.Diagnostics);
    }

    [Fact]
    public void MissingRequiredElement_IsAStartupError()
    {
        HudDocument document = Document(Container("hud.root", HudSize.Fill));
        var runtime = new HudRuntime(document);

        var exception = Assert.Throws<HudElementMissingException>(() =>
            new HudBinder(runtime, UiThemes.Dark));

        Assert.Equal(HudElementIds.PlayerName, exception.ElementId);
    }

    [Fact]
    public void GetElement_ResolvesByStableIdAndThrowsForAMissingId()
    {
        var runtime = new HudRuntime(HudDocuments.Classic);

        HudElement chat = runtime.GetElement(HudElementIds.ChatLog);

        Assert.Equal(HudBindingKind.ChatLog, chat.Binding);
        Assert.True(runtime.TryGetElement(HudElementIds.HealthBar, out HudElement? health));
        Assert.NotNull(health);
        Assert.Throws<HudElementMissingException>(
            () => runtime.GetElement(new HudElementId("hud.not-there")));
    }

    [Fact]
    public void InvalidDocument_ThrowsAtRuntimeConstruction()
    {
        HudDocument document = Document(
            Container("hud.root", HudSize.Fill),
            Container("hud.cycle", HudSize.Fill, parent: "hud.loop"),
            Container("hud.loop", HudSize.Fill, parent: "hud.cycle"));

        Assert.Throws<HudValidationException>(() => new HudRuntime(document));
    }

    [Fact]
    public void Layout_ScalesTheDesignSurfaceAndLetterboxesAFourByThreeWindow()
    {
        var runtime = new HudRuntime(HudDocuments.Classic);

        HudLayout wide = runtime.Layout(new HudViewport(1280, 720));
        Assert.Equal(new HudBounds(0, 0, 1280, 720), wide.ContentBounds);

        HudLayout fourByThree = runtime.Layout(new HudViewport(1024, 768));
        Assert.Equal(0, fourByThree.ContentBounds.X);
        Assert.Equal(96, fourByThree.ContentBounds.Y);
        Assert.Equal(1024, fourByThree.ContentBounds.Width);
        Assert.Equal(576, fourByThree.ContentBounds.Height);

        Assert.True(fourByThree.TryGet(HudElementIds.PlayerName, out HudLayoutElement name));
        Assert.Equal(12, name.Bounds.X);
        Assert.Equal(108, name.Bounds.Y);
        Assert.Equal(224, name.Bounds.Width);
        Assert.Equal(19, name.Bounds.Height);
    }

    [Fact]
    public void Layout_IsDeterministicForTheSameViewport()
    {
        var runtime = new HudRuntime(HudDocuments.Classic);

        HudLayout first = runtime.Layout(new HudViewport(1600, 900));
        HudLayout second = runtime.Layout(new HudViewport(1600, 900));

        Assert.Equal(first.ContentBounds, second.ContentBounds);
        Assert.True(first.Elements.SequenceEqual(second.Elements));
    }

    [Fact]
    public void Layout_EmptyViewport_ProducesAnEmptyLayout()
    {
        var runtime = new HudRuntime(HudDocuments.Classic);

        HudLayout layout = runtime.Layout(HudViewport.Zero);

        Assert.True(layout.Elements.IsDefaultOrEmpty);
    }

    [Fact]
    public void Binder_AppliesTypedViewState()
    {
        var runtime = new HudRuntime(HudDocuments.Classic);
        var binder = new HudBinder(runtime, UiThemes.Dark);
        var state = new HudViewState
        {
            PlayerName = "Aria",
            Level = 12,
            Vitals = new HudVitals(820, 410, 1000, 600),
            ExperiencePermille = 640,
            TargetName = "Rat",
            Hotbar =
            [
                new HudHotbarSlot(0, new ContentId<ItemDefinition>(new Guid(4, 0, 0, [0, 0, 0, 0, 0, 0, 0, 4])), "Health Potion", 3),
                new HudHotbarSlot(1, new ContentId<ItemDefinition>(new Guid(5, 0, 0, [0, 0, 0, 0, 0, 0, 0, 5])), "Mana Potion", 1),
            ],
            Chat =
            [
                new HudChatLine(0, HudChatChannel.System, string.Empty, "Welcome."),
                new HudChatLine(1, HudChatChannel.Local, "Bram", "Hello."),
            ],
        };

        HudFrame frame = binder.Bind(new HudViewport(1280, 720), state);

        Assert.Equal("Aria", frame.Get(HudElementIds.PlayerName).Text);
        Assert.Equal("12", frame.Get(HudElementIds.PlayerLevel).Text);
        Assert.Equal("820/1000", frame.Get(HudElementIds.HealthBar).Text);
        Assert.Equal(820, frame.Get(HudElementIds.HealthBar).FillPermille);
        Assert.Equal(683, frame.Get(HudElementIds.ManaBar).FillPermille);
        Assert.Equal(640, frame.Get(HudElementIds.ExperienceBar).FillPermille);
        Assert.Equal("[1] Health Potion x3  [2] Mana Potion", frame.Get(HudElementIds.Hotbar).Text);
        Assert.Equal("Welcome.\nBram: Hello.", frame.Get(HudElementIds.ChatLog).Text);
        Assert.Equal("Rat", frame.Get(HudElementIds.TargetName).Text);
        Assert.True(frame.Get(HudElementIds.TargetName).IsVisible);
        Assert.False(frame.Get(HudElementIds.DeathNotice).IsVisible);
    }

    [Fact]
    public void Binder_HidesAliveGroupsAndShowsDeathNoticeWhenDead()
    {
        var binder = new HudBinder(new HudRuntime(HudDocuments.Classic), UiThemes.Dark);
        HudViewState dead = HudViewState.Empty with { IsAlive = false, Vitals = new HudVitals(0, 0, 100, 50) };

        HudFrame frame = binder.Bind(new HudViewport(1280, 720), dead);

        Assert.True(frame.Get(HudElementIds.DeathNotice).IsVisible);
        Assert.Equal(0, frame.Get(HudElementIds.HealthBar).FillPermille);
        Assert.Equal("0/100", frame.Get(HudElementIds.HealthBar).Text);
    }

    [Fact]
    public void Binder_ResolvesStaticTextThroughTheContentResolver()
    {
        var runner = new HudRuntime(HudDocuments.Classic);
        var binder = new HudBinder(
            runner,
            UiThemes.Dark,
            resolveText: key => "loc:" + key.Value);

        HudFrame frame = binder.Bind(new HudViewport(1280, 720), HudViewState.Empty);

        Assert.Equal("loc:hud.button.inventory", frame.Get(HudElementIds.InventoryButton).Text);
    }

    [Fact]
    public void Binder_CapsTheRenderedChatHistory()
    {
        var binder = new HudBinder(new HudRuntime(HudDocuments.Classic), UiThemes.Dark);
        var chat = ImmutableArray.CreateBuilder<HudChatLine>();
        for (var index = 0; index < 20; index++)
        {
            chat.Add(new HudChatLine(index, HudChatChannel.System, string.Empty, FormattableString.Invariant($"line {index}")));
        }

        HudFrame frame = binder.Bind(
            new HudViewport(1280, 720),
            HudViewState.Empty with { Chat = chat.ToImmutable() });

        string[] lines = frame.Get(HudElementIds.ChatLog).Text.Split('\n');
        Assert.Equal(HudLimits.VisibleChatLines, lines.Length);
        Assert.Equal("line 19", lines[^1]);
    }

    [Fact]
    public void ThemeTextColors_MeetTheContrastFloor()
    {
        UiColor surface = UiThemes.Dark.GetColor(UiThemeTokenNames.Surface);
        UiColor raised = UiThemes.Dark.GetColor(UiThemeTokenNames.SurfaceRaised);

        foreach (UiTextStyle style in UiThemes.Dark.TextStyles)
        {
            if (style.Token == UiThemeTokenNames.StyleHudBar)
            {
                // The bar value is drawn on the colored fill, not on the surface.
                continue;
            }

            double contrast = Math.Min(style.Color.ContrastRatio(surface), style.Color.ContrastRatio(raised));
            Assert.True(contrast >= 4.5, $"Style '{style.Token}' contrast is {contrast:F2}.");
        }

        UiTextStyle bar = UiThemes.Dark.GetTextStyle(UiThemeTokenNames.StyleHudBar);
        Assert.True(bar.Color.ContrastRatio(surface) >= 4.5);
    }

    private static HudDocument Document(params HudElement[] elements) => new()
    {
        Id = "hud.test",
        DesignWidth = 1280,
        DesignHeight = 720,
        Elements = [.. elements],
    };

    private static HudElement Container(
        string id,
        HudSize size,
        string? parent = null) => new()
        {
            Id = new HudElementId(id),
            Parent = new HudElementId(parent),
            Kind = HudElementKind.Container,
            Anchor = HudAnchor.TopLeft,
            Size = size,
        };

    private static HudElement Text(string id, string? parent, HudBindingKind binding) => new()
    {
        Id = new HudElementId(id),
        Parent = new HudElementId(parent),
        Kind = HudElementKind.Text,
        Anchor = HudAnchor.TopLeft,
        Size = HudSize.Fixed(100, 20),
        Binding = binding,
        TextStyleToken = UiThemeTokenNames.StyleBody,
    };

    private static string Describe(HudValidationReport report) =>
        string.Join(
            Environment.NewLine,
            report.Diagnostics.Select(d => FormattableString.Invariant($"{d.Severity} {d.Code} {d.Source}: {d.Message}")));
}
