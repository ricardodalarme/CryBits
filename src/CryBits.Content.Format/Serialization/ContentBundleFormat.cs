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
/// These constants are part of the published format. Changing any of them requires a new
/// <see cref="CurrentVersion"/>.
/// </para>
/// </remarks>
public static class ContentBundleFormat
{
    /// <summary>The four ASCII bytes <c>CBND</c> read as a little-endian 32-bit integer.</summary>
    public const uint Magic = 0x43424E44;

    /// <summary>The format version this implementation writes.</summary>
    public const ushort CurrentVersion = 1;

    /// <summary>The size of the fixed header in bytes.</summary>
    public const int HeaderSize = 64;

    /// <summary>The size of one section table entry in bytes.</summary>
    public const int SectionEntrySize = 56;

    /// <summary>The size of the footer in bytes.</summary>
    public const int FooterSize = ContentHash.Size + sizeof(uint);

    /// <summary>The section payload size above which the writer always compresses.</summary>
    public const int CompressionThreshold = 4 * 1024;

    /// <summary>The fixed Zstd compression level used for every compressed section.</summary>
    /// <remarks>
    /// A fixed level keeps output deterministic: the same payload always produces the same bytes.
    /// </remarks>
    public const int CompressionLevel = 3;

    /// <summary>The largest uncompressed section payload the format accepts, in bytes (64 MiB).</summary>
    /// <remarks>
    /// The reader checks this bound before allocating a decompression buffer, so a corrupted table
    /// cannot request an unbounded allocation.
    /// </remarks>
    public const int MaxSectionPayloadLength = 64 * 1024 * 1024;

    /// <summary>The largest bundle the reader accepts, in bytes (512 MiB).</summary>
    public const long MaxBundleLength = 512L * 1024 * 1024;

    /// <summary>The section flags bit that marks a Zstd-compressed payload.</summary>
    public const uint SectionFlagCompressed = 1;

    /// <summary>The mask of every section flag defined by format version 1.</summary>
    public const uint SectionFlagMask = SectionFlagCompressed;

    /// <summary>The offset of the schema hash inside the header.</summary>
    public const int SchemaHashOffset = 8;

    /// <summary>The offset of the content revision inside the header.</summary>
    public const int RevisionOffset = 40;

    /// <summary>The offset of the section count inside the header.</summary>
    public const int SectionCountOffset = 56;

    /// <summary>The offset of the section table offset inside the header.</summary>
    public const int SectionTableOffsetOffset = 60;
}
