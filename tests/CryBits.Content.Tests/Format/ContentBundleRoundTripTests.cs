using System.Collections.Immutable;
using CryBits.Content.Format.Bundles;
using CryBits.Content.Format.Serialization;
using CryBits.Core.Hashing;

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
}
