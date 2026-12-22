using CryBits.Rendering.Assets;
using SkiaSharp;

namespace CryBits.Rendering.Skia;

/// <summary>
/// Uploads decoded asset images into <see cref="SKImage"/> instances.
/// </summary>
/// <remarks>
/// The compiler already produces raw atlas pixels, so no file decoding happens here: the bytes are
/// copied into an RGBA image once and reused for every draw. An alpha-only page is expanded to white
/// with the coverage byte as alpha, which lets a glyph tint work through the normal color filter.
/// </remarks>
public sealed class SkiaImageFactory : ISkiaImageFactory
{
    /// <inheritdoc />
    public ISkiaImageHandle Create(AssetImage image)
    {
        ArgumentNullException.ThrowIfNull(image);

        ReadOnlySpan<byte> pixels = image.Pixels.Span;
        if (image.Format == AssetImageFormat.Alpha8)
        {
            pixels = ExpandAlpha(image, pixels);
        }

        var info = new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        SKImage uploaded = SKImage.FromPixelCopy(info, pixels, image.Width * 4);
        return new SkiaImageHandle(uploaded);
    }

    /// <summary>Expands an alpha-only mask into opaque white pixels with the coverage as alpha.</summary>
    /// <param name="image">The source image.</param>
    /// <param name="pixels">The coverage bytes.</param>
    /// <returns>The RGBA bytes.</returns>
    private static byte[] ExpandAlpha(AssetImage image, ReadOnlySpan<byte> pixels)
    {
        var rgba = new byte[checked(image.Width * image.Height * 4)];
        for (var index = 0; index < pixels.Length; index++)
        {
            int destination = index * 4;
            rgba[destination] = 255;
            rgba[destination + 1] = 255;
            rgba[destination + 2] = 255;
            rgba[destination + 3] = pixels[index];
        }

        return rgba;
    }
}
