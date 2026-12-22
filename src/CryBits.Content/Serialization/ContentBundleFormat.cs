using CryBits.Core.Hashing;

namespace CryBits.Content.Format.Serialization;

/// <summary>
/// The fixed layout constants of the content bundle format.
/// </summary>
/// <remarks>
/// <para>
/// Every integer in a bundle is little-endian. The layout is fixed for format version 1:
/// a fixed header, the section table, the section payloads in table order, and a fixed footer.
/// There is no padding between any of the regions, so a writer produces exactly one byte sequence
/// for a given bundle.
/// </para>
/// <para>
/// Two fields are deliberately <em>not</em> little-endian words when read as text:
/// </para>
/// <list type="bullet">
/// <item>
/// <description>
/// <see cref="Magic"/> is chosen so the first four on-disk bytes are the ASCII characters
/// <c>C</c>, <c>B</c>, <c>N</c>, <c>D</c>. A little-endian u32 is byte-reversed relative to the
/// textual reading of its hex literal, so the constant is <c>0x444E4243</c>, not
/// <c>0x43424E44</c>.
/// </description>
/// </item>
/// <item>
/// <description>
/// The content revision is a UUID written in the canonical RFC 9562 network byte order — the same
/// order as the textual <c>8-4-4-4-12</c> form, most significant byte first. It is therefore
/// <em>not</em> covered by the little-endian rule that applies to the numeric fields. See
/// <see cref="RevisionOffset"/>.
/// </description>
/// </item>
/// </list>
/// <para>
/// These constants are part of the published format. Changing any of them requires a new
/// <see cref="CurrentVersion"/>.
/// </para>
/// </remarks>
public static class ContentBundleFormat
{
    /// <summary>
    /// The bundle magic as a little-endian 32-bit integer whose on-disk bytes are <c>CBND</c>.
    /// </summary>
    /// <remarks>
    /// Little-endian serialization writes the least significant byte first, so
    /// <c>0x444E4243</c> lands on disk as <c>0x43 'C'</c>, <c>0x42 'B'</c>, <c>0x4E 'N'</c>,
    /// <c>0x44 'D'</c>.
    /// </remarks>
    public const uint Magic = 0x444E4243;

    /// <summary>The format version this implementation writes.</summary>
    public const ushort CurrentVersion = 1;

    /// <summary>The size of the fixed header in bytes.</summary>
    public const int HeaderSize = 64;

    /// <summary>The size of one section table entry in bytes.</summary>
    public const int SectionEntrySize = 56;

    /// <summary>The size of the footer in bytes.</summary>
    public const int FooterSize = ContentHash.Size + sizeof(uint);

    /// <summary>The section payload size above which the writer always compresses.</summary>
    /// <remarks>
    /// The threshold is also a canonical-form rule on read: an uncompressed section longer than this
    /// value is rejected, because the writer would never have produced it.
    /// </remarks>
    public const int CompressionThreshold = 4 * 1024;

    /// <summary>The fixed Zstd compression level used for every compressed section.</summary>
    /// <remarks>
    /// A fixed level keeps output deterministic for one codec implementation: the same payload at the
    /// same level produces the same bytes. See <see cref="SectionCodec"/> for the codec
    /// version caveat.
    /// </remarks>
    public const int CompressionLevel = 3;

    /// <summary>The largest uncompressed section payload the format accepts, in bytes (64 MiB).</summary>
    /// <remarks>
    /// The reader checks this bound before allocating a decompression buffer, so a corrupted table
    /// cannot request an unbounded single allocation.
    /// </remarks>
    public const int MaxSectionPayloadLength = 64 * 1024 * 1024;

    /// <summary>
    /// The largest sum of declared uncompressed section lengths the reader accepts, in bytes
    /// (four times <see cref="MaxBundleLength"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The per-section bound alone does not bound a read: a table may declare up to 65,535 sections
    /// and a tiny Zstd frame can decode to a very large payload. The reader therefore sums the
    /// declared uncompressed lengths of all entries before it allocates or decompresses anything, and
    /// rejects the whole bundle when the sum exceeds this cap. That closes the decompression
    /// amplification path: a small corrupt bundle cannot make the reader materialize gigabytes.
    /// </para>
    /// <para>
    /// The cap is a read-time resource bound, not a writer rule: a legitimate catalog is authored
    /// from real payloads, so its declared sum equals the bytes the caller already holds.
    /// </para>
    /// </remarks>
    public const long MaxAggregatePayloadLength = 4 * MaxBundleLength;

    /// <summary>The largest bundle the reader accepts, in bytes (512 MiB).</summary>
    /// <remarks>
    /// Span input is rejected before it is parsed and stream input is rejected before it is buffered,
    /// so both overloads share one bound.
    /// </remarks>
    public const long MaxBundleLength = 512L * 1024 * 1024;

    /// <summary>The section flags bit that marks a Zstd-compressed payload.</summary>
    public const uint SectionFlagCompressed = 1;

    /// <summary>The mask of every section flag defined by format version 1.</summary>
    public const uint SectionFlagMask = SectionFlagCompressed;

    /// <summary>The offset of the schema hash inside the header.</summary>
    public const int SchemaHashOffset = 8;

    /// <summary>
    /// The offset of the content revision inside the header.
    /// </summary>
    /// <remarks>
    /// The 16 bytes are the canonical RFC 9562 representation of the revision UUID, most significant
    /// byte first, matching its textual form. They are written with
    /// <c>Guid.TryWriteBytes(destination, bigEndian: true, out _)</c> and read with
    /// <c>new Guid(source, bigEndian: true)</c>; reading them as little-endian would silently
    /// byte-swap the first three UUID fields.
    /// </remarks>
    public const int RevisionOffset = 40;

    /// <summary>The offset of the section count inside the header.</summary>
    public const int SectionCountOffset = 56;

    /// <summary>The offset of the section table offset inside the header.</summary>
    public const int SectionTableOffsetOffset = 60;
}
