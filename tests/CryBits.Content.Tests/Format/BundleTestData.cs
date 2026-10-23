using System.Buffers.Binary;
using System.Collections.Immutable;
using CryBits.Content.Format.Bundles;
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
}
