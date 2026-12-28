namespace CryBits.Rendering.Assets;

/// <summary>The pixel layout of an <see cref="AssetImage"/>.</summary>
public enum AssetImageFormat
{
    /// <summary>Eight bits per channel, red-green-blue-alpha, unpremultiplied.</summary>
    Rgba8888 = 1,

    /// <summary>One byte per pixel, interpreted as coverage for a white glyph or mask.</summary>
    Alpha8 = 2,
}

/// <summary>
/// One decoded, renderer-agnostic asset bitmap: its size, pixel layout, and bytes.
/// </summary>
/// <remarks>
/// <para>
/// The content compiler produces atlas pages as raw pixel bytes, not files, so a backend uploads the
/// image directly without decoding a PNG or reading the disk again. This type is the boundary between
/// content compilation and a renderer: it carries the bytes and the layout, and nothing else.
/// </para>
/// <para>
/// Rows are stored top to bottom and pixels left to right. The bytes are copied on construction, so a
/// caller cannot mutate an image a cache is already holding.
/// </para>
/// </remarks>
public sealed class AssetImage
{
    private readonly byte[] _pixels;

    /// <summary>Creates an asset image.</summary>
    /// <param name="width">The pixel width; must be positive.</param>
    /// <param name="height">The pixel height; must be positive.</param>
    /// <param name="format">The pixel layout.</param>
    /// <param name="pixels">The row-major pixel bytes.</param>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is not positive.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="pixels"/> does not have exactly the length the layout requires.
    /// </exception>
    public AssetImage(int width, int height, AssetImageFormat format, ReadOnlySpan<byte> pixels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        var expected = checked(width * height * BytesPerPixel(format));
        if (pixels.Length != expected)
        {
            throw new ArgumentException(
                FormattableString.Invariant(
                    $"A {width}x{height} {format} image needs {expected} bytes, but {pixels.Length} were supplied."
                ),
                nameof(pixels)
            );
        }

        Width = width;
        Height = height;
        Format = format;
        _pixels = pixels.ToArray();
    }

    /// <summary>The pixel width.</summary>
    public int Width { get; }

    /// <summary>The pixel height.</summary>
    public int Height { get; }

    /// <summary>The pixel layout.</summary>
    public AssetImageFormat Format { get; }

    /// <summary>The row-major pixel bytes.</summary>
    public ReadOnlyMemory<byte> Pixels => _pixels;

    /// <summary>A one-pixel opaque white image, the identity texture for solid fills.</summary>
    public static AssetImage White { get; } = new(1, 1, AssetImageFormat.Rgba8888, [255, 255, 255, 255]);

    /// <summary>Returns the number of bytes one pixel of a layout occupies.</summary>
    /// <param name="format">The layout.</param>
    /// <returns>The bytes per pixel.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="format"/> is unknown.</exception>
    public static int BytesPerPixel(AssetImageFormat format) =>
        format switch
        {
            AssetImageFormat.Rgba8888 => 4,
            AssetImageFormat.Alpha8 => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown asset image format."),
        };
}
