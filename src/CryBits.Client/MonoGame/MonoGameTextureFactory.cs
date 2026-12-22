using CryBits.Rendering.Assets;
using Microsoft.Xna.Framework.Graphics;

namespace CryBits.Rendering.MonoGame;

/// <summary>
/// Uploads decoded asset images into <see cref="Texture2D"/> instances.
/// </summary>
/// <remarks>
/// <para>
/// The factory creates a texture per asset from the compiled atlas page bytes; it does not run the
/// MonoGame content pipeline and does not decode image files. Pixel art is uploaded with no mipmaps,
/// so the batch can sample it with <c>PointClamp</c> without bleeding neighbours.
/// </para>
/// <para>
/// Content pages are stored with straight (unpremultiplied) alpha, while MonoGame's alpha blending
/// expects premultiplied source colors. The upload premultiplies once, which is why a glyph edge does
/// not glow against a dark map. Skia, which blends straight alpha, deliberately does not do this.
/// </para>
/// <para>
/// The graphics device is the only state this type holds. It is safe to reuse one factory for the
/// lifetime of the device; disposal belongs to the cache, which owns the created textures.
/// </para>
/// </remarks>
public sealed class MonoGameTextureFactory : ITextureFactory
{
    private readonly GraphicsDevice _device;

    /// <summary>Creates a factory over a graphics device.</summary>
    /// <param name="device">The device that will own the uploaded textures.</param>
    /// <exception cref="ArgumentNullException"><paramref name="device"/> is <see langword="null"/>.</exception>
    public MonoGameTextureFactory(GraphicsDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);

        _device = device;
    }

    /// <inheritdoc />
    public ITextureHandle Create(AssetImage image)
    {
        ArgumentNullException.ThrowIfNull(image);

        var texture = new Texture2D(_device, image.Width, image.Height, mipmap: false, SurfaceFormat.Color);
        texture.SetData(ToColorBytes(image));
        return new Texture2DHandle(texture);
    }

    /// <summary>Converts an image to the premultiplied RGBA byte layout a <c>Texture2D</c> expects.</summary>
    /// <param name="image">The decoded image.</param>
    /// <returns>The premultiplied RGBA bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The method is public so the byte conversion can be verified without a graphics device. It has no
    /// side effects and allocates one buffer per call; the cache calls it only when it uploads.
    /// </remarks>
    public static byte[] ToColorBytes(AssetImage image)
    {
        ArgumentNullException.ThrowIfNull(image);

        ReadOnlySpan<byte> pixels = image.Pixels.Span;
        var rgba = new byte[checked(image.Width * image.Height * 4)];

        if (image.Format == AssetImageFormat.Rgba8888)
        {
            for (var index = 0; index < pixels.Length; index += 4)
            {
                int alpha = pixels[index + 3];
                rgba[index] = Premultiply(pixels[index], alpha);
                rgba[index + 1] = Premultiply(pixels[index + 1], alpha);
                rgba[index + 2] = Premultiply(pixels[index + 2], alpha);
                rgba[index + 3] = (byte)alpha;
            }

            return rgba;
        }

        // An alpha-only page is a white glyph mask: every channel of a premultiplied white pixel is
        // the coverage value.
        for (var index = 0; index < pixels.Length; index++)
        {
            int alpha = pixels[index];
            int destination = index * 4;
            rgba[destination] = (byte)alpha;
            rgba[destination + 1] = (byte)alpha;
            rgba[destination + 2] = (byte)alpha;
            rgba[destination + 3] = (byte)alpha;
        }

        return rgba;
    }

    private static byte Premultiply(byte channel, int alpha) => (byte)((channel * alpha) / 255);
}
