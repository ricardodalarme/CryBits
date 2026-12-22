namespace CryBits.Content.Format.Bundles;

/// <summary>
/// One named payload inside a <see cref="ContentBundle"/>.
/// </summary>
/// <param name="Id">The section identity. The bundle stores sections sorted by this value.</param>
/// <param name="Version">The section payload version, interpreted by the consumer of that section.</param>
/// <param name="Payload">
/// The uncompressed payload bytes. The writer owns compression; a bundle handed to the writer is
/// always uncompressed.
/// </param>
/// <param name="Compress">
/// Requests Zstd compression for this section even when its payload is at or below the automatic
/// compression threshold. Sections above the threshold are compressed regardless of this flag. A
/// reader reports the flag that the bundle actually recorded, so a read section is
/// <see langword="true"/> when its payload was stored compressed.
/// </param>
/// <remarks>
/// The section is a value describing caller-owned memory. Neither the writer nor the reader mutates
/// <paramref name="Payload"/>; the writer only copies and compresses it.
/// </remarks>
public readonly record struct ContentSection(
    ContentSectionId Id,
    ushort Version,
    ReadOnlyMemory<byte> Payload,
    bool Compress);
