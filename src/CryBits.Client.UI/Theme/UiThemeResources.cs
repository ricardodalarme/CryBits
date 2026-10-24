using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CryBits.UI.Theme;

namespace CryBits.Client.UI.Theme;

/// <summary>
/// The resource keys the XAML views bind through.
/// </summary>
/// <remarks>
/// Every visual value a view needs comes from a dynamic resource keyed by a theme token. The keys are
/// defined once here, and <see cref="UiThemeResources"/> fills them from <see cref="UiTheme"/> data, so no
/// view hardcodes a color, a font size, or a spacing.
/// </remarks>
public static class UiThemeResourceKeys
{
    /// <summary>The prefix of the brush resources.</summary>
    public const string BrushPrefix = "ui.brush.";

    /// <summary>The prefix of the font-size resources.</summary>
    public const string FontPrefix = "ui.font.";

    /// <summary>The prefix of the spacing resources.</summary>
    public const string SpacePrefix = "ui.space.";

    /// <summary>The prefix of the padding/margin resources.</summary>
    public const string InsetPrefix = "ui.inset.";

    /// <summary>The small corner radius key.</summary>
    public const string CornerSmall = "ui.corner.sm";

    /// <summary>The medium corner radius key.</summary>
    public const string CornerMedium = "ui.corner.md";

    private const string SpacingNamespace = "spacing.";

    /// <summary>Returns the brush key of a color token.</summary>
    /// <param name="token">The color token.</param>
    /// <returns>The resource key.</returns>
    public static string Brush(string token) => BrushPrefix + token;

    /// <summary>Returns the font-size key of a text style token.</summary>
    /// <param name="token">The text style token.</param>
    /// <returns>The resource key.</returns>
    public static string Font(string token) => FontPrefix + token;

    /// <summary>Returns the spacing key of a spacing token.</summary>
    /// <param name="token">The spacing token.</param>
    /// <returns>The resource key, with the theme's <c>spacing.</c> namespace removed.</returns>
    /// <remarks>
    /// A theme token is namespaced (<c>spacing.md</c>) because it shares the namespace with radii and
    /// other spacing-like values. A XAML resource key is not, and every view binds the shorter
    /// <c>ui.space.md</c>. Both sides go through this method, so the theme and the views cannot drift.
    /// </remarks>
    public static string Space(string token) => SpacePrefix + BareSpacingToken(token);

    /// <summary>Returns the inset key of a spacing token.</summary>
    /// <param name="token">The spacing token.</param>
    /// <returns>The resource key, with the theme's <c>spacing.</c> namespace removed.</returns>
    public static string Inset(string token) => InsetPrefix + BareSpacingToken(token);

    private static string BareSpacingToken(string token) =>
        token.StartsWith(SpacingNamespace, StringComparison.Ordinal)
            ? token[SpacingNamespace.Length..]
            : token;
}

/// <summary>
/// Projects a <see cref="UiTheme"/> into Avalonia resources.
/// </summary>
/// <remarks>
/// The projection is one-way and idempotent: applying a theme replaces every theme resource, so a theme
/// swap or a text-scale change is visible everywhere without a view knowing it happened.
/// </remarks>
public static class UiThemeResources
{
    /// <summary>The lowest accepted text scale.</summary>
    public const double MinTextScale = 0.75;

    /// <summary>The highest accepted text scale.</summary>
    public const double MaxTextScale = 2.0;

    /// <summary>Projects a theme into the application resources.</summary>
    /// <param name="application">The application whose resources are replaced.</param>
    /// <param name="theme">The theme to project.</param>
    /// <param name="textScale">The text scale; <c>1.0</c> is the authored size.</param>
    /// <exception cref="ArgumentNullException"><paramref name="application"/> or <paramref name="theme"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="textScale"/> is outside the allowed range.</exception>
    public static void Apply(Application application, UiTheme theme, double textScale = 1.0)
    {
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentOutOfRangeException.ThrowIfLessThan(textScale, MinTextScale);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(textScale, MaxTextScale);

        IResourceDictionary resources = application.Resources;

        foreach (UiColorToken token in theme.Colors)
        {
            resources[UiThemeResourceKeys.Brush(token.Token)] = new SolidColorBrush(ToColor(token.Color));
        }

        foreach (UiSpacingToken token in theme.Spacing)
        {
            resources[UiThemeResourceKeys.Space(token.Token)] = (double)token.Pixels;
            resources[UiThemeResourceKeys.Inset(token.Token)] = new Thickness(token.Pixels);
        }

        resources[UiThemeResourceKeys.CornerSmall] = new CornerRadius(theme.GetSpacing(UiThemeTokenNames.RadiusSm));
        resources[UiThemeResourceKeys.CornerMedium] = new CornerRadius(theme.GetSpacing(UiThemeTokenNames.RadiusMd));

        foreach (UiTextStyle style in theme.TextStyles)
        {
            resources[UiThemeResourceKeys.Font(style.Token)] = Math.Max(1, Math.Round(style.SizePixels * textScale));
        }
    }

    /// <summary>Gets the brush of a color token from the application resources.</summary>
    /// <param name="application">The application.</param>
    /// <param name="token">The color token.</param>
    /// <returns>The brush.</returns>
    /// <exception cref="KeyNotFoundException">The resource is not present.</exception>
    public static IBrush GetBrush(Application application, string token)
    {
        ArgumentNullException.ThrowIfNull(application);

        return application.TryGetResource(UiThemeResourceKeys.Brush(token), null, out object? value)
            && value is IBrush brush
            ? brush
            : throw new KeyNotFoundException(
                FormattableString.Invariant($"The application does not define the brush '{token}'."));
    }

    /// <summary>Converts a UI color to an Avalonia color.</summary>
    /// <param name="color">The UI color.</param>
    /// <returns>The toolkit color.</returns>
    public static Color ToColor(UiColor color) => Color.FromArgb(color.A, color.R, color.G, color.B);
}

/// <summary>
/// Applies appearance changes to the live application resources.
/// </summary>
/// <remarks>
/// The service holds no control reference and no view model reference: it rewrites the application
/// resources, and every view that bound a size through a dynamic resource updates through the normal
/// Avalonia resource invalidation.
/// </remarks>
public sealed class AvaloniaShellAppearance : IShellAppearance
{
    private readonly UiTheme _theme;

    /// <summary>Creates the service.</summary>
    /// <param name="theme">The active theme.</param>
    /// <exception cref="ArgumentNullException"><paramref name="theme"/> is <see langword="null"/>.</exception>
    public AvaloniaShellAppearance(UiTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);

        _theme = theme;
    }

    /// <inheritdoc />
    public double TextScale { get; private set; } = 1.0;

    /// <inheritdoc />
    public void SetTextScale(double scale)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(scale, UiThemeResources.MinTextScale);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(scale, UiThemeResources.MaxTextScale);

        TextScale = scale;

        if (Application.Current is { } application)
        {
            UiThemeResources.Apply(application, _theme, scale);
        }
    }
}
