using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.UI.Hud;

/// <summary>
/// One element resolved against a view state.
/// </summary>
/// <remarks>
/// The frame is the boundary between the UI model and a toolkit control. A view adapter creates or
/// updates a control for each element id from these values; it never re-reads the document or the view
/// state, and it never changes gameplay state.
/// </remarks>
/// <param name="Id">The stable element id.</param>
/// <param name="Kind">The element kind.</param>
/// <param name="Bounds">The resolved rectangle in viewport pixels.</param>
/// <param name="ZOrder">The paint order.</param>
/// <param name="IsVisible">Whether the element is visible for this state.</param>
/// <param name="Text">The resolved text; empty for a non-text element with no value.</param>
/// <param name="FillPermille">The bar fill in <c>0..1000</c>; zero for a non-bar element.</param>
/// <param name="Image">The content image asset, or <see cref="AssetId.Empty"/> for a themed fill.</param>
/// <param name="Font">
/// The resolved content font asset, or <see cref="AssetId.Empty"/> for the host's default face. A host that
/// rasterizes glyphs from the content font atlas resolves this identity; the current Avalonia control uses the
/// default face until W8-H supplies the atlas renderer.
/// </param>
/// <param name="TextStyleToken">The theme text style token, or empty for a non-text element.</param>
/// <param name="IsFocusable">Whether a button belongs to the keyboard focus order.</param>
public readonly record struct HudElementFrame(
    HudElementId Id,
    HudElementKind Kind,
    HudBounds Bounds,
    int ZOrder,
    bool IsVisible,
    string Text,
    int FillPermille,
    AssetId Image,
    AssetId Font,
    string TextStyleToken,
    bool IsFocusable);

/// <summary>
/// One resolved HUD frame for one view state and viewport.
/// </summary>
/// <remarks>
/// Frames are immutable values rebuilt when the view state changes, not every render tick. The frame is
/// ordered by z-order then id, matching the layout, so a renderer can paint in sequence.
/// </remarks>
public sealed class HudFrame
{
    /// <summary>An empty frame.</summary>
    public static readonly HudFrame Empty = new(HudViewport.Zero, HudBounds.Empty, []);

    private readonly Dictionary<HudElementId, HudElementFrame> _byId;

    /// <summary>Creates a frame.</summary>
    /// <param name="viewport">The viewport the frame was resolved for.</param>
    /// <param name="contentBounds">The letterboxed design surface.</param>
    /// <param name="elements">The resolved elements in paint order.</param>
    public HudFrame(HudViewport viewport, HudBounds contentBounds, ImmutableArray<HudElementFrame> elements)
    {
        Viewport = viewport;
        ContentBounds = contentBounds;
        Elements = elements.IsDefault ? [] : elements;
        _byId = new Dictionary<HudElementId, HudElementFrame>(Elements.Length);
        foreach (var element in Elements)
        {
            _byId[element.Id] = element;
        }
    }

    /// <summary>The viewport the frame was resolved for.</summary>
    public HudViewport Viewport { get; }

    /// <summary>The letterboxed design surface.</summary>
    public HudBounds ContentBounds { get; }

    /// <summary>The resolved elements in paint order.</summary>
    public ImmutableArray<HudElementFrame> Elements { get; }

    /// <summary>Looks up one resolved element by id.</summary>
    /// <param name="id">The element id.</param>
    /// <param name="element">The resolved element, when present.</param>
    /// <returns><see langword="true"/> when the element exists.</returns>
    public bool TryGet(HudElementId id, out HudElementFrame element) => _byId.TryGetValue(id, out element);

    /// <summary>Gets one resolved element by id.</summary>
    /// <param name="id">The element id.</param>
    /// <returns>The resolved element.</returns>
    /// <exception cref="HudElementMissingException">The document does not define the id.</exception>
    public HudElementFrame Get(HudElementId id) =>
        _byId.TryGetValue(id, out HudElementFrame element)
            ? element
            : throw new HudElementMissingException(id, "<frame>");
}
