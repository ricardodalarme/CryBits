using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Bundles;
using CryBits.Content.Hashing;
using CryBits.Content.Serialization;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Format;

/// <summary>Verifies the deterministic content bundle writer.</summary>
public sealed class ContentBundleWriterTests
{
    /// <summary>Writing the same bundle twice produces identical bytes.</summary>
    [Fact]
    public void Write_repeated_calls_produce_identical_bytes()
    {
        var bundle = BundleTestData.CreateSample();

        var first = ContentBundleWriter.Write(bundle);
        var second = ContentBundleWriter.Write(bundle);

        Assert.Equal(first, second);
    }

    /// <summary>The array, buffer writer, and stream overloads produce identical bytes.</summary>
    [Fact]
    public void Write_all_overloads_produce_identical_bytes()
    {
        var bundle = BundleTestData.CreateSample();

        var fromArray = ContentBundleWriter.Write(bundle);

        var buffer = new ArrayBufferWriter<byte>();
        ContentBundleWriter.Write(bundle, buffer);

        using var stream = new MemoryStream();
        ContentBundleWriter.Write(bundle, stream);

        Assert.Equal(fromArray, buffer.WrittenSpan.ToArray());
        Assert.Equal(fromArray, stream.ToArray());
    }

    /// <summary>The stream overload writes one complete image even when the stream cannot seek.</summary>
    [Fact]
    public void Write_to_a_non_seekable_stream_produces_the_same_bytes()
    {
        var bundle = BundleTestData.CreateSample();
        var expected = ContentBundleWriter.Write(bundle);

        using var stream = new MemoryStream();
        using (var nonSeekable = new NonSeekableWriteStream(stream))
        {
            ContentBundleWriter.Write(bundle, nonSeekable);
        }

        Assert.Equal(expected, stream.ToArray());
    }

    /// <summary>The constructor canonicalizes section order, so the writer never re-sorts.</summary>
    [Fact]
    public void Write_sorts_sections_by_id()
    {
        var bundle = new ContentBundle(
            BundleTestData.Revision,
            BundleTestData.SchemaHash,
            [
                new ContentSection(ContentSectionId.Metadata, 1, new byte[] { 7 }, false),
                new ContentSection(ContentSectionId.Assets, 1, new byte[] { 1 }, false),
                new ContentSection(ContentSectionId.Definitions, 1, new byte[] { 2 }, false),
            ]
        );

        Assert.Equal(
            new[] { ContentSectionId.Assets, ContentSectionId.Definitions, ContentSectionId.Metadata },
            [.. bundle.Sections.Select(static section => section.Id)]
        );

        var bytes = ContentBundleWriter.Write(bundle);

        Assert.Equal((ushort)ContentSectionId.Assets, BundleTestData.SectionId(bytes, 0));
        Assert.Equal((ushort)ContentSectionId.Definitions, BundleTestData.SectionId(bytes, 1));
        Assert.Equal((ushort)ContentSectionId.Metadata, BundleTestData.SectionId(bytes, 2));
    }

    /// <summary>A bundle cannot be built with two sections of the same id.</summary>
    [Fact]
    public void Write_rejects_duplicate_section_ids()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new ContentBundle(
                BundleTestData.Revision,
                BundleTestData.SchemaHash,
                [
                    new ContentSection(ContentSectionId.Maps, 1, new byte[] { 1 }, false),
                    new ContentSection(ContentSectionId.Maps, 2, new byte[] { 2 }, false),
                ]
            )
        );

        Assert.Contains("repeats content section id", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>A non-empty bundle must carry a real revision; only the empty bundle may be empty.</summary>
    [Fact]
    public void Write_rejects_a_non_empty_bundle_with_an_empty_revision()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new ContentBundle(
                ContentRevision.Empty,
                BundleTestData.SchemaHash,
                [new ContentSection(ContentSectionId.Maps, 1, new byte[] { 1 }, false)]
            )
        );

        Assert.Contains("non-empty content revision", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>The empty bundle is allowed to carry the empty revision and serializes to the minimum image.</summary>
    [Fact]
    public void Write_accepts_the_empty_bundle()
    {
        var bytes = ContentBundleWriter.Write(ContentBundle.Empty);

        Assert.Equal(ContentBundleFormat.HeaderSize + ContentBundleFormat.FooterSize, bytes.Length);
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(56)));
    }

    /// <summary>A payload above the format limit is rejected before any byte is written.</summary>
    [Fact]
    public void Write_rejects_payloads_above_the_format_limit()
    {
        var oversized = new byte[ContentBundleFormat.MaxSectionPayloadLength + 1];

        var exception = Assert.Throws<ArgumentException>(() =>
            new ContentBundle(
                BundleTestData.Revision,
                BundleTestData.SchemaHash,
                [new ContentSection(ContentSectionId.Assets, 1, oversized, false)]
            )
        );

        Assert.Contains("maximum payload length", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>A payload above 4 KiB is compressed at the fixed format level.</summary>
    [Fact]
    public void Write_compresses_sections_above_the_threshold()
    {
        var payload = BundleTestData.Pattern(ContentBundleFormat.CompressionThreshold + 1);

        var bytes = ContentBundleWriter.Write(
            BundleTestData.CreateSingle(new ContentSection(ContentSectionId.Maps, 1, payload, false))
        );

        Assert.Equal(ContentBundleFormat.SectionFlagCompressed, BundleTestData.SectionFlags(bytes, 0));
        Assert.Equal((uint)payload.Length, BundleTestData.UncompressedLength(bytes, 0));
        Assert.True(BundleTestData.CompressedLength(bytes, 0) < payload.Length);
    }

    /// <summary>A payload at the threshold is stored verbatim.</summary>
    [Fact]
    public void Write_stores_sections_at_the_threshold_uncompressed()
    {
        var payload = BundleTestData.Pattern(ContentBundleFormat.CompressionThreshold);

        var bytes = ContentBundleWriter.Write(
            BundleTestData.CreateSingle(new ContentSection(ContentSectionId.Maps, 1, payload, false))
        );

        Assert.Equal(0u, BundleTestData.SectionFlags(bytes, 0));
        Assert.Equal((uint)payload.Length, BundleTestData.CompressedLength(bytes, 0));
        Assert.Equal((uint)payload.Length, BundleTestData.UncompressedLength(bytes, 0));
    }

    /// <summary>An explicit compression request is honored below the threshold.</summary>
    [Fact]
    public void Write_honors_an_explicit_compression_request()
    {
        var bytes = ContentBundleWriter.Write(
            BundleTestData.CreateSingle(new ContentSection(ContentSectionId.Maps, 1, "tiny"u8.ToArray(), true))
        );

        Assert.Equal(ContentBundleFormat.SectionFlagCompressed, BundleTestData.SectionFlags(bytes, 0));
        Assert.Equal(4u, BundleTestData.UncompressedLength(bytes, 0));
        Assert.NotEqual(4u, BundleTestData.CompressedLength(bytes, 0));
    }

    /// <summary>An empty payload is stored verbatim even when compression is requested.</summary>
    [Fact]
    public void Write_never_compresses_an_empty_payload()
    {
        var bytes = ContentBundleWriter.Write(
            BundleTestData.CreateSingle(new ContentSection(ContentSectionId.Maps, 1, ReadOnlyMemory<byte>.Empty, true))
        );

        Assert.Equal(0u, BundleTestData.SectionFlags(bytes, 0));
        Assert.Equal(0u, BundleTestData.CompressedLength(bytes, 0));
    }

    /// <summary>The header carries the format constants, the revision, the schema, and the table offset.</summary>
    [Fact]
    public void Write_emits_the_documented_header()
    {
        var bundle = BundleTestData.CreateSample();
        var bytes = ContentBundleWriter.Write(bundle);

        Assert.Equal(ContentBundleFormat.Magic, BinaryPrimitives.ReadUInt32LittleEndian(bytes));
        Assert.Equal("CBND"u8.ToArray(), bytes[..4]);
        Assert.Equal(ContentBundleFormat.CurrentVersion, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4)));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(6)));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(58)));
        Assert.Equal((uint)ContentBundleFormat.HeaderSize, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(60)));
        Assert.Equal((ushort)bundle.Sections.Length, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(56)));

        var expectedSchema = new byte[ContentHash.Size];
        bundle.SchemaHash.WriteTo(expectedSchema);
        Assert.Equal(expectedSchema, bytes.AsSpan(8, ContentHash.Size).ToArray());

        // RFC 9562 order: most significant byte first, matching the textual UUID.
        var expectedRevision = new byte[16];
        bundle.Revision.Value.TryWriteBytes(expectedRevision, bigEndian: true, out _);
        Assert.Equal(expectedRevision, bytes.AsSpan(40, 16).ToArray());
    }

    /// <summary>The footer seals the section table hashes with the Merkle root.</summary>
    [Fact]
    public void Write_emits_a_merkle_root_over_the_section_hashes()
    {
        var bytes = ContentBundleWriter.Write(BundleTestData.CreateSample());
        var footer = BundleTestData.FooterStart(bytes);

        var hashes = new byte[2 * ContentHash.Size];
        BundleTestData.SectionHash(bytes, 0).CopyTo(hashes, 0);
        BundleTestData.SectionHash(bytes, 1).CopyTo(hashes, ContentHash.Size);

        var expectedRoot = new byte[ContentHash.Size];
        ContentMerkle.ComputeDigest(hashes).WriteTo(expectedRoot);

        Assert.Equal(expectedRoot, bytes.AsSpan(footer, ContentHash.Size).ToArray());
        Assert.Equal(
            ContentBundleFormat.Magic,
            BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(footer + ContentHash.Size))
        );
    }

    /// <summary>A section hash covers the uncompressed payload, not the compressed bytes.</summary>
    [Fact]
    public void Write_hashes_the_uncompressed_payload()
    {
        var payload = BundleTestData.Pattern(5000);
        var bytes = ContentBundleWriter.Write(
            BundleTestData.CreateSingle(new ContentSection(ContentSectionId.Maps, 1, payload, false))
        );

        Assert.True(BundleTestData.CompressedLength(bytes, 0) < payload.Length);

        var expected = new byte[ContentHash.Size];
        ContentHash.From(payload).WriteTo(expected);
        Assert.Equal(expected, BundleTestData.SectionHash(bytes, 0));
    }

    /// <summary>The bundle length is exactly header, table, payloads, and footer.</summary>
    [Fact]
    public void Write_does_not_emit_padding_or_trailing_bytes()
    {
        var bundle = BundleTestData.CreateSample();
        var bytes = ContentBundleWriter.Write(bundle);

        var expected =
            ContentBundleFormat.HeaderSize
            + ((long)bundle.Sections.Length * ContentBundleFormat.SectionEntrySize)
            + BundleTestData.CompressedLength(bytes, 0)
            + BundleTestData.CompressedLength(bytes, 1)
            + ContentBundleFormat.FooterSize;

        Assert.Equal(expected, bytes.Length);
    }

    /// <summary>
    /// Reading a bundle and writing it again reproduces the input bytes: the writer's output is a fixed
    /// point, so a read never silently rewrites a canonical artifact.
    /// </summary>
    [Fact]
    public void Write_after_read_reproduces_the_input_bytes()
    {
        var bundle = BundleTestData.CreateSample();
        var bytes = ContentBundleWriter.Write(bundle);

        var read = ContentBundleReader.Read(bytes, BundleTestData.SchemaHash);

        Assert.True(read.Success);
        Assert.Equal(bytes, ContentBundleWriter.Write(Assert.IsType<ContentBundle>(read.Bundle)));
    }

    /// <summary>A forward-only stream that cannot seek, used as a write destination.</summary>
    private sealed class NonSeekableWriteStream : Stream
    {
        [SuppressMessage(
            "Usage",
            "CA2213:Disposable fields should be disposed",
            Justification = "The caller owns and disposes the inner stream."
        )]
        private readonly Stream _inner;

        internal NonSeekableWriteStream(Stream inner)
        {
            _inner = inner;
        }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => _inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);

        public override void Write(ReadOnlySpan<byte> buffer) => _inner.Write(buffer);
    }
}
