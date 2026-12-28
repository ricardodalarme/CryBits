using CryBits.Content.Bundles;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Format;

/// <summary>
/// The checked-in golden bundle: a fixed revision, a fixed schema, one auto-compressed section, one
/// explicitly compressed section, one empty section, and one unknown section id.
/// </summary>
/// <remarks>
/// <para>
/// The bytes are the contract of the format. Any change to the layout, the field order, the byte order
/// of the magic or the revision, the compression parameters, or the hashing breaks
/// <see cref="ContentBundleGoldenTests"/> on purpose: changing the artifact requires a new format
/// version, not a new golden file.
/// </para>
/// <para>
/// The payload sizes are deliberately small enough to keep the fixture readable while still covering
/// the four writer paths that shape bytes: automatic compression above the threshold, an explicit
/// compression request below it, an empty payload, and a section id this implementation does not know.
/// The sections are supplied out of order to pin the constructor's canonical ordering.
/// </para>
/// </remarks>
internal static class GoldenBundle
{
    /// <summary>The section id the golden bundle uses to pin unknown-section handling.</summary>
    internal const ushort UnknownSectionId = 4242;

    /// <summary>The base64 form of the expected bundle bytes.</summary>
    internal const string Base64 =
        "Q0JORAEAAAArg9yE/taYuWRiIOKKcxM4GYN2LgXyf324PMjXRDtFjgEjRWeJq83vASNFZ4mrze8EAAAAQAAAAAEAAQABAAAA"
        + "IAEAAAAAAAAiAAAAiBMAAEyXe/BhnzauLi9K73MV2hXNLQ8Ip3HVBrCu4oYKWNOfAgABAAEAAABCAQAAAAAAAA8AAAAGAAAA"
        + "3VbeQTeVHZySaBsDQW7BX4hrRIKifjpRfTLwhSRMvl0HAAIAAAAAAFEBAAAAAAAAAAAAAAAAAADjsMRCmPwcFJr79MiZb7kk"
        + "J65B5GSbk0yklZkbeFK4VZIQCQAAAAAAUQEAAAAAAAAOAAAADgAAADTM593vN9BlV30hiCsyTA1wGQ+nhetGqkrptbAW3ZLc"
        + "KLUv/WCIEsUAAIAAAQIDBAUGBwgJCgsMDQ4PAQDqZvq5BCi1L/0gBjEAAGdvbGRlbmZ1dHVyZS1zZWN0aW9ueN9oKRjS0pYP"
        + "pSBK9B6mAkEu+HEbMJZ+YrQDaezCdrhDQk5E";

    internal static readonly ContentHash SchemaHash = ContentHash.FromUtf8("crybits.golden.schema.v1");

    internal static readonly ContentRevision Revision = new(Guid.Parse("01234567-89ab-cdef-0123-456789abcdef"));

    /// <summary>The canonical RFC 9562 big-endian bytes of <see cref="Revision"/>.</summary>
    internal static readonly byte[] RevisionBytes =
    [
        0x01,
        0x23,
        0x45,
        0x67,
        0x89,
        0xAB,
        0xCD,
        0xEF,
        0x01,
        0x23,
        0x45,
        0x67,
        0x89,
        0xAB,
        0xCD,
        0xEF,
    ];

    /// <summary>The unknown section payload, which must survive a read unchanged.</summary>
    internal static ReadOnlyMemory<byte> UnknownSectionPayload => "future-section"u8.ToArray();

    /// <summary>The expected bundle bytes.</summary>
    internal static byte[] Bytes => Convert.FromBase64String(Base64);

    /// <summary>Rebuilds the bundle the golden bytes were produced from.</summary>
    internal static ContentBundle Create() =>
        new(
            Revision,
            SchemaHash,
            [
                new ContentSection(ContentSectionId.Metadata, 2, ReadOnlyMemory<byte>.Empty, false),
                new ContentSection(ContentSectionId.Definitions, 1, "golden"u8.ToArray(), true),
                new ContentSection((ContentSectionId)UnknownSectionId, 9, UnknownSectionPayload, false),
                new ContentSection(ContentSectionId.Assets, 1, BundleTestData.Pattern(5000), false),
            ]
        );
}
