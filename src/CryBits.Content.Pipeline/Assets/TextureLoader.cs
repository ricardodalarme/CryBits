using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Core.Hashing;
using SkiaSharp;

namespace CryBits.Content.Pipeline.Assets;

/// <summary>A decoded texture with its source identity.</summary>
/// <param name="Width">The pixel width.</param>
/// <param name="Height">The pixel height.</param>
/// <param name="Rgba">The row-major unmpremultiplied RGBA8888 bytes.</param>
/// <param name="SourceHash">The SHA-256 digest of the source file bytes.</param>
internal readonly record struct LoadedTexture(int Width, int Height, byte[] Rgba, ContentHash SourceHash);

/// <summary>
/// Decodes PNG and JPEG textures through Skia.
/// </summary>
/// <remarks>
/// The source hash always covers the original file bytes, never the decoded pixels, so the identity of
/// an asset follows its authored file even when the atlas layout changes. Pixels are extracted in a
/// fixed RGBA8888, unpremultiplied layout; the decoder never applies a colour-space conversion that
/// depends on the host display profile.
/// </remarks>
internal static class TextureLoader
{
    /// <summary>Decodes one texture file.</summary>
    /// <param name="path">The absolute file path.</param>
    /// <param name="source">The diagnostic source.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns>The decoded texture, or <see langword="null"/> when it cannot be decoded.</returns>
    internal static LoadedTexture? Load(string path, string source, CompileDiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(diagnostics);

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.MissingAssetFile,
                "The texture cannot be read.",
                source,
                "Check that the path is correct and the file is readable."
            );
            return null;
        }

        try
        {
            using var decoded = SKBitmap.Decode(bytes);
            if (decoded is null)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.AssetDecode,
                    "The texture is not a readable PNG or JPEG image.",
                    source,
                    "Replace the file with a valid PNG or JPEG."
                );
                return null;
            }

            if (decoded.Width <= 0 || decoded.Height <= 0)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.EmptyImage,
                    FormattableString.Invariant(
                        $"The texture has unusable dimensions {decoded.Width}x{decoded.Height}."
                    ),
                    source,
                    "Use an image with a positive width and height."
                );
                return null;
            }

            using var converted = decoded.Copy(SKColorType.Rgba8888);
            if (converted is null)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.AssetDecode,
                    "The texture cannot be converted to RGBA8888.",
                    source,
                    "Re-export the image as a standard PNG or JPEG."
                );
                return null;
            }

            var colors = converted.Pixels;
            var rgba = new byte[colors.Length * 4];
            for (var i = 0; i < colors.Length; i++)
            {
                var color = colors[i];
                var offset = i * 4;
                rgba[offset] = color.Red;
                rgba[offset + 1] = color.Green;
                rgba[offset + 2] = color.Blue;
                rgba[offset + 3] = color.Alpha;
            }

            return new LoadedTexture(converted.Width, converted.Height, rgba, ContentHash.From(bytes));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.AssetDecode,
                "The texture cannot be decoded.",
                source,
                "Replace the file with a valid PNG or JPEG."
            );
            return null;
        }
    }
}
