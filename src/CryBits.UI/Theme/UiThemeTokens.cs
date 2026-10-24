namespace CryBits.UI.Theme;

/// <summary>
/// A named color token.
/// </summary>
/// <param name="Token">The stable token name, such as <c>text.primary</c>.</param>
/// <param name="Color">The color the token resolves to.</param>
public readonly record struct UiColorToken(string Token, UiColor Color);

/// <summary>
/// A named spacing token, in device-independent pixels.
/// </summary>
/// <param name="Token">The stable token name, such as <c>spacing.md</c>.</param>
/// <param name="Pixels">The spacing in device-independent pixels; must not be negative.</param>
public readonly record struct UiSpacingToken(string Token, int Pixels);

/// <summary>
/// A named text style: the font asset, size, color, and weight a HUD text element inherits.
/// </summary>
/// <remarks>
/// <para>
/// A style is data. A document names a style token, the theme resolves it, and a view adapter maps the
/// style to a toolkit font. No view hardcodes a size or a color, so a theme swap changes every screen.
/// </para>
/// <para>
/// <see cref="Font"/> is the content font asset identity. <see cref="CryBits.Core.Ids.AssetId.Empty"/>
/// means the host's default UI font, which keeps a theme usable before a content revision is loaded.
/// </para>
/// </remarks>
/// <param name="Token">The stable style token, such as <c>body</c>.</param>
/// <param name="Font">The content font asset, or <see cref="CryBits.Core.Ids.AssetId.Empty"/> for the host default.</param>
/// <param name="SizePixels">The font size in device-independent pixels; must be positive.</param>
/// <param name="Color">The text color.</param>
/// <param name="IsBold">Whether the style asks for a bold face.</param>
public sealed record UiTextStyle(
    string Token,
    CryBits.Core.Ids.AssetId Font,
    int SizePixels,
    UiColor Color,
    bool IsBold = false);
