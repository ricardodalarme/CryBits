using SkiaSharp;

namespace CryBits.Rendering.Skia;

/// <summary>
/// The <see cref="ISkiaImageHandle"/> view of an uploaded <see cref="SKImage"/>.
/// </summary>
/// <remarks>
/// The image is immutable and shareable until the cache disposes it. Disposing the handle disposes the
/// image exactly once, which is what releases the GPU or heap copy the upload owns.
/// </remarks>
public sealed class SkiaImageHandle : ISkiaImageHandle
{
    private bool _disposed;

    /// <summary>Wraps an uploaded image.</summary>
    /// <param name="image">The image the cache owns.</param>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is <see langword="null"/>.</exception>
    public SkiaImageHandle(SKImage image)
    {
        ArgumentNullException.ThrowIfNull(image);

        Image = image;
    }

    /// <summary>The uploaded image.</summary>
    public SKImage Image { get; }

    /// <inheritdoc />
    public int Width => Image.Width;

    /// <inheritdoc />
    public int Height => Image.Height;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Image.Dispose();
        _disposed = true;
    }
}
