using System.Buffers.Binary;

namespace CryBits.Editors.Modules.Tilesets;

/// <summary>The image container formats the importer accepts.</summary>
public enum ImageFileFormat
{
    /// <summary>Not a recognized image format.</summary>
    Unknown = 0,

    /// <summary>A PNG container.</summary>
    Png = 1,

    /// <summary>A JPEG container.</summary>
    Jpeg = 2,
}

/// <summary>The pixel dimensions of an image.</summary>
/// <param name="Width">The pixel width.</param>
/// <param name="Height">The pixel height.</param>
public readonly record struct ImageSize(int Width, int Height)
{
    /// <summary>The empty size.</summary>
    public static readonly ImageSize Empty = new(0, 0);
}

/// <summary>
/// Reads the format and dimensions of a PNG or JPEG payload from its header.
/// </summary>
/// <remarks>
/// Import needs the format and the dimensions before any pixel decode, and the editors must not depend
/// on a decoder to answer "what did I import?". Reading the header is a pure, allocation-free parse of
/// the PNG <c>IHDR</c> chunk or the first JPEG frame header, so it works headless and never trusts a
/// file name or an extension.
/// </remarks>
public static class ImageHeaderReader
{
    private const int PngSignatureLength = 8;
    private const int PngMinimumLength = 24;
    private const int JpegStartOfFrame = 0xC0;
    private const int JpegStartOfScan = 0xDA;

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Reads the format and dimensions of a PNG or JPEG payload.</summary>
    /// <param name="bytes">The image bytes.</param>
    /// <param name="format">The detected format.</param>
    /// <param name="size">The decoded pixel dimensions.</param>
    /// <returns><see langword="true"/> when the header is a supported image with positive dimensions.</returns>
    public static bool TryRead(ReadOnlySpan<byte> bytes, out ImageFileFormat format, out ImageSize size)
    {
        format = ImageFileFormat.Unknown;
        size = ImageSize.Empty;

        if (bytes.Length >= PngMinimumLength &&
            bytes[..PngSignatureLength].SequenceEqual(PngSignature) &&
            bytes[12] == (byte)'I' &&
            bytes[13] == (byte)'H' &&
            bytes[14] == (byte)'D' &&
            bytes[15] == (byte)'R')
        {
            var width = BinaryPrimitives.ReadInt32BigEndian(bytes[16..20]);
            var height = BinaryPrimitives.ReadInt32BigEndian(bytes[20..24]);
            return Complete(ImageFileFormat.Png, width, height, out format, out size);
        }

        return TryReadJpeg(bytes, out format, out size);
    }

    private static bool TryReadJpeg(
        ReadOnlySpan<byte> bytes,
        out ImageFileFormat format,
        out ImageSize size)
    {
        format = ImageFileFormat.Unknown;
        size = ImageSize.Empty;

        if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8)
        {
            return false;
        }

        var offset = 2;
        while (offset + 1 < bytes.Length)
        {
            if (bytes[offset] != 0xFF)
            {
                // A JPEG header is a sequence of 0xFF-prefixed markers; anything else is corrupt.
                return false;
            }

            while (offset < bytes.Length && bytes[offset] == 0xFF)
            {
                offset++;
            }

            if (offset >= bytes.Length)
            {
                return false;
            }

            var marker = bytes[offset];
            offset++;

            if (marker == JpegStartOfScan || marker == 0xD9)
            {
                return false;
            }

            if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
            {
                continue;
            }

            if (offset + 2 > bytes.Length)
            {
                return false;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(bytes[offset..(offset + 2)]);
            if (length < 2 || offset + length > bytes.Length)
            {
                return false;
            }

            if (IsStartOfFrame(marker))
            {
                if (length < 7)
                {
                    return false;
                }

                var height = BinaryPrimitives.ReadUInt16BigEndian(bytes[(offset + 3)..(offset + 5)]);
                var width = BinaryPrimitives.ReadUInt16BigEndian(bytes[(offset + 5)..(offset + 7)]);
                return Complete(ImageFileFormat.Jpeg, width, height, out format, out size);
            }

            offset += length;
        }

        return false;
    }

    private static bool IsStartOfFrame(byte marker) =>
        marker is >= JpegStartOfFrame and <= 0xC3
            or 0xC5 or 0xC6 or 0xC7
            or 0xC9 or 0xCA or 0xCB
            or 0xCD or 0xCE or 0xCF;

    private static bool Complete(
        ImageFileFormat detected,
        int width,
        int height,
        out ImageFileFormat format,
        out ImageSize size)
    {
        if (width <= 0 || height <= 0)
        {
            format = ImageFileFormat.Unknown;
            size = ImageSize.Empty;
            return false;
        }

        format = detected;
        size = new ImageSize(width, height);
        return true;
    }
}
