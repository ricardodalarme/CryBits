using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Immutable;
using CryBits.Content.Format.Hashing;
using CryBits.Content.Format.Serialization;
using CryBits.Content.Format.Versioning;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using ZstdSharp;

namespace CryBits.Content.Format.Bundles;

/// <summary>
/// Validates bundle bytes and materializes a <see cref="ContentBundle"/>.
/// </summary>
/// <remarks>
/// <para>
/// The reader treats its input as untrusted. Before any allocation it validates the magic, the format
/// version, the header flags, the schema identity, the revision, the section table bounds, section
/// ordering and uniqueness, the declared lengths, the aggregate declared payload size, the canonical
/// compression rule, and the payload contiguity. It then decompresses into exact-size buffers,
/// verifies every section hash, verifies the Merkle root, and rejects any byte after the footer.
/// </para>
/// <para>
/// Malformed input is reported as <see cref="ContentBundleReadResult"/> with a
/// <see cref="ContentBundleError"/>. Only a programming error, such as passing
/// <see langword="null"/>, throws.
/// </para>
/// <para>
/// Memory ceiling: the input is capped at <see cref="ContentBundleFormat.MaxBundleLength"/> and the
/// sum of the decompressed payloads at <see cref="ContentBundleFormat.MaxAggregatePayloadLength"/>
/// (four times the input cap), and no single allocation exceeds
/// <see cref="ContentBundleFormat.MaxSectionPayloadLength"/>. The transient ceiling is therefore the
/// input plus the aggregate, at most five times the input cap in the pathological case; for a catalog
/// that uses the seven defined section ids it is input plus at most 448 MiB, about twice the input
/// cap.
/// </para>
/// </remarks>
public static class ContentBundleReader
{
    /// <summary>Reads and validates a bundle from a byte span.</summary>
    /// <param name="data">The complete bundle bytes. Trailing bytes are an error, not ignored.</param>
    /// <param name="expectedSchemaHash">The schema identity the caller supports.</param>
    /// <returns>The validated bundle or the first validation failure.</returns>
    public static ContentBundleReadResult Read(ReadOnlySpan<byte> data, ContentHash expectedSchemaHash)
    {
        if (data.Length > ContentBundleFormat.MaxBundleLength)
        {
            return Fail(
                ContentBundleErrorCode.LengthMismatch,
                $"The bundle exceeds the maximum length of {ContentBundleFormat.MaxBundleLength} bytes.",
                0);
        }

        if (data.Length < ContentBundleFormat.HeaderSize)
        {
            return Fail(
                ContentBundleErrorCode.Truncated,
                $"The bundle is shorter than its fixed {ContentBundleFormat.HeaderSize}-byte header.",
                data.Length);
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(data) != ContentBundleFormat.Magic)
        {
            return Fail(ContentBundleErrorCode.BadMagic, "The bundle header magic is not CBND.", 0);
        }

        var rawVersion = BinaryPrimitives.ReadUInt16LittleEndian(data[4..]);
        if (!new ContentFormatVersion(rawVersion).IsSupported)
        {
            return Fail(
                ContentBundleErrorCode.UnsupportedVersion,
                $"Bundle format version {rawVersion} is not supported; this reader accepts version " +
                $"{ContentFormatVersion.Current.Value}.",
                4);
        }

        if (BinaryPrimitives.ReadUInt16LittleEndian(data[6..]) != 0)
        {
            return Fail(
                ContentBundleErrorCode.InvalidHeader,
                "The bundle header flags must be zero for format version 1.",
                6);
        }

        if (BinaryPrimitives.ReadUInt16LittleEndian(data[(ContentBundleFormat.SectionCountOffset + sizeof(ushort))..]) != 0)
        {
            return Fail(
                ContentBundleErrorCode.InvalidHeader,
                "The reserved header field must be zero.",
                ContentBundleFormat.SectionCountOffset + sizeof(ushort));
        }

        var schemaBytes = data.Slice(ContentBundleFormat.SchemaHashOffset, ContentHash.Size);
        Span<byte> expectedSchemaBytes = stackalloc byte[ContentHash.Size];
        expectedSchemaHash.WriteTo(expectedSchemaBytes);
        if (!schemaBytes.SequenceEqual(expectedSchemaBytes))
        {
            return Fail(
                ContentBundleErrorCode.SchemaMismatch,
                $"The bundle schema {Convert.ToHexString(schemaBytes)} is not the expected schema " +
                $"{expectedSchemaHash.ToHex()}.",
                ContentBundleFormat.SchemaHashOffset);
        }

        // The revision is a canonical RFC 9562 big-endian UUID; reading it as little-endian would
        // byte-swap the time-low, time-mid, and version fields.
        var revision = new ContentRevision(new Guid(
            data.Slice(ContentBundleFormat.RevisionOffset, 16),
            bigEndian: true));

        var count = BinaryPrimitives.ReadUInt16LittleEndian(data[ContentBundleFormat.SectionCountOffset..]);
        var tableOffset = BinaryPrimitives.ReadUInt32LittleEndian(
            data[ContentBundleFormat.SectionTableOffsetOffset..]);

        if (tableOffset != ContentBundleFormat.HeaderSize)
        {
            return Fail(
                ContentBundleErrorCode.InvalidSectionTable,
                $"The section table must start at byte {ContentBundleFormat.HeaderSize}.",
                ContentBundleFormat.SectionTableOffsetOffset);
        }

        if (revision.IsEmpty && count > 0)
        {
            return Fail(
                ContentBundleErrorCode.InvalidHeader,
                "A bundle with sections must carry a non-empty content revision.",
                ContentBundleFormat.RevisionOffset);
        }

        var tableEnd = ContentBundleFormat.HeaderSize +
            ((long)count * ContentBundleFormat.SectionEntrySize);
        if (data.Length < tableEnd + ContentBundleFormat.FooterSize)
        {
            return Fail(
                ContentBundleErrorCode.Truncated,
                $"The bundle is too short for a {count}-section table and its footer.",
                data.Length);
        }

        var entries = new SectionEntry[count];
        var hashes = new byte[count * ContentHash.Size];
        var running = tableEnd;
        long declaredPayloadTotal = 0;
        ushort previousId = 0;

        for (var i = 0; i < count; i++)
        {
            var entryOffset = ContentBundleFormat.HeaderSize + (i * ContentBundleFormat.SectionEntrySize);
            var entry = data.Slice(entryOffset, ContentBundleFormat.SectionEntrySize);
            var id = BinaryPrimitives.ReadUInt16LittleEndian(entry);
            var version = BinaryPrimitives.ReadUInt16LittleEndian(entry[2..]);
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]);
            var offset = BinaryPrimitives.ReadUInt64LittleEndian(entry[8..]);
            var compressedLength = BinaryPrimitives.ReadUInt32LittleEndian(entry[16..]);
            var uncompressedLength = BinaryPrimitives.ReadUInt32LittleEndian(entry[20..]);
            var hashOffset = i * ContentHash.Size;

            entry.Slice(24, ContentHash.Size).CopyTo(hashes.AsSpan(hashOffset, ContentHash.Size));

            if ((flags & ~ContentBundleFormat.SectionFlagMask) != 0)
            {
                return Fail(
                    ContentBundleErrorCode.InvalidSectionTable,
                    $"Content section {id} sets unknown flags 0x{flags:X8}.",
                    entryOffset + 4);
            }

            if (i > 0 && id == previousId)
            {
                return Fail(
                    ContentBundleErrorCode.DuplicateSection,
                    $"The section table repeats content section id {id}.",
                    entryOffset);
            }

            if (i > 0 && id < previousId)
            {
                return Fail(
                    ContentBundleErrorCode.InvalidSectionTable,
                    "The section table is not sorted by section id.",
                    entryOffset);
            }

            previousId = id;

            if (uncompressedLength > ContentBundleFormat.MaxSectionPayloadLength)
            {
                return Fail(
                    ContentBundleErrorCode.LengthMismatch,
                    $"Content section {id} declares an uncompressed length of {uncompressedLength} bytes, " +
                    $"above the maximum of {ContentBundleFormat.MaxSectionPayloadLength}.",
                    entryOffset + 20);
            }

            if ((flags & ContentBundleFormat.SectionFlagCompressed) != 0 && uncompressedLength == 0)
            {
                return Fail(
                    ContentBundleErrorCode.LengthMismatch,
                    $"Content section {id} is compressed but declares zero uncompressed length.",
                    entryOffset + 20);
            }

            if ((flags & ContentBundleFormat.SectionFlagCompressed) == 0 &&
                uncompressedLength != compressedLength)
            {
                return Fail(
                    ContentBundleErrorCode.LengthMismatch,
                    $"Content section {id} is not compressed but its stored and uncompressed lengths differ.",
                    entryOffset + 16);
            }

            if ((flags & ContentBundleFormat.SectionFlagCompressed) == 0 &&
                uncompressedLength > ContentBundleFormat.CompressionThreshold)
            {
                return Fail(
                    ContentBundleErrorCode.LengthMismatch,
                    $"Content section {id} is stored uncompressed at {uncompressedLength} bytes, above " +
                    $"the {ContentBundleFormat.CompressionThreshold}-byte compression threshold; the writer " +
                    "would have compressed it.",
                    entryOffset + 16);
            }

            if (offset != (ulong)running)
            {
                return Fail(
                    ContentBundleErrorCode.InvalidSectionTable,
                    $"Content section {id} starts at byte {offset} instead of {running}.",
                    entryOffset + 8);
            }

            if (offset + compressedLength > (ulong)(data.Length - ContentBundleFormat.FooterSize))
            {
                return Fail(
                    ContentBundleErrorCode.Truncated,
                    $"Content section {id} declares {compressedLength} payload bytes past the end of the input.",
                    entryOffset + 8);
            }

            // Bound decompression amplification before a single payload buffer is allocated: the
            // per-section cap above does not bound a table that declares many large sections.
            declaredPayloadTotal += uncompressedLength;
            if (declaredPayloadTotal > ContentBundleFormat.MaxAggregatePayloadLength)
            {
                return Fail(
                    ContentBundleErrorCode.LengthMismatch,
                    $"The bundle declares {declaredPayloadTotal} decompressed payload bytes, above the " +
                    $"maximum of {ContentBundleFormat.MaxAggregatePayloadLength}.",
                    entryOffset + 20);
            }

            entries[i] = new SectionEntry(
                id,
                version,
                flags,
                (int)running,
                (int)compressedLength,
                (int)uncompressedLength,
                hashOffset);
            running += compressedLength;
        }

        var footerStart = running;
        if (data.Length < footerStart + ContentBundleFormat.FooterSize)
        {
            return Fail(
                ContentBundleErrorCode.Truncated,
                "The bundle ends before its footer.",
                data.Length);
        }

        if (data.Length > footerStart + ContentBundleFormat.FooterSize)
        {
            return Fail(
                ContentBundleErrorCode.TrailingData,
                "The bundle continues past its footer.",
                footerStart + ContentBundleFormat.FooterSize);
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(
                data[(int)(footerStart + ContentHash.Size)..]) != ContentBundleFormat.Magic)
        {
            return Fail(
                ContentBundleErrorCode.BadMagic,
                "The bundle footer magic is not CBND.",
                footerStart + ContentHash.Size);
        }

        var sections = ImmutableArray.CreateBuilder<ContentSection>(count);
        using (var decompressor = new Decompressor())
        {
            Span<byte> actualHash = stackalloc byte[ContentHash.Size];

            for (var i = 0; i < count; i++)
            {
                var entry = entries[i];
                var stored = data.Slice(entry.Offset, entry.CompressedLength);
                byte[] payload;

                if (entry.IsCompressed)
                {
                    payload = new byte[entry.UncompressedLength];
                    if (!SectionCodec.TryDecompress(decompressor, stored, payload, out var written))
                    {
                        return Fail(
                            ContentBundleErrorCode.DecompressionFailed,
                            $"Content section {entry.Id} is not a valid Zstd frame.",
                            entry.Offset);
                    }

                    if (written != payload.Length)
                    {
                        return Fail(
                            ContentBundleErrorCode.LengthMismatch,
                            $"Content section {entry.Id} decoded to {written} bytes but declares " +
                            $"{payload.Length}.",
                            entry.Offset);
                    }
                }
                else
                {
                    payload = stored.ToArray();
                }

                ContentHash.From(payload).WriteTo(actualHash);
                if (!actualHash.SequenceEqual(hashes.AsSpan(entry.HashOffset, ContentHash.Size)))
                {
                    return Fail(
                        ContentBundleErrorCode.HashMismatch,
                        $"Content section {entry.Id} does not match its recorded hash.",
                        entry.Offset);
                }

                sections.Add(new ContentSection(
                    (ContentSectionId)entry.Id,
                    entry.Version,
                    payload,
                    entry.IsCompressed));
            }
        }

        var merkleRoot = ContentMerkle.ComputeDigest(hashes);
        Span<byte> expectedRoot = stackalloc byte[ContentHash.Size];
        merkleRoot.WriteTo(expectedRoot);
        if (!expectedRoot.SequenceEqual(data.Slice((int)footerStart, ContentHash.Size)))
        {
            return Fail(
                ContentBundleErrorCode.MerkleMismatch,
                "The bundle Merkle root does not seal its section table.",
                footerStart);
        }

        // The header bytes were just compared byte for byte with expectedSchemaHash, so the caller's
        // value is the parsed and already validated schema identity. Re-parsing the hex would allocate
        // and could only reproduce the same value.
        return ContentBundleReadResult.Ok(
            new ContentBundle(
                revision,
                expectedSchemaHash,
                sections.MoveToImmutable()));
    }

    /// <summary>Reads and validates a bundle from a stream.</summary>
    /// <param name="stream">The stream positioned at the first bundle byte. It is read to its end.</param>
    /// <param name="expectedSchemaHash">The schema identity the caller supports.</param>
    /// <returns>The validated bundle or the first validation failure.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>.</exception>
    /// <exception cref="IOException">The stream failed while being read.</exception>
    /// <remarks>
    /// <para>
    /// The stream is bounded by <see cref="ContentBundleFormat.MaxBundleLength"/>: a seeking stream is
    /// rejected before its first read when its remaining length already exceeds the bound, and a
    /// non-seeking stream is rejected as soon as the bytes read would pass the same bound. Both paths
    /// report <see cref="ContentBundleErrorCode.LengthMismatch"/> at offset zero, matching the span
    /// overload.
    /// </para>
    /// <para>
    /// Malformed bundle bytes never throw. The stream is buffered in full before validation, so a
    /// stream read holds the bundle image plus the decompressed payloads within the reader's memory
    /// ceiling.
    /// </para>
    /// </remarks>
    public static ContentBundleReadResult Read(Stream stream, ContentHash expectedSchemaHash)
    {
        ArgumentNullException.ThrowIfNull(stream);

        if (stream.CanSeek && stream.Length - stream.Position > ContentBundleFormat.MaxBundleLength)
        {
            return OverBundleLimit();
        }

        using var buffer = new MemoryStream();
        var chunk = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            int read;
            while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
            {
                if (buffer.Length + read > ContentBundleFormat.MaxBundleLength)
                {
                    return OverBundleLimit();
                }

                buffer.Write(chunk, 0, read);
            }

            return Read(
                new ReadOnlySpan<byte>(buffer.GetBuffer(), 0, checked((int)buffer.Length)),
                expectedSchemaHash);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }

    private static ContentBundleReadResult OverBundleLimit() =>
        Fail(
            ContentBundleErrorCode.LengthMismatch,
            $"The bundle exceeds the maximum length of {ContentBundleFormat.MaxBundleLength} bytes.",
            0);

    private static ContentBundleReadResult Fail(
        ContentBundleErrorCode code,
        string message,
        long? offset) =>
        ContentBundleReadResult.Fail(new ContentBundleError(code, message, offset));

    /// <summary>One validated section table row.</summary>
    private readonly record struct SectionEntry(
        ushort Id,
        ushort Version,
        uint Flags,
        int Offset,
        int CompressedLength,
        int UncompressedLength,
        int HashOffset)
    {
        internal bool IsCompressed => (Flags & ContentBundleFormat.SectionFlagCompressed) != 0;
    }
}
