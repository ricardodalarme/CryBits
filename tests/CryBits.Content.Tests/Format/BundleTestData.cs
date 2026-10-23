using System.Buffers.Binary;
using System.Collections.Immutable;
using CryBits.Content.Format.Bundles;
using CryBits.Content.Format.Hashing;
using CryBits.Content.Format.Serialization;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Format;

/// <summary>Builds deterministic bundles and edits their bytes for corruption tests.</summary>
internal static class BundleTestData
{
    internal static readonly ContentHash SchemaHash = ContentHash.FromUtf8("crybits.test.schema.v1");

    internal static readonly ContentRevision Revision =
        new(Guid.Parse("11111111-2222-3333-4444-555555555555"));

    internal static ContentBundle CreateSample() =>
        new(
            Revision,
            SchemaHash,
            ImmutableArray.Create(
                new ContentSection(ContentSectionId.Definitions, 1, "definition-payload"u8.ToArray(), false),
                new ContentSection(ContentSectionId.Assets, 3, Pattern(5000), false)));

    internal static ContentBundle CreateSingle(ContentSection section) =>
        new(Revision, SchemaHash, ImmutableArray.Create(section));

    internal static byte[] Pattern(int length)
    {
        var payload = new byte[length];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i % 16);
        }

        return payload;
    }

    /// <summary>The byte offset of a section table entry.</summary>
    internal static int EntryOffset(int index) =>
        ContentBundleFormat.HeaderSize + (index * ContentBundleFormat.SectionEntrySize);

    /// <summary>The byte offset of the footer.</summary>
    internal static int FooterStart(byte[] bundle) => bundle.Length - ContentBundleFormat.FooterSize;

    /// <summary>The payload offset recorded by a section table entry.</summary>
    internal static int PayloadOffset(byte[] bundle, int index) =>
        checked((int)BinaryPrimitives.ReadUInt64LittleEndian(bundle.AsSpan(EntryOffset(index) + 8)));

    /// <summary>The flags recorded by a section table entry.</summary>
    internal static uint SectionFlags(byte[] bundle, int index) =>
        BinaryPrimitives.ReadUInt32LittleEndian(bundle.AsSpan(EntryOffset(index) + 4));

    /// <summary>The compressed length recorded by a section table entry.</summary>
    internal static uint CompressedLength(byte[] bundle, int index) =>
        BinaryPrimitives.ReadUInt32LittleEndian(bundle.AsSpan(EntryOffset(index) + 16));

    /// <summary>The uncompressed length recorded by a section table entry.</summary>
    internal static uint UncompressedLength(byte[] bundle, int index) =>
        BinaryPrimitives.ReadUInt32LittleEndian(bundle.AsSpan(EntryOffset(index) + 20));

    /// <summary>The content hash recorded by a section table entry.</summary>
    internal static byte[] SectionHash(byte[] bundle, int index) =>
        bundle.AsSpan(EntryOffset(index) + 24, ContentHash.Size).ToArray();

    internal static ushort SectionId(byte[] bundle, int index) =>
        BinaryPrimitives.ReadUInt16LittleEndian(bundle.AsSpan(EntryOffset(index)));

    internal static byte[] Clone(byte[] source) => (byte[])source.Clone();

    internal static void PatchU16(byte[] bundle, int offset, ushort value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(bundle.AsSpan(offset), value);

    internal static void PatchU32(byte[] bundle, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(bundle.AsSpan(offset), value);

    internal static void PatchU64(byte[] bundle, int offset, ulong value) =>
        BinaryPrimitives.WriteUInt64LittleEndian(bundle.AsSpan(offset), value);

    /// <summary>Writes canonical RFC 9562 big-endian revision bytes into a header.</summary>
    internal static void PatchRevision(byte[] bundle, Guid revision) =>
        revision.TryWriteBytes(bundle.AsSpan(ContentBundleFormat.RevisionOffset, 16), bigEndian: true, out _);

    /// <summary>
    /// Assembles a bundle whose section table is fully under the caller's control.
    /// </summary>
    /// <param name="sections">The section rows. They are sorted by id and hashed exactly as given.</param>
    /// <returns>
    /// Bytes with a valid header, table, contiguous payloads, and a correct Merkle root, so the reader
    /// reaches the rule under test instead of failing on structure.
    /// </returns>
    /// <remarks>
    /// Used for the cases the writer refuses to produce, such as a non-canonical uncompressed section
    /// or a table that declares more decompressed bytes than the aggregate cap allows.
    /// </remarks>
    internal static byte[] BuildSynthetic(params SyntheticSection[] sections)
    {
        var ordered = sections.OrderBy(static section => section.Id).ToArray();
        var tableEnd = ContentBundleFormat.HeaderSize +
            (ordered.Length * ContentBundleFormat.SectionEntrySize);
        var payloadLength = ordered.Sum(static section => section.Stored.Length);
        var total = tableEnd + payloadLength + ContentBundleFormat.FooterSize;
        var bytes = new byte[total];

        BinaryPrimitives.WriteUInt32LittleEndian(bytes, ContentBundleFormat.Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), ContentBundleFormat.CurrentVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), 0);
        SchemaHash.WriteTo(bytes.AsSpan(ContentBundleFormat.SchemaHashOffset, ContentHash.Size));
        PatchRevision(bytes, Revision.Value);
        BinaryPrimitives.WriteUInt16LittleEndian(
            bytes.AsSpan(ContentBundleFormat.SectionCountOffset),
            checked((ushort)ordered.Length));
        BinaryPrimitives.WriteUInt16LittleEndian(
            bytes.AsSpan(ContentBundleFormat.SectionCountOffset + sizeof(ushort)),
            0);
        BinaryPrimitives.WriteUInt32LittleEndian(
            bytes.AsSpan(ContentBundleFormat.SectionTableOffsetOffset),
            ContentBundleFormat.HeaderSize);

        var offset = tableEnd;
        for (var i = 0; i < ordered.Length; i++)
        {
            var section = ordered[i];
            var entry = EntryOffset(i);

            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(entry), section.Id);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(entry + 2), section.Version);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(entry + 4), section.Flags);
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(entry + 8), checked((ulong)offset));
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(entry + 16), checked((uint)section.Stored.Length));
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(entry + 20), section.UncompressedLength);
            section.Hash.WriteTo(bytes.AsSpan(entry + 24, ContentHash.Size));

            section.Stored.CopyTo(bytes, offset);
            offset += section.Stored.Length;
        }

        var hashes = new byte[ordered.Length * ContentHash.Size];
        for (var i = 0; i < ordered.Length; i++)
        {
            ordered[i].Hash.WriteTo(hashes.AsSpan(i * ContentHash.Size, ContentHash.Size));
        }

        ContentMerkle.ComputeDigest(hashes).WriteTo(bytes.AsSpan(offset, ContentHash.Size));
        BinaryPrimitives.WriteUInt32LittleEndian(
            bytes.AsSpan(offset + ContentHash.Size),
            ContentBundleFormat.Magic);

        return bytes;
    }

    /// <summary>One caller-controlled section table row for <see cref="BuildSynthetic"/>.</summary>
    /// <param name="Id">The section id.</param>
    /// <param name="Flags">The raw section flags.</param>
    /// <param name="Stored">The payload bytes exactly as they appear on disk.</param>
    /// <param name="UncompressedLength">The declared uncompressed length.</param>
    /// <param name="Hash">The recorded content hash. Defaults to the hash of <paramref name="Stored"/>.</param>
    /// <param name="Version">The section version.</param>
    internal readonly record struct SyntheticSection(
        ushort Id,
        uint Flags,
        byte[] Stored,
        uint UncompressedLength,
        ContentHash Hash,
        ushort Version = 1)
    {
        /// <summary>Creates a row whose hash matches its stored bytes.</summary>
        /// <param name="id">The section id.</param>
        /// <param name="flags">The raw section flags.</param>
        /// <param name="stored">The payload bytes exactly as they appear on disk.</param>
        /// <param name="uncompressedLength">The declared uncompressed length.</param>
        /// <returns>The row.</returns>
        internal static SyntheticSection Create(
            ushort id,
            uint flags,
            byte[] stored,
            uint uncompressedLength) =>
            new(id, flags, stored, uncompressedLength, ContentHash.From(stored));
    }
}
