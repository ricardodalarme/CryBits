using CryBits.Content.Assets;
using CryBits.UI.Theme;

namespace CryBits.UI.Hud;

/// <summary>
/// A typed HUD document: immutable layout and binding data, never a serialized widget tree.
/// </summary>
/// <remarks>
/// <para>
/// The document is authored against a design surface and laid out for any window size. Elements are a flat
/// list with parent references, which is easy to validate (duplicate ids, unknown parents, cycles) and easy
/// to diff between content revisions. A document carries no toolkit type, no file path, and no translated
/// text.
/// </para>
/// <para>
/// <see cref="Elements"/> is expected to be initialized; a default (uninitialized) array is treated as an
/// empty document by the validator. Use a collection expression, such as <c>Elements = [.. elements]</c>.
/// </para>
/// </remarks>
public sealed record HudDocument
{
    /// <summary>The design-surface width elements are authored against; must be positive.</summary>
    public const int DefaultDesignWidth = 1280;

    /// <summary>The design-surface height elements are authored against; must be positive.</summary>
    public const int DefaultDesignHeight = 720;

    /// <summary>The stable document identity, such as <c>hud.classic</c>.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>The theme the document expects, or <see cref="UiThemeId.Empty"/> for the active theme.</summary>
    public UiThemeId Theme { get; init; } = UiThemeId.Empty;

    /// <summary>The design-surface width in design units.</summary>
    public int DesignWidth { get; init; } = DefaultDesignWidth;

    /// <summary>The design-surface height in design units.</summary>
    public int DesignHeight { get; init; } = DefaultDesignHeight;

    /// <summary>The elements, in authoring order; layout order is decided by z-order.</summary>
    public System.Collections.Immutable.ImmutableArray<HudElement> Elements { get; init; } = [];

    /// <summary>The elements, normalizing an uninitialized array to an empty one.</summary>
    internal System.Collections.Immutable.ImmutableArray<HudElement> SafeElements =>
        Elements.IsDefault ? [] : Elements;
}

/// <summary>
/// The read-only inputs one validation pass needs beyond the document itself.
/// </summary>
/// <remarks>
/// Passing the context explicitly keeps validation deterministic and I/O free: the caller decides which
/// content revision and theme a document is validated against, and the same inputs always produce the same
/// report.
/// </remarks>
/// <param name="Assets">The asset catalog the document's font and image references are resolved against.</param>
/// <param name="Theme">The theme the document's style and color tokens are resolved against.</param>
public sealed record HudValidationContext(AssetCatalog Assets, UiTheme Theme);
