using CryBits.Core.Ids;
using CryBits.Rendering.Assets;

namespace CryBits.Rendering.Skia;

/// <summary>
/// Uploads decoded asset images on demand and disposes them when the content revision changes.
/// </summary>
/// <remarks>
/// The image source is revision-scoped, exactly like the MonoGame counterpart: the host builds it for
/// the catalog it activated and then calls <see cref="Activate"/> with the matching revision. A
/// steady frame performs no image allocation.
/// </remarks>
public sealed class SkiaImageCache : ISkiaImageCache
{
    private readonly IAssetImageSource _source;
    private readonly ISkiaImageFactory _factory;
    private readonly Dictionary<AssetId, ISkiaImageHandle> _images = [];

    private ISkiaImageHandle? _white;
    private ContentRevision _revision = ContentRevision.Empty;
    private bool _disposed;

    /// <summary>Creates a cache over an image source and an image factory.</summary>
    /// <param name="source">The decoded image source of the active revision.</param>
    /// <param name="factory">The upload factory.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="source"/> or <paramref name="factory"/> is <see langword="null"/>.
    /// </exception>
    public SkiaImageCache(IAssetImageSource source, ISkiaImageFactory factory)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(factory);

        _source = source;
        _factory = factory;
    }

    /// <inheritdoc />
    public ContentRevision Revision => _revision;

    /// <summary>The number of uploaded asset images, excluding the white identity image.</summary>
    public int Count => _images.Count;

    /// <inheritdoc />
    public ISkiaImageHandle? Get(AssetId id)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_images.TryGetValue(id, out ISkiaImageHandle? cached))
        {
            return cached;
        }

        if (!_source.TryGet(id, out AssetImage? image))
        {
            return null;
        }

        ISkiaImageHandle uploaded = _factory.Create(image);
        _images.Add(id, uploaded);
        return uploaded;
    }

    /// <inheritdoc />
    public ISkiaImageHandle GetWhite()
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
        foreach (ISkiaImageHandle image in _images.Values)
        {
            image.Dispose();
        }

        _images.Clear();
        _white?.Dispose();
        _white = null;
    }
}
