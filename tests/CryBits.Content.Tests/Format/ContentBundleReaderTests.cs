using System.Collections.Immutable;
using System.Text;
using CryBits.Content.Format.Bundles;
using CryBits.Content.Format.Hashing;
using CryBits.Content.Format.Serialization;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Format;

/// <summary>Verifies that every malformed bundle is rejected with a structured error.</summary>
public sealed class ContentBundleReaderTests
{
    private static readonly ContentHash OtherSchemaHash = ContentHash.FromUtf8("crybits.other.schema");

    /// <summary>A bundle shorter than its header is truncated.</summary>
    [Fact]
    public void Read_rejects_a_truncated_header()
    {
        var error = AssertError(Read(ContentBundleWriter.Write(BundleTestData.CreateSample())[..10]), ContentBundleErrorCode.Truncated);

        Assert.Equal(10, error.Offset);
    }

    /// <summary>A bundle whose section table is cut short is truncated.</summary>
    [Fact]
    public void Read_rejects_a_truncated_section_table()
    {
        var bytes = ContentBundleWriter.Write(BundleTestData.CreateSample());

        var error = AssertError(
            Read(bytes[..(ContentBundleFormat.HeaderSize + ContentBundleFormat.SectionEntrySize + 10)]),
            ContentBundleErrorCode.Truncated);

        Assert.Equal(ContentBundleFormat.HeaderSize + ContentBundleFormat.SectionEntrySize + 10, error.Offset);
    }

    /// <summary>A bundle whose last payload is cut short is truncated.</summary>
    [Fact]
    public void Read_rejects_a_truncated_payload()
    {
        var bytes = ContentBundleWriter.Write(BundleTestData.CreateSample());

        AssertError(Read(bytes[..^40]), ContentBundleErrorCode.Truncated);
    }

    /// <summary>Truncating only the footer is truncated, not a magic or Merkle failure.</summary>
    [Fact]
    public void Read_rejects_a_missing_footer()
    {
        var bytes = ContentBundleWriter.Write(ContentBundle.Empty);

        var error = AssertError(
            Read(bytes[..^ContentBundleFormat.FooterSize], ContentHash.Empty),
            ContentBundleErrorCode.Truncated);

        Assert.Equal(ContentBundleFormat.HeaderSize, error.Offset);
    }

    /// <summary>Bytes after the footer are rejected instead of ignored.</summary>
    [Fact]
    public void Read_rejects_trailing_data()
    {
        var bytes = ContentBundleWriter.Write(BundleTestData.CreateSample());
        var extended = new byte[bytes.Length + 1];
        bytes.CopyTo(extended, 0);

        var error = AssertError(Read(extended), ContentBundleErrorCode.TrailingData);

        Assert.Equal(bytes.Length, error.Offset);
    }

    /// <summary>A zero-section bundle with bytes after the footer is trailing data, not a valid empty bundle.</summary>
    [Fact]
    public void Read_rejects_trailing_data_after_an_empty_bundle()
    {
        var bytes = ContentBundleWriter.Write(ContentBundle.Empty);
        var extended = new byte[bytes.Length + 1];
        bytes.CopyTo(extended, 0);

        var error = AssertError(Read(extended, ContentHash.Empty), ContentBundleErrorCode.TrailingData);

        Assert.Equal(bytes.Length, error.Offset);
    }

    /// <summary>A corrupted header magic is a bad-magic error at offset zero.</summary>
    [Fact]
    public void Read_rejects_a_bad_header_magic()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        bytes[0] ^= 0xFF;

        var error = AssertError(Read(bytes), ContentBundleErrorCode.BadMagic);

        Assert.Equal(0, error.Offset);
    }

    /// <summary>A magic stored in the wrong byte order is rejected.</summary>
    [Fact]
    public void Read_rejects_a_byte_swapped_magic()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        BundleTestData.PatchU32(bytes, 0, 0x43424E44);

        AssertError(Read(bytes), ContentBundleErrorCode.BadMagic);
    }

    /// <summary>A corrupted footer magic is a bad-magic error at the footer.</summary>
    [Fact]
    public void Read_rejects_a_bad_footer_magic()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        var footerMagic = BundleTestData.FooterStart(bytes) + ContentHash.Size;
        bytes[footerMagic] ^= 0xFF;

        var error = AssertError(Read(bytes), ContentBundleErrorCode.BadMagic);

        Assert.Equal(footerMagic, error.Offset);
    }

    /// <summary>An unsupported format version is rejected before the table is parsed.</summary>
    [Fact]
    public void Read_rejects_an_unsupported_version()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        BundleTestData.PatchU16(bytes, 4, 2);

        var error = AssertError(Read(bytes), ContentBundleErrorCode.UnsupportedVersion);

        Assert.Equal(4, error.Offset);
    }

    /// <summary>Non-zero header flags are reserved in version 1.</summary>
    [Fact]
    public void Read_rejects_header_flags()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        BundleTestData.PatchU16(bytes, 6, 1);

        var error = AssertError(Read(bytes), ContentBundleErrorCode.InvalidHeader);

        Assert.Equal(6, error.Offset);
    }

    /// <summary>The reserved header field must stay zero.</summary>
    [Fact]
    public void Read_rejects_a_non_zero_reserved_field()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        BundleTestData.PatchU16(bytes, 58, 1);

        var error = AssertError(Read(bytes), ContentBundleErrorCode.InvalidHeader);

        Assert.Equal(58, error.Offset);
    }

    /// <summary>A schema identity the caller does not support is rejected even when the bundle is valid.</summary>
    [Fact]
    public void Read_rejects_a_schema_mismatch()
    {
        var bytes = ContentBundleWriter.Write(BundleTestData.CreateSample());

        var error = AssertError(
            ContentBundleReader.Read(bytes, OtherSchemaHash),
            ContentBundleErrorCode.SchemaMismatch);

        Assert.Equal(ContentBundleFormat.SchemaHashOffset, error.Offset);
    }

    /// <summary>A schema hash field that does not match the expected schema is rejected.</summary>
    [Fact]
    public void Read_rejects_a_corrupt_schema_hash()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        bytes[ContentBundleFormat.SchemaHashOffset] ^= 0xFF;

        AssertError(Read(bytes), ContentBundleErrorCode.SchemaMismatch);
    }

    /// <summary>The section table must start immediately after the header.</summary>
    [Fact]
    public void Read_rejects_a_bad_section_table_offset()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        BundleTestData.PatchU32(bytes, ContentBundleFormat.SectionTableOffsetOffset, 65);

        AssertError(Read(bytes), ContentBundleErrorCode.InvalidSectionTable);
    }

    /// <summary>A repeated section id is a duplicate, not an ordering failure.</summary>
    [Fact]
    public void Read_rejects_a_duplicate_section_id()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        BundleTestData.PatchU16(bytes, BundleTestData.EntryOffset(1), BundleTestData.SectionId(bytes, 0));

        AssertError(Read(bytes), ContentBundleErrorCode.DuplicateSection);
    }

    /// <summary>Section table entries must be sorted by id.</summary>
    [Fact]
    public void Read_rejects_an_unsorted_section_table()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        BundleTestData.PatchU16(bytes, BundleTestData.EntryOffset(1), 0);

        AssertError(Read(bytes), ContentBundleErrorCode.InvalidSectionTable);
    }

    /// <summary>Unknown section flags are rejected.</summary>
    [Fact]
    public void Read_rejects_unknown_section_flags()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        BundleTestData.PatchU32(bytes, BundleTestData.EntryOffset(0) + 4, 2);

        AssertError(Read(bytes), ContentBundleErrorCode.InvalidSectionTable);
    }

    /// <summary>A section offset that breaks payload contiguity is rejected.</summary>
    [Fact]
    public void Read_rejects_a_bad_section_offset()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        var entry = BundleTestData.EntryOffset(1);
        BundleTestData.PatchU64(bytes, entry + 8, (ulong)(BundleTestData.PayloadOffset(bytes, 1) + 1));

        AssertError(Read(bytes), ContentBundleErrorCode.InvalidSectionTable);
    }

    /// <summary>A compressed length that runs past the input is truncated.</summary>
    [Fact]
    public void Read_rejects_a_compressed_length_past_the_input()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(
            BundleTestData.CreateSingle(
                new ContentSection(ContentSectionId.Maps, 1, BundleTestData.Pattern(5000), false))));
        BundleTestData.PatchU32(
            bytes,
            BundleTestData.EntryOffset(0) + 16,
            BundleTestData.CompressedLength(bytes, 0) + 100);

        AssertError(Read(bytes), ContentBundleErrorCode.Truncated);
    }

    /// <summary>An uncompressed section whose two lengths disagree is rejected.</summary>
    [Fact]
    public void Read_rejects_mismatched_lengths()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        var entry = BundleTestData.EntryOffset(1);
        BundleTestData.PatchU32(bytes, entry + 20, BundleTestData.UncompressedLength(bytes, 1) - 1);

        AssertError(Read(bytes), ContentBundleErrorCode.LengthMismatch);
    }

    /// <summary>A compressed section that declares more bytes than it decodes to is rejected.</summary>
    [Fact]
    public void Read_rejects_an_oversized_uncompressed_declaration()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(
            BundleTestData.CreateSingle(
                new ContentSection(ContentSectionId.Maps, 1, BundleTestData.Pattern(5000), false))));
        BundleTestData.PatchU32(
            bytes,
            BundleTestData.EntryOffset(0) + 20,
            BundleTestData.UncompressedLength(bytes, 0) + 1);

        var error = AssertError(Read(bytes), ContentBundleErrorCode.LengthMismatch);

        Assert.Equal(BundleTestData.PayloadOffset(bytes, 0), error.Offset);
    }

    /// <summary>A compressed section that declares fewer bytes than it decodes to is rejected.</summary>
    [Fact]
    public void Read_rejects_an_undersized_uncompressed_declaration()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(
            BundleTestData.CreateSingle(
                new ContentSection(ContentSectionId.Maps, 1, BundleTestData.Pattern(5000), false))));
        BundleTestData.PatchU32(
            bytes,
            BundleTestData.EntryOffset(0) + 20,
            BundleTestData.UncompressedLength(bytes, 0) - 1);

        AssertError(Read(bytes), ContentBundleErrorCode.DecompressionFailed);
    }

    /// <summary>A payload that does not match its recorded hash is rejected.</summary>
    [Fact]
    public void Read_rejects_a_payload_hash_mismatch()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        var payloadOffset = BundleTestData.PayloadOffset(bytes, 1);
        bytes[payloadOffset] ^= 0xFF;

        var error = AssertError(Read(bytes), ContentBundleErrorCode.HashMismatch);

        Assert.Equal(payloadOffset, error.Offset);
    }

    /// <summary>A recorded section hash that does not match the payload is rejected.</summary>
    [Fact]
    public void Read_rejects_a_recorded_hash_mismatch()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        bytes[BundleTestData.EntryOffset(1) + 24] ^= 0xFF;

        AssertError(Read(bytes), ContentBundleErrorCode.HashMismatch);
    }

    /// <summary>A Merkle root that does not seal the table is rejected.</summary>
    [Fact]
    public void Read_rejects_a_merkle_mismatch()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        var footer = BundleTestData.FooterStart(bytes);
        bytes[footer] ^= 0xFF;

        var error = AssertError(Read(bytes), ContentBundleErrorCode.MerkleMismatch);

        Assert.Equal(footer, error.Offset);
    }

    /// <summary>Payload bytes that are not a Zstd frame are a decompression failure.</summary>
    [Fact]
    public void Read_rejects_invalid_zstd_data()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        var offset = BundleTestData.PayloadOffset(bytes, 0);
        var length = checked((int)BundleTestData.CompressedLength(bytes, 0));
        bytes.AsSpan(offset, length).Clear();

        var error = AssertError(Read(bytes), ContentBundleErrorCode.DecompressionFailed);

        Assert.Equal(offset, error.Offset);
    }

    /// <summary>
    /// A table that declares a huge uncompressed length is rejected before any buffer of that size is
    /// allocated, so a corrupt bundle cannot exhaust memory.
    /// </summary>
    [Fact]
    public void Read_rejects_a_large_section_length_without_allocating()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        BundleTestData.PatchU32(bytes, BundleTestData.EntryOffset(0) + 20, uint.MaxValue);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = Read(bytes);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        AssertError(result, ContentBundleErrorCode.LengthMismatch);
        Assert.True(
            allocated < 16 * 1024 * 1024,
            $"A rejected large length allocated {allocated} bytes.");
    }

    /// <summary>
    /// A table whose declared uncompressed lengths add up past the aggregate cap is rejected before a
    /// single payload buffer is allocated, closing the decompression amplification path.
    /// </summary>
    [Fact]
    public void Read_rejects_an_aggregate_declaration_above_the_cap()
    {
        var perSection = (uint)ContentBundleFormat.MaxSectionPayloadLength;
        var sectionCount = (int)((ContentBundleFormat.MaxAggregatePayloadLength / perSection) + 1);
        var stored = new byte[] { 0x28, 0xB5, 0x2F, 0xFD };
        var zeroHash = ContentHash.From(stored);

        var sections = new BundleTestData.SyntheticSection[sectionCount];
        for (var i = 0; i < sectionCount; i++)
        {
            sections[i] = new BundleTestData.SyntheticSection(
                (ushort)(i + 1),
                ContentBundleFormat.SectionFlagCompressed,
                stored,
                perSection,
                zeroHash);
        }

        var bytes = BundleTestData.BuildSynthetic(sections);
        Assert.True(bytes.Length < 16 * 1024);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = Read(bytes);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        var error = AssertError(result, ContentBundleErrorCode.LengthMismatch);
        Assert.Contains("decompressed payload", error.Message, StringComparison.Ordinal);
        Assert.True(
            allocated < 16 * 1024 * 1024,
            $"A rejected aggregate declaration allocated {allocated} bytes.");
    }

    /// <summary>
    /// An uncompressed section longer than the compression threshold is non-canonical: the writer
    /// would always have compressed it.
    /// </summary>
    [Fact]
    public void Read_rejects_a_non_canonical_uncompressed_section()
    {
        var payload = BundleTestData.Pattern(ContentBundleFormat.CompressionThreshold + 1);
        var bytes = BundleTestData.BuildSynthetic(
            BundleTestData.SyntheticSection.Create(
                (ushort)ContentSectionId.Maps,
                0,
                payload,
                (uint)payload.Length));

        var error = AssertError(Read(bytes), ContentBundleErrorCode.LengthMismatch);

        Assert.Contains("compression threshold", error.Message, StringComparison.Ordinal);
    }

    /// <summary>A non-empty bundle with the empty revision is a state the writer cannot produce.</summary>
    [Fact]
    public void Read_rejects_a_non_empty_bundle_with_an_empty_revision()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        BundleTestData.PatchRevision(bytes, Guid.Empty);

        var error = AssertError(Read(bytes), ContentBundleErrorCode.InvalidHeader);

        Assert.Equal(ContentBundleFormat.RevisionOffset, error.Offset);
    }

    /// <summary>A section count above the real table is truncated.</summary>
    [Fact]
    public void Read_rejects_a_section_count_above_the_table()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        BundleTestData.PatchU16(bytes, ContentBundleFormat.SectionCountOffset, 5);

        var error = AssertError(Read(bytes), ContentBundleErrorCode.Truncated);

        Assert.Equal(bytes.Length, error.Offset);
    }

    /// <summary>A section count below the real table breaks the payload contiguity the table declares.</summary>
    [Fact]
    public void Read_rejects_a_section_count_below_the_table()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        BundleTestData.PatchU16(bytes, ContentBundleFormat.SectionCountOffset, 1);

        AssertError(Read(bytes), ContentBundleErrorCode.InvalidSectionTable);
    }

    /// <summary>An unknown section id is preserved with its payload and version.</summary>
    [Fact]
    public void Read_preserves_an_unknown_section()
    {
        var unknownId = (ContentSectionId)4242;
        var payload = Encoding.UTF8.GetBytes("future-section");
        var bundle = BundleTestData.CreateSingle(new ContentSection(unknownId, 9, payload, false));

        var result = Read(ContentBundleWriter.Write(bundle));

        Assert.True(result.Success);
        var section = Assert.Single(Assert.IsType<ContentBundle>(result.Bundle).Sections);
        Assert.Equal(unknownId, section.Id);
        Assert.Equal(9, section.Version);
        Assert.Equal(payload, section.Payload.ToArray());
    }

    /// <summary>An unknown section still participates in the Merkle root.</summary>
    [Fact]
    public void Read_unknown_sections_participate_in_the_merkle_root()
    {
        var known = new ContentSection(
            ContentSectionId.Rules,
            1,
            "known"u8.ToArray(),
            false);
        var unknown = new ContentSection((ContentSectionId)4242, 9, "unknown"u8.ToArray(), false);
        var bundle = new ContentBundle(
            BundleTestData.Revision,
            BundleTestData.SchemaHash,
            ImmutableArray.Create(known, unknown));

        var bytes = ContentBundleWriter.Write(bundle);
        var footer = BundleTestData.FooterStart(bytes);

        var onlyKnown = new byte[ContentHash.Size];
        ContentHash.From(known.Payload.Span).WriteTo(onlyKnown);

        var rootWithoutUnknown = new byte[ContentHash.Size];
        ContentMerkle.ComputeDigest(onlyKnown).WriteTo(rootWithoutUnknown);

        Assert.NotEqual(rootWithoutUnknown, bytes.AsSpan(footer, ContentHash.Size).ToArray());

        var allHashes = new byte[2 * ContentHash.Size];
        ContentHash.From(known.Payload.Span).WriteTo(allHashes);
        ContentHash.From(unknown.Payload.Span).WriteTo(allHashes.AsSpan(ContentHash.Size));

        var expectedRoot = new byte[ContentHash.Size];
        ContentMerkle.ComputeDigest(allHashes).WriteTo(expectedRoot);

        Assert.Equal(expectedRoot, bytes.AsSpan(footer, ContentHash.Size).ToArray());
    }

    /// <summary>The empty bundle is valid: empty revision, empty schema, no sections.</summary>
    [Fact]
    public void Read_accepts_the_empty_bundle()
    {
        var bytes = ContentBundleWriter.Write(ContentBundle.Empty);

        var result = ContentBundleReader.Read(bytes, ContentHash.Empty);

        Assert.True(result.Success);
        var bundle = Assert.IsType<ContentBundle>(result.Bundle);
        Assert.Empty(bundle.Sections);
        Assert.Equal(ContentRevision.Empty, bundle.Revision);
        Assert.Equal(ContentHash.Empty, bundle.SchemaHash);
    }

    private static ContentBundleReadResult Read(byte[] bytes) =>
        ContentBundleReader.Read(bytes, BundleTestData.SchemaHash);

    private static ContentBundleReadResult Read(byte[] bytes, ContentHash schemaHash) =>
        ContentBundleReader.Read(bytes, schemaHash);

    private static ContentBundleError AssertError(
        ContentBundleReadResult result,
        ContentBundleErrorCode expected)
    {
        Assert.False(result.Success);
        Assert.Null(result.Bundle);
        Assert.True(result.IsFailure);

        var error = Assert.NotNull(result.Error);
        Assert.Equal(expected, error.Code);
        Assert.NotEmpty(error.Message);

        return error;
    }
}
