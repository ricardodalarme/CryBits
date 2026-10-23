using System.Buffers.Binary;
using CryBits.Content.Format.Bundles;
using CryBits.Content.Format.Serialization;
using CryBits.Core.Hashing;

namespace CryBits.Content.Tests.Format;

/// <summary>Pins the bundle byte layout to a checked-in golden artifact.</summary>
/// <remarks>
/// A failure here means the artifact changed. That is a format change, so it must be accompanied by a
/// new format version and a coordinated reader/writer update, not by regenerating the fixture.
/// </remarks>
public sealed class ContentBundleGoldenTests
{
    /// <summary>The writer reproduces the checked-in golden bytes exactly.</summary>
    [Fact]
    public void Write_reproduces_the_golden_bytes()
    {
        var actual = ContentBundleWriter.Write(GoldenBundle.Create());

        Assert.Equal(GoldenBundle.Bytes, actual);
    }

    /// <summary>The golden bytes read back to the bundle they were written from.</summary>
    [Fact]
    public void Read_accepts_the_golden_bytes()
    {
        var result = ContentBundleReader.Read(GoldenBundle.Bytes, GoldenBundle.SchemaHash);

        Assert.True(result.Success);
        var bundle = Assert.IsType<ContentBundle>(result.Bundle);
        Assert.Equal(GoldenBundle.Revision, bundle.Revision);
        Assert.Equal(GoldenBundle.SchemaHash, bundle.SchemaHash);
        Assert.Equal(4, bundle.Sections.Length);

        Assert.Equal(ContentSectionId.Assets, bundle.Sections[0].Id);
        Assert.Equal(5000, bundle.Sections[0].Payload.Length);
        Assert.True(bundle.Sections[0].Compress);

        Assert.Equal(ContentSectionId.Definitions, bundle.Sections[1].Id);
        Assert.Equal("golden"u8.ToArray(), bundle.Sections[1].Payload.ToArray());

        Assert.Equal(ContentSectionId.Metadata, bundle.Sections[2].Id);
        Assert.Equal(0, bundle.Sections[2].Payload.Length);

        Assert.Equal((ContentSectionId)GoldenBundle.UnknownSectionId, bundle.Sections[3].Id);
        Assert.Equal(9, bundle.Sections[3].Version);
        Assert.Equal(GoldenBundle.UnknownSectionPayload.ToArray(), bundle.Sections[3].Payload.ToArray());
    }

    /// <summary>The golden header and footer carry <c>CBND</c> as literal ASCII bytes.</summary>
    [Fact]
    public void Write_golden_bytes_start_and_end_with_the_CBND_magic()
    {
        var bytes = GoldenBundle.Bytes;
        var footerMagic = bytes.Length - ContentBundleFormat.FooterSize + ContentHash.Size;

        Assert.Equal("CBND"u8.ToArray(), bytes[..4]);
        Assert.Equal("CBND"u8.ToArray(), bytes.AsSpan(footerMagic, 4).ToArray());

        Assert.Equal(
            ContentBundleFormat.Magic,
            BinaryPrimitives.ReadUInt32LittleEndian(bytes));
        Assert.Equal(
            ContentBundleFormat.Magic,
            BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(footerMagic)));
    }

    /// <summary>The golden artifact keeps its fixed layout: 64-byte header plus 36-byte footer overhead.</summary>
    [Fact]
    public void Write_golden_bytes_have_the_fixed_header_and_footer()
    {
        var bytes = GoldenBundle.Bytes;
        var table = ContentBundleFormat.HeaderSize +
            (4 * ContentBundleFormat.SectionEntrySize);

        Assert.Equal(ContentBundleFormat.CurrentVersion, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4)));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(6)));
        Assert.Equal((ushort)4, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(56)));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(58)));
        Assert.Equal((uint)ContentBundleFormat.HeaderSize, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(60)));
        Assert.True(bytes.Length > table + ContentBundleFormat.FooterSize);
    }

    /// <summary>The golden revision is stored in canonical RFC 9562 big-endian UUID byte order.</summary>
    [Fact]
    public void Write_golden_bytes_store_the_revision_big_endian()
    {
        var bytes = GoldenBundle.Bytes;
        var stored = bytes.AsSpan(ContentBundleFormat.RevisionOffset, 16).ToArray();

        Assert.Equal(GoldenBundle.RevisionBytes, stored);

        var written = new byte[16];
        Assert.True(GoldenBundle.Revision.Value.TryWriteBytes(written, bigEndian: true, out var count));
        Assert.Equal(16, count);
        Assert.Equal(written, stored);

        Assert.NotEqual(GoldenBundle.RevisionBytes, GoldenBundle.Revision.Value.ToByteArray());
    }

    /// <summary>The golden section table records the canonical compression decision for every section.</summary>
    [Fact]
    public void Write_golden_bytes_record_canonical_compression_flags()
    {
        var bytes = GoldenBundle.Bytes;

        // Assets: 5000 bytes, above the threshold, compressed automatically.
        Assert.Equal(ContentBundleFormat.SectionFlagCompressed, BundleTestData.SectionFlags(bytes, 0));
        // Definitions: 6 bytes, compressed only because the bundle asked for it.
        Assert.Equal(ContentBundleFormat.SectionFlagCompressed, BundleTestData.SectionFlags(bytes, 1));
        Assert.True(BundleTestData.CompressedLength(bytes, 1) > BundleTestData.UncompressedLength(bytes, 1));
        // Metadata: empty, never compressed.
        Assert.Equal(0u, BundleTestData.SectionFlags(bytes, 2));
        Assert.Equal(0u, BundleTestData.CompressedLength(bytes, 2));
        // Unknown id: small and uncompressed.
        Assert.Equal(0u, BundleTestData.SectionFlags(bytes, 3));
        Assert.Equal(
            (uint)GoldenBundle.UnknownSectionPayload.Length,
            BundleTestData.UncompressedLength(bytes, 3));
    }

    /// <summary>The golden table is ordered by raw section id, including the unknown id.</summary>
    [Fact]
    public void Write_golden_bytes_are_ordered_by_section_id()
    {
        var bytes = GoldenBundle.Bytes;

        Assert.Equal((ushort)ContentSectionId.Assets, BundleTestData.SectionId(bytes, 0));
        Assert.Equal((ushort)ContentSectionId.Definitions, BundleTestData.SectionId(bytes, 1));
        Assert.Equal((ushort)ContentSectionId.Metadata, BundleTestData.SectionId(bytes, 2));
        Assert.Equal(GoldenBundle.UnknownSectionId, BundleTestData.SectionId(bytes, 3));
    }

    /// <summary>Reading the golden artifact and writing it back is byte-identical.</summary>
    [Fact]
    public void Golden_bundle_round_trips_byte_identically()
    {
        var result = ContentBundleReader.Read(GoldenBundle.Bytes, GoldenBundle.SchemaHash);

        Assert.True(result.Success);
        Assert.Equal(GoldenBundle.Bytes, ContentBundleWriter.Write(result.Bundle!));
    }
}
