using CryBits.Content.Format.Bundles;
using CryBits.Content.Format.Serialization;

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
        Assert.Equal(3, bundle.Sections.Length);
        Assert.Equal(ContentSectionId.Assets, bundle.Sections[0].Id);
        Assert.Equal(5000, bundle.Sections[0].Payload.Length);
        Assert.Equal(ContentSectionId.Definitions, bundle.Sections[1].Id);
        Assert.Equal("golden"u8.ToArray(), bundle.Sections[1].Payload.ToArray());
        Assert.Equal(ContentSectionId.Metadata, bundle.Sections[2].Id);
        Assert.Equal(0, bundle.Sections[2].Payload.Length);
    }

    /// <summary>The golden artifact keeps its fixed layout: 64-byte header plus 36-byte footer overhead.</summary>
    [Fact]
    public void Write_golden_bytes_have_the_fixed_header_and_footer()
    {
        var bytes = GoldenBundle.Bytes;
        var table = ContentBundleFormat.HeaderSize +
            (3 * ContentBundleFormat.SectionEntrySize);

        Assert.Equal(ContentBundleFormat.Magic, System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes));
        Assert.Equal(ContentBundleFormat.CurrentVersion, System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4)));
        Assert.Equal((ushort)3, System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(56)));
        Assert.Equal((uint)ContentBundleFormat.HeaderSize, System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(60)));
        Assert.True(bytes.Length > table + ContentBundleFormat.FooterSize);
        Assert.Equal(
            ContentBundleFormat.Magic,
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(
                bytes.AsSpan(bytes.Length - ContentBundleFormat.FooterSize + 32)));
    }
}
