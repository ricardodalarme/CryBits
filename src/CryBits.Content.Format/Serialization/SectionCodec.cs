using ZstdSharp;

namespace CryBits.Content.Format.Serialization;

/// <summary>
/// The Zstd codec used for section payloads.
/// </summary>
/// <remarks>
/// Compression is deterministic because the level is fixed and the encoder is a pure function of its
/// input at a given level. Decompression never allocates: the caller passes a destination buffer that
/// was validated against <see cref="ContentBundleFormat.MaxSectionPayloadLength"/> first.
/// </remarks>
internal static class SectionCodec
{
    /// <summary>Compresses a payload at the fixed format level.</summary>
    /// <param name="payload">The uncompressed payload.</param>
    /// <returns>The exact Zstd frame bytes, with no trailing capacity.</returns>
    internal static byte[] Compress(ReadOnlySpan<byte> payload)
    {
        var bound = Compressor.GetCompressBound(payload.Length);
        var buffer = new byte[bound];
        using var compressor = new Compressor(ContentBundleFormat.CompressionLevel);
        var written = compressor.Wrap(payload, buffer);
        return buffer[..written];
    }

    /// <summary>Decompresses a frame into an exact-size destination buffer.</summary>
    /// <param name="decompressor">The reusable decompressor instance for this read.</param>
    /// <param name="source">The Zstd frame bytes.</param>
    /// <param name="destination">The destination buffer, sized to the declared uncompressed length.</param>
    /// <param name="written">The number of bytes the frame decoded to.</param>
    /// <returns><see langword="true"/> when the frame decoded without error.</returns>
    /// <remarks>
    /// Malformed frame data is reported as <see langword="false"/> rather than an exception: a corrupt
    /// bundle is expected input to this codec, not a programming error.
    /// </remarks>
    internal static bool TryDecompress(
        Decompressor decompressor,
        ReadOnlySpan<byte> source,
        Span<byte> destination,
        out int written)
    {
        written = 0;
        try
        {
            written = decompressor.Unwrap(source, destination);
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }
    }
}
