using CryBits.Core.Ids;
using CryBits.Rendering.Assets;

namespace CryBits.Rendering.MonoGame;

/// <summary>
/// Uploads asset images on demand and disposes them when the content revision changes.
/// </summary>
/// <remarks>
/// <para>
/// An upload happens at most once per asset per revision. The cache never creates a texture inside a
/// draw call more than once, never reads pixels back, and never re-uploads a texture that is already
/// resident, so a steady frame performs no GPU allocation.
/// </para>
/// <para>
/// The image source is revision-scoped by construction: the host creates it for the catalog it just
/// activated, then calls <see cref="Activate"/> with the matching revision. The revision is kept for
/// diagnostics and for the cache-hit test; the source is the authority on which bytes exist.
/// </para>
/// </remarks>
public sealed class TextureCache : ITextureCache
{
    private readonly IAssetImageSource _source;
    private readonly ITextureFactory _factory;
    private readonly Dictionary<AssetId, ITextureHandle> _textures = [];

    private ITextureHandle? _white;
    private ContentRevision _revision = ContentRevision.Empty;
    private bool _disposed;

    /// <summary>Creates a cache over an image source and a texture factory.</summary>
    /// <param name="source">The decoded image source of the active revision.</param>
    /// <param name="factory">The upload factory.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="source"/> or <paramref name="factory"/> is <see langword="null"/>.
    /// </exception>
    public TextureCache(IAssetImageSource source, ITextureFactory factory)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(factory);

        _source = source;
        _factory = factory;
    }

    /// <inheritdoc />
    public ContentRevision Revision => _revision;

    /// <summary>The number of uploaded asset textures, excluding the white identity texture.</summary>
    public int Count => _textures.Count;

    /// <inheritdoc />
    public ITextureHandle? Get(AssetId id)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_textures.TryGetValue(id, out ITextureHandle? cached))
        {
            return cached;
        }

        if (!_source.TryGet(id, out AssetImage? image))
        {
            return null;
        }

        ITextureHandle texture = _factory.Create(image);
        _textures.Add(id, texture);
        return texture;
    }

    /// <inheritdoc />
    public ITextureHandle GetWhite()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        return _white ??= _factory.Create(AssetImage.White);
    }

    /// <inheritdoc />
    public void Activate(ContentRevision revision)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_revision == revision)
        {
            return;
        }

        DisposeUploads();
        _revision = revision;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        DisposeUploads();
        _disposed = true;
    }

    private void DisposeUploads()
    {
        foreach (ITextureHandle texture in _textures.Values)
        {
            texture.Dispose();
        }

        _textures.Clear();
        _white?.Dispose();
        _white = null;
    }
}
