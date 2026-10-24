using CryBits.Core.Ids;

namespace CryBits.UI.Theme;

/// <summary>
/// The stable token names the built-in theme and the views share.
/// </summary>
/// <remarks>
/// The names are constants so the XAML and the document data cannot drift from the theme data with a
/// typo that only shows up at runtime. A content-provided theme may define more tokens; a document that
/// names one the active theme lacks is a validation error, not a silent fallback.
/// </remarks>
public static class UiThemeTokenNames
{
    /// <summary>The application background.</summary>
    public const string Surface = "surface";

    /// <summary>A raised panel over <see cref="Surface"/>.</summary>
    public const string SurfaceRaised = "surface.raised";

    /// <summary>The full-window scrim behind a modal.</summary>
    public const string Scrim = "scrim";

    /// <summary>Primary body text.</summary>
    public const string TextPrimary = "text.primary";

    /// <summary>Secondary text: labels and hints.</summary>
    public const string TextSecondary = "text.secondary";

    /// <summary>Muted text that still meets the contrast floor.</summary>
    public const string TextMuted = "text.muted";

    /// <summary>Error and destructive-action text.</summary>
    public const string TextDanger = "text.danger";

    /// <summary>The accent used for selection and focus.</summary>
    public const string Accent = "accent";

    /// <summary>The health bar fill.</summary>
    public const string Health = "health";

    /// <summary>The mana bar fill.</summary>
    public const string Mana = "mana";

    /// <summary>The experience bar fill.</summary>
    public const string Experience = "experience";

    /// <summary>A divider or window edge.</summary>
    public const string Border = "border";

    /// <summary>No spacing.</summary>
    public const string SpaceNone = "spacing.none";

    /// <summary>Extra-small spacing.</summary>
    public const string SpaceXs = "spacing.xs";

    /// <summary>Small spacing.</summary>
    public const string SpaceSm = "spacing.sm";

    /// <summary>Medium spacing.</summary>
    public const string SpaceMd = "spacing.md";

    /// <summary>Large spacing.</summary>
    public const string SpaceLg = "spacing.lg";

    /// <summary>Extra-large spacing.</summary>
    public const string SpaceXl = "spacing.xl";

    /// <summary>A small corner radius.</summary>
    public const string RadiusSm = "radius.sm";

    /// <summary>A medium corner radius.</summary>
    public const string RadiusMd = "radius.md";

    /// <summary>The window and screen title style.</summary>
    public const string StyleTitle = "title";

    /// <summary>A section heading.</summary>
    public const string StyleHeading = "heading";

    /// <summary>Body text.</summary>
    public const string StyleBody = "body";

    /// <summary>Emphasized body text.</summary>
    public const string StyleBodyStrong = "body.strong";

    /// <summary>Captions and secondary labels.</summary>
    public const string StyleCaption = "caption";

    /// <summary>The local player name on the HUD.</summary>
    public const string StyleHudName = "hud.name";

    /// <summary>A compact HUD value such as level or slot count.</summary>
    public const string StyleHudValue = "hud.value";

    /// <summary>The chat log body.</summary>
    public const string StyleHudChat = "hud.chat";

    /// <summary>The value text drawn over a HUD bar.</summary>
    public const string StyleHudBar = "hud.bar";
}

/// <summary>
/// The built-in theme data.
/// </summary>
/// <remarks>
/// <para>
/// The dark palette is the default. Every text color is chosen to clear the WCAG AA contrast floor
/// of 4.5:1 against <see cref="UiThemeTokenNames.Surface"/> and
/// <see cref="UiThemeTokenNames.SurfaceRaised"/>; a headless test asserts it, so a future palette edit
/// cannot quietly make the HUD unreadable.
/// </para>
/// <para>
/// The theme is immutable static data. It is not a service locator: composition passes it to the
/// screens explicitly, and a content revision may replace it with another <see cref="UiTheme"/>.
/// </para>
/// </remarks>
public static class UiThemes
{
    /// <summary>The default dark theme.</summary>
    public static readonly UiTheme Dark = new(
        new UiThemeId("crybits.dark"),
        [
            new(UiThemeTokenNames.Surface, new UiColor(0x10, 0x10, 0x14)),
            new(UiThemeTokenNames.SurfaceRaised, new UiColor(0x17, 0x17, 0x1D)),
            new(UiThemeTokenNames.Scrim, new UiColor(0x00, 0x00, 0x00, 0xB4)),
            new(UiThemeTokenNames.TextPrimary, new UiColor(0xF4, 0xF4, 0xF5)),
            new(UiThemeTokenNames.TextSecondary, new UiColor(0xC4, 0xC4, 0xCC)),
            new(UiThemeTokenNames.TextMuted, new UiColor(0x9A, 0x9A, 0xA5)),
            new(UiThemeTokenNames.TextDanger, new UiColor(0xFF, 0x8A, 0x8A)),
            new(UiThemeTokenNames.Accent, new UiColor(0x7D, 0xD3, 0xFC)),
            new(UiThemeTokenNames.Health, new UiColor(0x5B, 0xD4, 0x8A)),
            new(UiThemeTokenNames.Mana, new UiColor(0x6C, 0xA9, 0xFF)),
            new(UiThemeTokenNames.Experience, new UiColor(0xF2, 0xC1, 0x4E)),
            new(UiThemeTokenNames.Border, new UiColor(0x34, 0x34, 0x3F)),
        ],
        [
            new(UiThemeTokenNames.SpaceNone, 0),
            new(UiThemeTokenNames.SpaceXs, 4),
            new(UiThemeTokenNames.SpaceSm, 8),
            new(UiThemeTokenNames.SpaceMd, 12),
            new(UiThemeTokenNames.SpaceLg, 20),
            new(UiThemeTokenNames.SpaceXl, 32),
            new(UiThemeTokenNames.RadiusSm, 4),
            new(UiThemeTokenNames.RadiusMd, 8),
        ],
        [
            new(UiThemeTokenNames.StyleTitle, AssetId.Empty, 32, new UiColor(0xF4, 0xF4, 0xF5), IsBold: true),
            new(UiThemeTokenNames.StyleHeading, AssetId.Empty, 22, new UiColor(0xF4, 0xF4, 0xF5), IsBold: true),
            new(UiThemeTokenNames.StyleBody, AssetId.Empty, 14, new UiColor(0xF4, 0xF4, 0xF5)),
            new(UiThemeTokenNames.StyleBodyStrong, AssetId.Empty, 14, new UiColor(0xF4, 0xF4, 0xF5), IsBold: true),
            new(UiThemeTokenNames.StyleCaption, AssetId.Empty, 12, new UiColor(0xC4, 0xC4, 0xCC)),
            new(UiThemeTokenNames.StyleHudName, AssetId.Empty, 15, new UiColor(0xF4, 0xF4, 0xF5), IsBold: true),
            new(UiThemeTokenNames.StyleHudValue, AssetId.Empty, 13, new UiColor(0xC4, 0xC4, 0xCC)),
            new(UiThemeTokenNames.StyleHudChat, AssetId.Empty, 13, new UiColor(0xF4, 0xF4, 0xF5)),
            new(UiThemeTokenNames.StyleHudBar, AssetId.Empty, 11, new UiColor(0x10, 0x10, 0x14), IsBold: true),
        ]);
}
