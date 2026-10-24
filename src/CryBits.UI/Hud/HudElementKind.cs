namespace CryBits.UI.Hud;

/// <summary>
/// What a HUD element draws.
/// </summary>
/// <remarks>
/// The values are stable: a document authored today keeps its meaning after a new kind is appended. The
/// kind decides which typed value the binder produces and which view control the adapter creates.
/// </remarks>
public enum HudElementKind : byte
{
    /// <summary>A text run bound to a value or a localized key.</summary>
    Text = 0,

    /// <summary>A sprite drawn from a content UI atlas asset.</summary>
    Image = 1,

    /// <summary>A fill bar with an optional overlay value.</summary>
    Bar = 2,

    /// <summary>A focusable, clickable surface that raises a HUD action.</summary>
    Button = 3,

    /// <summary>A layout-only grouping element; it never draws.</summary>
    Container = 4,
}

/// <summary>
/// The nine-point anchor an element hangs from inside its parent.
/// </summary>
/// <remarks>
/// The numeric values are stable and are checked by the validator: a document that carries a value
/// outside <see cref="BottomRight"/> is rejected instead of being clamped into an unexpected corner.
/// The fractions are exact thirds (0, 500, 1000 per mille) so layout stays integer and reproducible.
/// </remarks>
public enum HudAnchor : byte
{
    /// <summary>The top-left corner of the parent.</summary>
    TopLeft = 0,

    /// <summary>The top edge, horizontally centered.</summary>
    Top = 1,

    /// <summary>The top-right corner of the parent.</summary>
    TopRight = 2,

    /// <summary>The left edge, vertically centered.</summary>
    Left = 3,

    /// <summary>The center of the parent.</summary>
    Center = 4,

    /// <summary>The right edge, vertically centered.</summary>
    Right = 5,

    /// <summary>The bottom-left corner of the parent.</summary>
    BottomLeft = 6,

    /// <summary>The bottom edge, horizontally centered.</summary>
    Bottom = 7,

    /// <summary>The bottom-right corner of the parent.</summary>
    BottomRight = 8,
}

/// <summary>
/// The anchor arithmetic, kept as data so the layout engine and the validator agree.
/// </summary>
public static class HudAnchors
{
    /// <summary>The highest defined <see cref="HudAnchor"/> value.</summary>
    public const byte MaxValue = (byte)HudAnchor.BottomRight;

    /// <summary>Returns whether a raw value names a defined anchor.</summary>
    /// <param name="anchor">The value to test.</param>
    /// <returns><see langword="true"/> when the value is defined.</returns>
    public static bool IsDefined(HudAnchor anchor) => (byte)anchor <= MaxValue;

    /// <summary>Gets the horizontal anchor fraction in per mille.</summary>
    /// <param name="anchor">The anchor.</param>
    /// <returns><c>0</c>, <c>500</c>, or <c>1000</c>.</returns>
    public static int HorizontalPermille(HudAnchor anchor) => ((byte)anchor % 3) switch
    {
        0 => 0,
        1 => 500,
        _ => 1000,
    };

    /// <summary>Gets the vertical anchor fraction in per mille.</summary>
    /// <param name="anchor">The anchor.</param>
    /// <returns><c>0</c>, <c>500</c>, or <c>1000</c>.</returns>
    public static int VerticalPermille(HudAnchor anchor) => ((byte)anchor / 3) switch
    {
        0 => 0,
        1 => 500,
        _ => 1000,
    };
}
