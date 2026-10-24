using CryBits.Core.Ids;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.UI.Theme;

/// <summary>
/// An immutable theme: named colors, spacing, and text styles that documents reference by token.
/// </summary>
/// <remarks>
/// <para>
/// A theme is data, not a style sheet. Views never read a literal color or size: they resolve tokens
/// through this type, which keeps a re-themed HUD working without touching a view and lets the headless
/// tests assert contrast and spacing rules on the same values the desktop shell uses.
/// </para>
/// <para>
/// Token names are compared ordinally. Constructing a theme with a duplicate token, a negative spacing,
/// or a non-positive text size is a programmer error and throws; a document that names a token the theme
/// does not define is reported by <see cref="Hud.HudValidator"/> as a structured error.
/// </para>
/// </remarks>
public sealed class UiTheme
{
    private readonly ImmutableArray<UiColorToken> _colors;
    private readonly ImmutableArray<UiSpacingToken> _spacing;
    private readonly ImmutableArray<UiTextStyle> _textStyles;
    private readonly Dictionary<string, UiColor> _byColor;
    private readonly Dictionary<string, int> _bySpacing;
    private readonly Dictionary<string, UiTextStyle> _byStyle;

    /// <summary>Creates a theme.</summary>
    /// <param name="id">The theme identity.</param>
    /// <param name="colors">The color tokens.</param>
    /// <param name="spacing">The spacing tokens.</param>
    /// <param name="textStyles">The text styles.</param>
    /// <exception cref="ArgumentNullException">A collection is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// A token is empty or duplicated, a spacing is negative, or a text size is not positive.
    /// </exception>
    public UiTheme(
        UiThemeId id,
        IEnumerable<UiColorToken> colors,
        IEnumerable<UiSpacingToken> spacing,
        IEnumerable<UiTextStyle> textStyles)
    {
        ArgumentNullException.ThrowIfNull(colors);
        ArgumentNullException.ThrowIfNull(spacing);
        ArgumentNullException.ThrowIfNull(textStyles);

        Id = id;

        var colorBuffer = new List<UiColorToken>();
        _byColor = new Dictionary<string, UiColor>(StringComparer.Ordinal);
        foreach (var token in colors)
        {
            RequireToken(token.Token, nameof(colors));
            if (!_byColor.TryAdd(token.Token, token.Color))
            {
                throw new ArgumentException(
                    FormattableString.Invariant($"The theme repeats the color token '{token.Token}'."),
                    nameof(colors));
            }

            colorBuffer.Add(token);
        }

        var spacingBuffer = new List<UiSpacingToken>();
        _bySpacing = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var token in spacing)
        {
            RequireToken(token.Token, nameof(spacing));
            ArgumentOutOfRangeException.ThrowIfNegative(token.Pixels, nameof(spacing));

            if (!_bySpacing.TryAdd(token.Token, token.Pixels))
            {
                throw new ArgumentException(
                    FormattableString.Invariant($"The theme repeats the spacing token '{token.Token}'."),
                    nameof(spacing));
            }

            spacingBuffer.Add(token);
        }

        var styleBuffer = new List<UiTextStyle>();
        _byStyle = new Dictionary<string, UiTextStyle>(StringComparer.Ordinal);
        foreach (var style in textStyles)
        {
            ArgumentNullException.ThrowIfNull(style, nameof(textStyles));
            RequireToken(style.Token, nameof(textStyles));
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(style.SizePixels, nameof(textStyles));

            if (!_byStyle.TryAdd(style.Token, style))
            {
                throw new ArgumentException(
                    FormattableString.Invariant($"The theme repeats the text style '{style.Token}'."),
                    nameof(textStyles));
            }

            styleBuffer.Add(style);
        }

        _colors = [.. colorBuffer];
        _spacing = [.. spacingBuffer];
        _textStyles = [.. styleBuffer];
    }

    /// <summary>The theme identity.</summary>
    public UiThemeId Id { get; }

    /// <summary>The color tokens in declaration order.</summary>
    public ImmutableArray<UiColorToken> Colors => _colors;

    /// <summary>The spacing tokens in declaration order.</summary>
    public ImmutableArray<UiSpacingToken> Spacing => _spacing;

    /// <summary>The text styles in declaration order.</summary>
    public ImmutableArray<UiTextStyle> TextStyles => _textStyles;

    /// <summary>Gets a color token.</summary>
    /// <param name="token">The token name.</param>
    /// <returns>The resolved color.</returns>
    /// <exception cref="KeyNotFoundException">The token is not defined by the theme.</exception>
    public UiColor GetColor(string token) =>
        _byColor.TryGetValue(token, out UiColor color)
            ? color
            : throw new KeyNotFoundException(
                FormattableString.Invariant($"The theme '{Id}' does not define the color token '{token}'."));

    /// <summary>Attempts to get a color token.</summary>
    /// <param name="token">The token name.</param>
    /// <param name="color">The resolved color, when present.</param>
    /// <returns><see langword="true"/> when the token is defined.</returns>
    public bool TryGetColor(string token, out UiColor color) => _byColor.TryGetValue(token, out color);

    /// <summary>Gets a spacing token.</summary>
    /// <param name="token">The token name.</param>
    /// <returns>The spacing in device-independent pixels.</returns>
    /// <exception cref="KeyNotFoundException">The token is not defined by the theme.</exception>
    public int GetSpacing(string token) =>
        _bySpacing.TryGetValue(token, out int pixels)
            ? pixels
            : throw new KeyNotFoundException(
                FormattableString.Invariant($"The theme '{Id}' does not define the spacing token '{token}'."));

    /// <summary>Attempts to get a spacing token.</summary>
    /// <param name="token">The token name.</param>
    /// <param name="pixels">The spacing, when present.</param>
    /// <returns><see langword="true"/> when the token is defined.</returns>
    public bool TryGetSpacing(string token, out int pixels) => _bySpacing.TryGetValue(token, out pixels);

    /// <summary>Gets a text style.</summary>
    /// <param name="token">The style token.</param>
    /// <returns>The resolved style.</returns>
    /// <exception cref="KeyNotFoundException">The token is not defined by the theme.</exception>
    public UiTextStyle GetTextStyle(string token) =>
        TryGetTextStyle(token, out UiTextStyle? style)
            ? style
            : throw new KeyNotFoundException(
                FormattableString.Invariant($"The theme '{Id}' does not define the text style '{token}'."));

    /// <summary>Attempts to get a text style.</summary>
    /// <param name="token">The style token.</param>
    /// <param name="style">The resolved style, when present.</param>
    /// <returns><see langword="true"/> when the token is defined.</returns>
    public bool TryGetTextStyle(string token, [NotNullWhen(true)] out UiTextStyle? style) =>
        _byStyle.TryGetValue(token, out style);

    /// <summary>The font asset a text element should load, falling back to the style font.</summary>
    /// <param name="elementFont">The element's own font asset, or <see cref="AssetId.Empty"/> to inherit.</param>
    /// <param name="style">The resolved text style.</param>
    /// <returns>The font asset identity to resolve, possibly <see cref="AssetId.Empty"/> for the host default.</returns>
    public static AssetId ResolveFont(AssetId elementFont, UiTextStyle style) =>
        elementFont.IsEmpty ? style.Font : elementFont;

    private static void RequireToken(string token, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ArgumentException("A theme token must carry text.", parameterName);
        }
    }
}
