using System.Buffers.Binary;
using CryBits.Content.Bundles;
using CryBits.Content.Hashing;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Serialization;

/// <summary>
/// The fully materialized byte layout of a bundle.
/// </summary>
/// <remarks>
/// <para>
/// Planning happens before any byte is written: sections are compressed, hashed, and assigned
/// offsets, so the total length is known exactly and the writer can fill one buffer without growth,
/// backtracking, or a seekable stream. The same plan feeds all three writer overloads, which is what
/// keeps their output byte-identical.
/// </para>
/// <para>
/// Ordering, uniqueness, and the per-section payload bound are already enforced by the
/// <see cref="ContentBundle"/> constructor, so this class does not repeat those checks; it consumes
/// <see cref="ContentBundle.Sections"/> in its canonical ascending-id order.
/// </para>
/// </remarks>
internal sealed class ContentBundlePlan
{
    private readonly PlannedSection[] _sections;

    private ContentBundlePlan(
        ContentRevision revision,
        ContentHash schemaHash,
        ContentHash merkleRoot,
        PlannedSection[] sections,
        int length
    )
    {
        Revision = revision;
        SchemaHash = schemaHash;
        MerkleRoot = merkleRoot;
        _sections = sections;
        Length = length;
    }

    internal ContentRevision Revision { get; }

    internal ContentHash SchemaHash { get; }

    internal ContentHash MerkleRoot { get; }

    internal int Length { get; }

    /// <summary>Compresses and measures every section of a bundle.</summary>
    /// <param name="bundle">The bundle to plan.</param>
    /// <returns>The immutable byte plan.</returns>
    /// <exception cref="ArgumentException">The bundle exceeds the maximum bundle length.</exception>
    internal static ContentBundlePlan Create(ContentBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        var ordered = bundle.Sections.AsSpan();
        var planned = new PlannedSection[ordered.Length];
        var hashes = new ContentHash[ordered.Length];
        var offset = ContentBundleFormat.HeaderSize + ((long)ordered.Length * ContentBundleFormat.SectionEntrySize);
        long uncompressedTotal = 0;

        for (var i = 0; i < ordered.Length; i++)
        {
            var section = ordered[i];
            var id = (ushort)section.Id;

            uncompressedTotal += section.Payload.Length;
            if (uncompressedTotal > ContentBundleFormat.MaxAggregatePayloadLength)
            {
                throw new ArgumentException(
                    $"The bundle declares {uncompressedTotal} uncompressed payload bytes, above the "
                        + $"maximum of {ContentBundleFormat.MaxAggregatePayloadLength}.",
                    nameof(bundle)
                );
            }

            var compress =
                section.Payload.Length > 0
                && (section.Compress || section.Payload.Length > ContentBundleFormat.CompressionThreshold);
            var stored = compress ? SectionCodec.Compress(section.Payload.Span) : section.Payload.ToArray();
            var hash = ContentHash.From(section.Payload.Span);

            if (offset + stored.Length > ContentBundleFormat.MaxBundleLength)
            {
                throw new ArgumentException(
                    $"The bundle exceeds the maximum length of {ContentBundleFormat.MaxBundleLength} bytes.",
                    nameof(bundle)
                );
            }

            planned[i] = new PlannedSection(
                (ContentSectionId)id,
                section.Version,
                compress,
                stored,
                hash,
                section.Payload.Length,
                offset
            );
            hashes[i] = hash;
            offset += stored.Length;
        }

        if (offset + ContentBundleFormat.FooterSize > ContentBundleFormat.MaxBundleLength)
        {
            throw new ArgumentException(
                $"The bundle exceeds the maximum length of {ContentBundleFormat.MaxBundleLength} bytes.",
                nameof(bundle)
            );
        }

        var merkleRoot = ContentMerkle.Compute(hashes);
        return new ContentBundlePlan(
            bundle.Revision,
            bundle.SchemaHash,
            merkleRoot,
            planned,
            (int)offset + ContentBundleFormat.FooterSize
        );
    }

    /// <summary>Writes the planned bytes into a destination of exactly <see cref="Length"/> bytes.</summary>
    /// <param name="destination">The destination buffer.</param>
    internal void WriteTo(Span<byte> destination)
    {
        WriteHeader(destination);
        WriteSectionTable(destination);
        WritePayloads(destination);
        WriteFooter(destination);
    }

    private void WriteHeader(Span<byte> destination)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(destination, ContentBundleFormat.Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[4..], ContentBundleFormat.CurrentVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[6..], 0);
        SchemaHash.WriteTo(destination.Slice(ContentBundleFormat.SchemaHashOffset, ContentHash.Size));

        // Canonical RFC 9562 byte order: the on-disk bytes are the textual UUID, most significant
        // byte first, not a little-endian reinterpretation of the GUID's first three fields.
        Revision.Value.TryWriteBytes(destination.Slice(ContentBundleFormat.RevisionOffset, 16), bigEndian: true, out _);
        BinaryPrimitives.WriteUInt16LittleEndian(
            destination[ContentBundleFormat.SectionCountOffset..],
            checked((ushort)_sections.Length)
        );
        BinaryPrimitives.WriteUInt16LittleEndian(
            destination[(ContentBundleFormat.SectionCountOffset + sizeof(ushort))..],
            0
        );
        BinaryPrimitives.WriteUInt32LittleEndian(
            destination[ContentBundleFormat.SectionTableOffsetOffset..],
            ContentBundleFormat.HeaderSize
        );
    }

    private void WriteSectionTable(Span<byte> destination)
    {
        for (var i = 0; i < _sections.Length; i++)
        {
            var section = _sections[i];
            var entry = destination.Slice(
                ContentBundleFormat.HeaderSize + (i * ContentBundleFormat.SectionEntrySize),
                ContentBundleFormat.SectionEntrySize
            );

            BinaryPrimitives.WriteUInt16LittleEndian(entry, (ushort)section.Id);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], section.Version);
            BinaryPrimitives.WriteUInt32LittleEndian(
                entry[4..],
                section.Compressed ? ContentBundleFormat.SectionFlagCompressed : 0
            );
            BinaryPrimitives.WriteUInt64LittleEndian(entry[8..], checked((ulong)section.Offset));
            BinaryPrimitives.WriteUInt32LittleEndian(entry[16..], checked((uint)section.Stored.Length));
            BinaryPrimitives.WriteUInt32LittleEndian(entry[20..], checked((uint)section.UncompressedLength));
            section.Hash.WriteTo(entry.Slice(24, ContentHash.Size));
        }
    }

    private void WritePayloads(Span<byte> destination)
    {
        foreach (var section in _sections)
        {
            section.Stored.CopyTo(destination[(int)section.Offset..]);
        }
    }

    private void WriteFooter(Span<byte> destination)
    {
        var footer = destination[^ContentBundleFormat.FooterSize..];
        MerkleRoot.WriteTo(footer);
        BinaryPrimitives.WriteUInt32LittleEndian(footer[ContentHash.Size..], ContentBundleFormat.Magic);
    }

    /// <summary>One section as it will be laid out on disk.</summary>
    /// <param name="Id">The section id.</param>
    /// <param name="Version">The section version.</param>
    /// <param name="Compressed">Whether <paramref name="Stored"/> is a Zstd frame.</param>
    /// <param name="Stored">The bytes written to the bundle.</param>
    /// <param name="Hash">The hash of the uncompressed payload.</param>
    /// <param name="UncompressedLength">The uncompressed payload length.</param>
    /// <param name="Offset">The absolute bundle offset of <paramref name="Stored"/>.</param>
    private readonly record struct PlannedSection(
        ContentSectionId Id,
        ushort Version,
        bool Compressed,
        byte[] Stored,
        ContentHash Hash,
        int UncompressedLength,
        long Offset
    );
}
