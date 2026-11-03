using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Rendering.Assets;
using CryBits.Rendering.Text;

namespace CryBits.Client.Composition.Assets;

/// <summary>
/// The content snapshot the client currently renders.
/// </summary>
/// <remarks>
/// The catalog is replaced atomically when the host activates a revision, so a reader sees either the old
/// snapshot or the new one and never a partially updated catalog. The HUD labels, the item resolver, and
/// the assources read it; the revision service owns when it changes.
/// </remarks>
public sealed class ActiveContent
{
    private ContentSnapshot? _snapshot;

    /// <summary>The active snapshot, or <see langword="null"/> before the first activation.</summary>
    public ContentSnapshot? Snapshot => Volatile.Read(ref _snapshot);

    /// <summary>The active revision, or empty.</summary>
    public ContentRevision Revision => Volatile.Read(ref _snapshot)?.Revision ?? ContentRevision.Empty;

    /// <summary>Activates a decoded snapshot.</summary>
    /// <param name="snapshot">The snapshot to publish.</param>
    /// <exception cref="ArgumentNullException"><paramref name="snapshot"/> is <see langword="null"/>.</exception>
    public void Activate(ContentSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Volatile.Write(ref _snapshot, snapshot);
    }

    /// <summary>Resolves an item's localized label from the active revision.</summary>
    /// <param name="item">The item identity.</param>
    /// <returns>The label, or empty when the item or its text is unavailable.</returns>
    public string ResolveItemLabel(ContentId<ItemDefinition> item)
    {
        ContentSnapshot? snapshot = Snapshot;
        if (snapshot is null || !snapshot.Definitions.Items.TryGet(item, out ItemDefinition? definition))
        {
            return string.Empty;
        }

        return snapshot.Localization.TryGet(definition.Name, out string? value) ? value : string.Empty;
    }
}

/// <summary>
/// Resolves HUD and inventory labels from the active content revision.
/// </summary>
/// <remarks>
/// A client that has not activated content returns an empty label rather than an id, so the shell stays
/// readable while the revision loads.
/// </remarks>
public sealed class ContentItemLabelResolver : CryBits.Client.UI.Ports.IItemLabelResolver
{
    private readonly ActiveContent _content;

    /// <summary>Creates the resolver.</summary>
    /// <param name="content">The active content catalog.</param>
    /// <exception cref="ArgumentNullException"><paramref name="content"/> is <see langword="null"/>.</exception>
    public ContentItemLabelResolver(ActiveContent content)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
    }

    /// <inheritdoc />
    public string Resolve(ContentId<ItemDefinition> item) => _content.ResolveItemLabel(item);
}

/// <summary>
/// Supplies decoded asset bitmaps for the active content revision.
/// </summary>
/// <remarks>
/// <para>
/// <b>W8-H placeholder.</b> The decoded asset payloads are not available yet: the content snapshot carries
/// <see cref="AssetDescriptor"/> metadata and hashes, and the asset-byte decoder lands with W9-C. This source
/// therefore answers <see langword="false"/> for every identity and records the request, which lets the
/// renderer and the HUD exercise their missing-asset path without inventing a bitmap.
/// </para>
/// <para>
/// When the decoder lands it implements this same interface and reads from the file store by hash; nothing
/// above the port changes.
/// </para>
/// </remarks>
public sealed class ContentAssetImageSource : IAssetImageSource
{
    private readonly ActiveContent _content;
    private long _misses;

    /// <summary>Creates the source.</summary>
    /// <param name="content">The active content catalog.</param>
    /// <exception cref="ArgumentNullException"><paramref name="content"/> is <see langword="null"/>.</exception>
    public ContentAssetImageSource(ActiveContent content)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
    }

    /// <summary>The number of requests this source could not satisfy.</summary>
    public long Misses => _misses;

    /// <summary>Returns whether an asset is described by the active revision.</summary>
    /// <param name="id">The asset identity.</param>
    /// <returns><see langword="true"/> when the revision names the asset.</returns>
    public bool Contains(AssetId id) =>
        _content.Snapshot is { } snapshot && snapshot.Assets.TryGet(id, out _);

    /// <inheritdoc />
    public bool TryGet(AssetId id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out AssetImage? image)
    {
        _ = _content.Snapshot is { } snapshot && snapshot.Assets.TryGet(id, out _);
        _misses++;
        image = null;
        return false;
    }
}

/// <summary>
/// Looks up the compiled glyph atlas of one font.
/// </summary>
/// <remarks>
/// The atlas is compiled by the content compiler and decoded from a bundle. The port keeps the HUD free of
/// the content format while the host decides which revision's atlas is current.
/// </remarks>
public interface IFontAtlas
{
    /// <summary>Gets the atlas of one font.</summary>
    /// <param name="font">The font asset identity.</param>
    /// <param name="atlas">The atlas, when the revision carries one.</param>
    /// <returns><see langword="true"/> when the atlas is available.</returns>
    bool TryGet(AssetId font, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out FontAtlas? atlas);

    /// <summary>The atlas used when a font cannot be resolved.</summary>
    FontAtlas Fallback { get; }
}

/// <summary>
/// Supplies compiled font atlases from the active content revision.
/// </summary>
/// <remarks>
/// <b>W8-H placeholder.</b> The runtime bundle reader exposes authored UI documents and the asset catalog,
/// but not the compiled glyph tables, so this source starts empty and falls back to
/// <see cref="FontAtlas.Empty"/>. The host registers a real catalog when W9-C decodes the font section; the
/// HUD already resolves text through this port.
/// </remarks>
public sealed class ContentFontAtlasSource : IFontAtlas
{
    private FontAtlasCatalog _catalog = FontAtlasCatalog.Empty;

    /// <summary>Replaces the catalog after a revision activation.</summary>
    /// <param name="catalog">The atlas catalog, or <see langword="null"/> to clear it.</param>
    public void Activate(FontAtlasCatalog? catalog) => _catalog = catalog ?? FontAtlasCatalog.Empty;

    /// <summary>The number of atlases currently registered.</summary>
    public int Count => _catalog.Count;

    /// <inheritdoc />
    public FontAtlas Fallback => FontAtlas.Empty;

    /// <inheritdoc />
    public bool TryGet(AssetId font, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out FontAtlas? atlas) =>
        _catalog.TryGet(font, out atlas);
}
