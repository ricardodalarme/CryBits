using System.Collections.Immutable;
using System.Text;
using CryBits.Content.Format.Bundles;
using CryBits.Content.Format.Hashing;
using CryBits.Content.Format.Serialization;
using CryBits.Core.Hashing;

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

    /// <summary>A corrupted header magic is a bad-magic error at offset zero.</summary>
    [Fact]
    public void Read_rejects_a_bad_header_magic()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        bytes[0] ^= 0xFF;

        var error = AssertError(Read(bytes), ContentBundleErrorCode.BadMagic);

        Assert.Equal(0, error.Offset);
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

        AssertError(Read(bytes), ContentBundleErrorCode.InvalidSectionTable);
    }

    /// <summary>The reserved header field must stay zero.</summary>
    [Fact]
    public void Read_rejects_a_non_zero_reserved_field()
    {
        var bytes = BundleTestData.Clone(ContentBundleWriter.Write(BundleTestData.CreateSample()));
        BundleTestData.PatchU16(bytes, 58, 1);

        AssertError(Read(bytes), ContentBundleErrorCode.InvalidSectionTable);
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

    private static ContentBundleReadResult Read(byte[] bytes) =>
        ContentBundleReader.Read(bytes, BundleTestData.SchemaHash);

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
