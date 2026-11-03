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
/// Reads and structurally validates a PNG or JPEG payload from its header.
/// </summary>
/// <remarks>
/// <para>
/// Import needs the format and the dimensions before any pixel decode, and the editors must not depend
/// on a decoder to answer "what did I import?". Reading the header is a pure parse of the PNG chunk
/// stream or the first JPEG frame header, so it works headless and never trusts a file name or an
/// extension.
/// </para>
/// <para>
/// A payload that merely starts with a plausible signature is not an image. A PNG is accepted only when
/// its chunk stream is complete — a 13-byte <c>IHDR</c>, at least one <c>IDAT</c>, a terminal
/// <c>IEND</c>, and every chunk CRC matches. A JPEG is accepted only when its marker stream is
/// well-formed, carries a frame header, and ends with the end-of-image marker. A truncated payload is
/// therefore rejected at import instead of becoming an asset descriptor with no usable bytes.
/// </para>
/// </remarks>
public static class ImageHeaderReader
{
    private const int PngSignatureLength = 8;
    private const int PngChunkOverhead = 12;
    private const int PngHeaderLength = 13;
    private const int JpegStartOfFrame = 0xC0;
    private const int JpegStartOfScan = 0xDA;

    private static readonly uint[] CrcTable = CreateCrcTable();
    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Reads the format and dimensions of a PNG or JPEG payload.</summary>
    /// <param name="bytes">The image bytes.</param>
    /// <param name="format">The detected format.</param>
    /// <param name="size">The decoded pixel dimensions.</param>
    /// <returns><see langword="true"/> when the payload is a structurally valid supported image.</returns>
    public static bool TryRead(ReadOnlySpan<byte> bytes, out ImageFileFormat format, out ImageSize size)
    {
        format = ImageFileFormat.Unknown;
        size = ImageSize.Empty;

        if (bytes.Length > PngSignatureLength &&
            bytes[..PngSignatureLength].SequenceEqual(PngSignature))
        {
            return TryReadPng(bytes, out format, out size);
        }

        return TryReadJpeg(bytes, out format, out size);
    }

    private static bool TryReadPng(
        ReadOnlySpan<byte> bytes,
        out ImageFileFormat format,
        out ImageSize size)
    {
        format = ImageFileFormat.Unknown;
        size = ImageSize.Empty;

        var offset = PngSignatureLength;
        var sawHeader = false;
        var sawData = false;
        var width = 0;
        var height = 0;

        while (offset + PngChunkOverhead <= bytes.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(bytes[offset..(offset + 4)]);
            if (length < 0 || offset + PngChunkOverhead + length > bytes.Length)
            {
                // A chunk that runs past the payload is the truncated-file case.
                return false;
            }

            var type = bytes[(offset + 4)..(offset + 8)];
            if (!sawHeader)
            {
                if (length != PngHeaderLength || !type.SequenceEqual("IHDR"u8))
                {
                    return false;
                }

                width = BinaryPrimitives.ReadInt32BigEndian(bytes[(offset + 8)..(offset + 12)]);
                height = BinaryPrimitives.ReadInt32BigEndian(bytes[(offset + 12)..(offset + 16)]);
                sawHeader = true;
            }

            var crc = BinaryPrimitives.ReadUInt32BigEndian(
                bytes[(offset + 8 + length)..(offset + PngChunkOverhead + length)]);
            if (Crc32(bytes.Slice(offset + 4, 4 + length)) != crc)
            {
                return false;
            }

            if (type.SequenceEqual("IDAT"u8))
            {
                sawData = true;
            }

            offset += PngChunkOverhead + length;
            if (!type.SequenceEqual("IEND"u8))
            {
                continue;
            }

            return sawData &&
                length == 0 &&
                offset == bytes.Length &&
                Complete(ImageFileFormat.Png, width, height, out format, out size);
        }

        return false;
    }

    private static bool TryReadJpeg(
        ReadOnlySpan<byte> bytes,
        out ImageFileFormat format,
        out ImageSize size)
    {
        format = ImageFileFormat.Unknown;
        size = ImageSize.Empty;

        if (bytes.Length < 6 ||
            bytes[0] != 0xFF ||
            bytes[1] != 0xD8 ||
            bytes[^2] != 0xFF ||
            bytes[^1] != 0xD9)
        {
            // A complete JPEG ends with the end-of-image marker; a truncated one does not.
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

    /// <summary>Computes the CRC-32 (IEEE 802.3) of a span, as PNG chunks store it.</summary>
    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in data)
        {
            crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }

        return ~crc;
    }

    private static uint[] CreateCrcTable()
    {
        var table = new uint[256];
        for (var index = 0u; index < table.Length; index++)
        {
            var value = index;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
            }

            table[index] = value;
        }

        return table;
    }
}
