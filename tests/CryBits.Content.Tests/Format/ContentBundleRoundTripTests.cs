using System.Collections.Immutable;
using CryBits.Content.Format.Bundles;
using CryBits.Content.Format.Serialization;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Format;

/// <summary>Verifies that writer output reads back without loss.</summary>
public sealed class ContentBundleRoundTripTests
{
    /// <summary>A single uncompressed section survives a write and read.</summary>
    [Fact]
    public void Read_round_trips_a_single_section()
    {
        var payload = "single-section-payload"u8.ToArray();
        var bundle = BundleTestData.CreateSingle(
            new ContentSection(ContentSectionId.Rules, 2, payload, false));

        var result = ContentBundleReader.Read(
            ContentBundleWriter.Write(bundle),
            BundleTestData.SchemaHash);

        Assert.True(result.Success);
        var read = Assert.IsType<ContentBundle>(result.Bundle);
        Assert.Equal(BundleTestData.Revision, read.Revision);
        Assert.Equal(BundleTestData.SchemaHash, read.SchemaHash);
        var section = Assert.Single(read.Sections);
        Assert.Equal(ContentSectionId.Rules, section.Id);
        Assert.Equal(2, section.Version);
        Assert.Equal(payload, section.Payload.ToArray());
        Assert.False(section.Compress);
    }

    /// <summary>Every known section id round-trips with its version and payload.</summary>
    [Fact]
    public void Read_round_trips_all_sections()
    {
        var sections = ImmutableArray.Create(
            new ContentSection(ContentSectionId.Assets, 1, BundleTestData.Pattern(5000), false),
            new ContentSection(ContentSectionId.Definitions, 2, "definitions"u8.ToArray(), false),
            new ContentSection(ContentSectionId.Maps, 3, BundleTestData.Pattern(17), false),
            new ContentSection(ContentSectionId.Rules, 4, "rules"u8.ToArray(), false),
            new ContentSection(ContentSectionId.Localization, 5, "localization"u8.ToArray(), false),
            new ContentSection(ContentSectionId.UiDocuments, 6, "ui"u8.ToArray(), false),
            new ContentSection(ContentSectionId.Metadata, 7, "metadata"u8.ToArray(), false));

        var bundle = new ContentBundle(BundleTestData.Revision, BundleTestData.SchemaHash, sections);

        var result = ContentBundleReader.Read(
            ContentBundleWriter.Write(bundle),
            BundleTestData.SchemaHash);

        Assert.True(result.Success);
        var read = Assert.IsType<ContentBundle>(result.Bundle);
        Assert.Equal(sections.Length, read.Sections.Length);

        for (var i = 0; i < sections.Length; i++)
        {
            Assert.Equal(sections[i].Id, read.Sections[i].Id);
            Assert.Equal(sections[i].Version, read.Sections[i].Version);
            Assert.Equal(sections[i].Payload.ToArray(), read.Sections[i].Payload.ToArray());
        }
    }

    /// <summary>An empty payload round-trips as an empty payload, not as a compressed frame.</summary>
    [Fact]
    public void Read_round_trips_an_empty_payload()
    {
        var bundle = BundleTestData.CreateSingle(
            new ContentSection(ContentSectionId.Localization, 1, ReadOnlyMemory<byte>.Empty, false));

        var result = ContentBundleReader.Read(
            ContentBundleWriter.Write(bundle),
            BundleTestData.SchemaHash);

        Assert.True(result.Success);
        var section = Assert.Single(Assert.IsType<ContentBundle>(result.Bundle).Sections);
        Assert.Equal(0, section.Payload.Length);
        Assert.False(section.Compress);
    }

    /// <summary>A bundle with no sections round-trips to a header, an empty table, and a footer.</summary>
    [Fact]
    public void Read_round_trips_a_bundle_with_no_sections()
    {
        var bundle = new ContentBundle(
            BundleTestData.Revision,
            BundleTestData.SchemaHash,
            ImmutableArray<ContentSection>.Empty);

        var bytes = ContentBundleWriter.Write(bundle);
        var result = ContentBundleReader.Read(bytes, BundleTestData.SchemaHash);

        Assert.Equal(
            (long)ContentBundleFormat.HeaderSize + ContentBundleFormat.FooterSize,
            bytes.Length);
        Assert.True(result.Success);
        var read = Assert.IsType<ContentBundle>(result.Bundle);
        Assert.Empty(read.Sections);
        Assert.Equal(BundleTestData.Revision, read.Revision);
    }

    /// <summary>The canonical empty bundle round-trips unchanged.</summary>
    [Fact]
    public void Read_round_trips_the_empty_bundle()
    {
        var bytes = ContentBundleWriter.Write(ContentBundle.Empty);

        var result = ContentBundleReader.Read(bytes, ContentHash.Empty);

        Assert.True(result.Success);
        var read = Assert.IsType<ContentBundle>(result.Bundle);
        Assert.Empty(read.Sections);
        Assert.Equal(ContentRevision.Empty, read.Revision);
        Assert.Equal(ContentHash.Empty, read.SchemaHash);
        Assert.Equal(bytes, ContentBundleWriter.Write(read));
    }

    /// <summary>A one-megabyte payload round-trips through the compressed path byte for byte.</summary>
    [Fact]
    public void Read_round_trips_a_one_megabyte_payload()
    {
        var payload = new byte[1024 * 1024];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i % 251);
        }

        var bundle = BundleTestData.CreateSingle(
            new ContentSection(ContentSectionId.Maps, 1, payload, false));

        var bytes = ContentBundleWriter.Write(bundle);

        Assert.Equal(
            ContentBundleFormat.SectionFlagCompressed,
            BundleTestData.SectionFlags(bytes, 0));

        var result = ContentBundleReader.Read(bytes, BundleTestData.SchemaHash);

        Assert.True(result.Success);
        var section = Assert.Single(Assert.IsType<ContentBundle>(result.Bundle).Sections);
        Assert.Equal(payload, section.Payload.ToArray());
    }

    /// <summary>The stream overload produces the same bundle as the span overload.</summary>
    [Fact]
    public void Read_from_a_stream_matches_the_span_overload()
    {
        var bundle = BundleTestData.CreateSample();
        var bytes = ContentBundleWriter.Write(bundle);

        using var stream = new MemoryStream(bytes);
        var fromStream = ContentBundleReader.Read(stream, BundleTestData.SchemaHash);
        var fromSpan = ContentBundleReader.Read(bytes, BundleTestData.SchemaHash);

        Assert.True(fromStream.Success);
        Assert.True(fromSpan.Success);
        Assert.Equal(
            Assert.IsType<ContentBundle>(fromSpan.Bundle).Sections.Length,
            Assert.IsType<ContentBundle>(fromStream.Bundle).Sections.Length);
        Assert.Equal(
            bytes,
            ContentBundleWriter.Write(Assert.IsType<ContentBundle>(fromStream.Bundle)));
    }

    /// <summary>A non-seekable stream is read with the same result as the span overload.</summary>
    [Fact]
    public void Read_from_a_non_seekable_stream_matches_the_span_overload()
    {
        var bytes = ContentBundleWriter.Write(BundleTestData.CreateSample());

        using var stream = BundleTestStreams.NonSeekable(bytes);
        var fromStream = ContentBundleReader.Read(stream, BundleTestData.SchemaHash);
        var fromSpan = ContentBundleReader.Read(bytes, BundleTestData.SchemaHash);

        Assert.True(fromStream.Success);
        Assert.True(fromSpan.Success);
        Assert.Equal(
            Assert.IsType<ContentBundle>(fromSpan.Bundle).Sections.Length,
            Assert.IsType<ContentBundle>(fromStream.Bundle).Sections.Length);
        Assert.Equal(bytes, ContentBundleWriter.Write(Assert.IsType<ContentBundle>(fromStream.Bundle)));
    }

    /// <summary>A seekable stream whose remaining length exceeds the cap is rejected without a read.</summary>
    [Fact]
    public void Read_rejects_an_oversized_seekable_stream_before_reading()
    {
        var stream = BundleTestStreams.OversizedSeekable();

        var result = ContentBundleReader.Read(stream, BundleTestData.SchemaHash);

        Assert.False(result.Success);
        Assert.Equal(ContentBundleErrorCode.LengthMismatch, Assert.NotNull(result.Error).Code);
        Assert.Equal(0, result.Error!.Value.Offset);
        Assert.False(stream.ReadAttempted);
    }

    /// <summary>A non-seekable stream that never ends is stopped at the same cap, at offset zero.</summary>
    [Fact]
    public void Read_rejects_an_endless_non_seekable_stream_at_the_cap()
    {
        var result = ContentBundleReader.Read(BundleTestStreams.Endless(), BundleTestData.SchemaHash);

        Assert.False(result.Success);
        Assert.Equal(ContentBundleErrorCode.LengthMismatch, Assert.NotNull(result.Error).Code);
        Assert.Equal(0, result.Error!.Value.Offset);
        Assert.Contains(
            $"{ContentBundleFormat.MaxBundleLength}",
            result.Error!.Value.Message,
            StringComparison.Ordinal);
    }

    /// <summary>The revision and schema identity survive the round trip exactly.</summary>
    [Fact]
    public void Read_preserves_the_revision_and_schema_identity()
    {
        var bundle = BundleTestData.CreateSample();

        var result = ContentBundleReader.Read(
            ContentBundleWriter.Write(bundle),
            BundleTestData.SchemaHash);

        var read = Assert.IsType<ContentBundle>(result.Bundle);
        Assert.Equal(bundle.Revision.Value, read.Revision.Value);
        Assert.Equal(bundle.SchemaHash, read.SchemaHash);
    }

    /// <summary>
    /// A revision whose bytes differ under a little-endian reading survives the round trip: the header
    /// stores the canonical big-endian UUID, and a byte-swapped read would change the value.
    /// </summary>
    [Fact]
    public void Read_preserves_a_revision_that_is_sensitive_to_byte_order()
    {
        var revision = new ContentRevision(Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"));
        var bundle = new ContentBundle(
            revision,
            BundleTestData.SchemaHash,
            ImmutableArray.Create(
                new ContentSection(ContentSectionId.Rules, 1, "rules"u8.ToArray(), false)));

        var bytes = ContentBundleWriter.Write(bundle);
        var result = ContentBundleReader.Read(bytes, BundleTestData.SchemaHash);

        Assert.True(result.Success);
        Assert.Equal(revision, Assert.IsType<ContentBundle>(result.Bundle).Revision);
        Assert.Equal(
            new byte[]
            {
                0x00, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77,
                0x88, 0x99, 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF,
            },
            bytes.AsSpan(ContentBundleFormat.RevisionOffset, 16).ToArray());
    }
}
