using System.Collections.Immutable;

namespace CryBits.UI.Hud;

/// <summary>
/// The viewport a HUD is laid out for, in device-independent pixels.
/// </summary>
/// <remarks>
/// The value is the Avalonia control's arranged size, so DPI scaling is already applied by the toolkit.
/// It is deliberately not a fixed design resolution: a document is authored on a design surface and the
/// layout engine scales it to whatever window and DPI the player has.
/// </remarks>
/// <param name="Width">The viewport width; zero or negative produces an empty layout.</param>
/// <param name="Height">The viewport height; zero or negative produces an empty layout.</param>
public readonly record struct HudViewport(int Width, int Height)
{
    /// <summary>An empty viewport.</summary>
    public static readonly HudViewport Zero = default;

    /// <summary>Converts a toolkit size to integer viewport units.</summary>
    /// <param name="width">The arranged width in device-independent pixels.</param>
    /// <param name="height">The arranged height in device-independent pixels.</param>
    /// <returns>The rounded viewport.</returns>
    public static HudViewport FromSize(double width, double height) =>
        new((int)Math.Round(width), (int)Math.Round(height));

    /// <summary>Returns whether the viewport has no drawable area.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;
}

/// <summary>
/// An integer rectangle in viewport pixels.
/// </summary>
/// <param name="X">The left coordinate.</param>
/// <param name="Y">The top coordinate.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
public readonly record struct HudBounds(int X, int Y, int Width, int Height)
{
    /// <summary>An empty rectangle.</summary>
    public static readonly HudBounds Empty = default;

    /// <summary>The right coordinate.</summary>
    public int Right => X + Width;

    /// <summary>The bottom coordinate.</summary>
    public int Bottom => Y + Height;

    /// <summary>Returns whether the rectangle has no area.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;
}

/// <summary>
/// One laid-out element.
/// </summary>
/// <param name="Element">The authored element.</param>
/// <param name="Bounds">The resolved rectangle in viewport pixels.</param>
/// <param name="Depth">The number of ancestors, used for deterministic ordering and debugging.</param>
public readonly record struct HudLayoutElement(HudElement Element, HudBounds Bounds, int Depth);

/// <summary>
/// The resolved geometry of a document for one viewport.
/// </summary>
/// <remarks>
/// Elements are ordered by z-order, then id, so two layouts of the same document and viewport are
/// sequence-equal and a golden test can compare them.
/// </remarks>
public sealed class HudLayout
{
    /// <summary>An empty layout.</summary>
    public static readonly HudLayout Empty = new(HudViewport.Zero, HudBounds.Empty, []);

    private readonly Dictionary<HudElementId, HudLayoutElement> _byId;

    /// <summary>Creates a layout.</summary>
    /// <param name="viewport">The viewport the layout was computed for.</param>
    /// <param name="contentBounds">The letterboxed design surface inside the viewport.</param>
    /// <param name="elements">The laid-out elements in paint order.</param>
    public HudLayout(
        HudViewport viewport,
        HudBounds contentBounds,
        ImmutableArray<HudLayoutElement> elements)
    {
        Viewport = viewport;
        ContentBounds = contentBounds;
        Elements = elements.IsDefault ? [] : elements;
        _byId = new Dictionary<HudElementId, HudLayoutElement>(Elements.Length);
        foreach (var element in Elements)
        {
            _byId[element.Element.Id] = element;
        }
    }

    /// <summary>The viewport the layout was computed for.</summary>
    public HudViewport Viewport { get; }

    /// <summary>The letterboxed design surface inside the viewport.</summary>
    public HudBounds ContentBounds { get; }

    /// <summary>The elements in paint order.</summary>
    public ImmutableArray<HudLayoutElement> Elements { get; }

    /// <summary>Looks up one laid-out element by id.</summary>
    /// <param name="id">The element id.</param>
    /// <param name="element">The laid-out element, when present.</param>
    /// <returns><see langword="true"/> when the document defines the id.</returns>
    public bool TryGet(HudElementId id, out HudLayoutElement element) => _byId.TryGetValue(id, out element);
}
