using System.Collections.Immutable;
using CryBits.Content.Format.Bundles;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Format;

/// <summary>
/// The checked-in golden bundle: a fixed revision, a fixed schema, one stored section, one compressed
/// section, and one empty section.
/// </summary>
/// <remarks>
/// <para>
/// The bytes are the contract of the format. Any change to the layout, the field order, the
/// compression parameters, or the hashing breaks <see cref="ContentBundleGoldenTests"/> on purpose:
/// changing the artifact requires a new format version, not a new golden file.
/// </para>
/// <para>
/// The payload sizes are deliberately small enough to keep the fixture readable while still covering
/// an uncompressed section, a compressed section, and an empty section.
/// </para>
/// </remarks>
internal static class GoldenBundle
{
    /// <summary>The base64 form of the expected bundle bytes.</summary>
    internal const string Base64 =
        "RE5CQwEAAAArg9yE/taYuWRiIOKKcxM4GYN2LgXyf324PMjXRDtFjmdFIwGrie/NASNFZ4mrze8DAAAAQAAAAAEA" +
        "AQABAAAA6AAAAAAAAAAiAAAAiBMAAEyXe/BhnzauLi9K73MV2hXNLQ8Ip3HVBrCu4oYKWNOfAgABAAAAAAAKAQAA" +
        "AAAAAAYAAAAGAAAA3VbeQTeVHZySaBsDQW7BX4hrRIKifjpRfTLwhSRMvl0HAAIAAAAAABABAAAAAAAAAAAAAAAA" +
        "AADjsMRCmPwcFJr79MiZb7kkJ65B5GSbk0yklZkbeFK4VSi1L/1giBLFAACAAAECAwQFBgcICQoLDA0ODwEA6mb6" +
        "uQRnb2xkZW6soml6/Z3mR9B0wosUmJ55J6kZX9FCMrtCVrrhD5YE7UROQkM=";

    internal static readonly ContentHash SchemaHash = ContentHash.FromUtf8("crybits.golden.schema.v1");

    internal static readonly ContentRevision Revision =
        new(Guid.Parse("01234567-89ab-cdef-0123-456789abcdef"));

    /// <summary>The expected bundle bytes.</summary>
    internal static byte[] Bytes => Convert.FromBase64String(Base64);

    /// <summary>Rebuilds the bundle the golden bytes were produced from.</summary>
    internal static ContentBundle Create() =>
        new(
            Revision,
            SchemaHash,
            ImmutableArray.Create(
                new ContentSection(ContentSectionId.Definitions, 1, "golden"u8.ToArray(), false),
                new ContentSection(ContentSectionId.Assets, 1, BundleTestData.Pattern(5000), false),
                new ContentSection(ContentSectionId.Metadata, 2, ReadOnlyMemory<byte>.Empty, false)));
}
