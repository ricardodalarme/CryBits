using CryBits.Content.Localization;
using CryBits.UI.Theme;
using System.Collections.Immutable;

namespace CryBits.UI.Hud;

/// <summary>
/// The built-in HUD documents.
/// </summary>
/// <remarks>
/// <para>
/// The classic document is authored data, not a view template: it is the default a client uses before a
/// content revision provides its own <see cref="HudDocument"/>. It is laid out on a 1280x720 design
/// surface and scaled to the window, so it makes no assumption about the player's resolution.
/// </para>
/// <para>
/// Localization keys are content keys. The default document's keys are the ones the bootstrap content
/// catalog is expected to define; a missing key renders the key text itself, which keeps the gap visible
/// in QA instead of blanking the HUD.
/// </para>
/// </remarks>
public static class HudDocuments
{
    /// <summary>The classic bottom-left HUD.</summary>
    public static readonly HudDocument Classic = CreateClassic();

    private static HudDocument CreateClassic()
    {
        var root = HudElementIds.Root;

        ImmutableArray<HudElement> elements =
        [
            new HudElement
            {
                Id = root,
                Kind = HudElementKind.Container,
                Anchor = HudAnchor.TopLeft,
                Size = HudSize.Fill,
                ZOrder = 0,
            },
            new HudElement
            {
                Id = HudElementIds.ChatPanel,
                Parent = root,
                Kind = HudElementKind.Container,
                Anchor = HudAnchor.BottomLeft,
                Offset = HudOffset.At(16, -16),
                Size = HudSize.Fixed(460, 180),
                ZOrder = 10,
            },
            new HudElement
            {
                Id = HudElementIds.ChatLog,
                Parent = HudElementIds.ChatPanel,
                Kind = HudElementKind.Text,
                Anchor = HudAnchor.TopLeft,
                Offset = HudOffset.Inset(8, 8),
                Size = HudSize.Fill,
                ZOrder = 11,
                Binding = HudBindingKind.ChatLog,
                TextStyleToken = UiThemeTokenNames.StyleHudChat,
            },
            new HudElement
            {
                Id = HudElementIds.PlayerName,
                Parent = root,
                Kind = HudElementKind.Text,
                Anchor = HudAnchor.TopLeft,
                Offset = HudOffset.At(16, 16),
                Size = HudSize.Fixed(280, 24),
                ZOrder = 20,
                Binding = HudBindingKind.PlayerName,
                TextStyleToken = UiThemeTokenNames.StyleHudName,
            },
            new HudElement
            {
                Id = HudElementIds.PlayerLevelCaption,
                Parent = root,
                Kind = HudElementKind.Text,
                Anchor = HudAnchor.TopLeft,
                Offset = HudOffset.At(16, 44),
                Size = HudSize.Fixed(56, 18),
                ZOrder = 20,
                TextKey = new LocalizationKey("hud.level"),
                TextStyleToken = UiThemeTokenNames.StyleCaption,
            },
            new HudElement
            {
                Id = HudElementIds.PlayerLevel,
                Parent = root,
                Kind = HudElementKind.Text,
                Anchor = HudAnchor.TopLeft,
                Offset = HudOffset.At(72, 44),
                Size = HudSize.Fixed(80, 18),
                ZOrder = 20,
                Binding = HudBindingKind.PlayerLevel,
                TextStyleToken = UiThemeTokenNames.StyleHudValue,
            },
            new HudElement
            {
                Id = HudElementIds.HealthBar,
                Parent = root,
                Kind = HudElementKind.Bar,
                Anchor = HudAnchor.BottomLeft,
                Offset = HudOffset.At(16, -228),
                Size = HudSize.Fixed(300, 20),
                ZOrder = 20,
                Binding = HudBindingKind.Health,
                TextStyleToken = UiThemeTokenNames.StyleHudBar,
            },
            new HudElement
            {
                Id = HudElementIds.ManaBar,
                Parent = root,
                Kind = HudElementKind.Bar,
                Anchor = HudAnchor.BottomLeft,
                Offset = HudOffset.At(16, -204),
                Size = HudSize.Fixed(300, 20),
                ZOrder = 20,
                Binding = HudBindingKind.Mana,
                TextStyleToken = UiThemeTokenNames.StyleHudBar,
            },
            new HudElement
            {
                Id = HudElementIds.ExperienceBar,
                Parent = root,
                Kind = HudElementKind.Bar,
                Anchor = HudAnchor.Bottom,
                Offset = new HudOffset(320, -10, 320, 0),
                Size = new HudSize(0, 6, StretchWidth: true),
                ZOrder = 20,
                Binding = HudBindingKind.Experience,
                TextStyleToken = UiThemeTokenNames.StyleHudBar,
            },
            new HudElement
            {
                Id = HudElementIds.Hotbar,
                Parent = root,
                Kind = HudElementKind.Text,
                Anchor = HudAnchor.Bottom,
                Offset = HudOffset.At(0, -48),
                Size = HudSize.Fixed(560, 26),
                ZOrder = 25,
                Binding = HudBindingKind.Hotbar,
                TextStyleToken = UiThemeTokenNames.StyleHudValue,
            },
            new HudElement
            {
                Id = HudElementIds.TargetName,
                Parent = root,
                Kind = HudElementKind.Text,
                Anchor = HudAnchor.Top,
                Offset = HudOffset.At(0, 16),
                Size = HudSize.Fixed(360, 24),
                ZOrder = 25,
                Visibility = HudVisibility.WhileHasTarget,
                Binding = HudBindingKind.TargetName,
                TextStyleToken = UiThemeTokenNames.StyleHudName,
            },
            new HudElement
            {
                Id = HudElementIds.InventoryButton,
                Parent = root,
                Kind = HudElementKind.Button,
                Anchor = HudAnchor.TopRight,
                Offset = HudOffset.At(-16, 16),
                Size = HudSize.Fixed(128, 30),
                ZOrder = 30,
                TextKey = new LocalizationKey("hud.button.inventory"),
                TextStyleToken = UiThemeTokenNames.StyleBody,
                IsFocusable = true,
            },
            new HudElement
            {
                Id = HudElementIds.SettingsButton,
                Parent = root,
                Kind = HudElementKind.Button,
                Anchor = HudAnchor.TopRight,
                Offset = HudOffset.At(-16, 54),
                Size = HudSize.Fixed(128, 30),
                ZOrder = 30,
                TextKey = new LocalizationKey("hud.button.settings"),
                TextStyleToken = UiThemeTokenNames.StyleBody,
                IsFocusable = true,
            },
            new HudElement
            {
                Id = HudElementIds.DeathNotice,
                Parent = root,
                Kind = HudElementKind.Text,
                Anchor = HudAnchor.Center,
                Offset = HudOffset.Zero,
                Size = HudSize.Fixed(480, 48),
                ZOrder = 40,
                Visibility = HudVisibility.WhileDead,
                TextKey = new LocalizationKey("hud.death"),
                TextStyleToken = UiThemeTokenNames.StyleTitle,
            },
        ];

        return new HudDocument
        {
            Id = "hud.classic",
            Theme = UiThemes.Dark.Id,
            DesignWidth = HudDocument.DefaultDesignWidth,
            DesignHeight = HudDocument.DefaultDesignHeight,
            Elements = elements,
        };
    }
}
