using CryBits.Content.Serialization;

namespace CryBits.Content.Reading;

/// <summary>
/// Decodes the compiler's metadata section.
/// </summary>
/// <remarks>
/// The metadata proves that the bundle was produced by a compatible compiler for the schema the caller
/// expects. The reader requires a supported bundle format version, a positive schema version, a
/// non-empty compiler identity, and no trailing bytes.
/// </remarks>
internal static class MetadataSectionReader
{
    private const uint MetadataMagic = 0x54454D43; // "CMET"

    /// <summary>Decodes the metadata section.</summary>
    /// <param name="payload">The uncompressed section payload.</param>
    /// <returns>The decoded metadata.</returns>
    /// <exception cref="SectionDecodeException">The payload is not a supported canonical metadata section.</exception>
    internal static ContentBundleMetadata Read(ReadOnlySpan<byte> payload)
    {
        var reader = new SectionPayloadReader(payload);
        reader.ReadHeader(MetadataMagic, "metadata");

        var schemaVersion = reader.ReadInt32();
        if (schemaVersion <= 0)
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"The bundle schema version {schemaVersion} is not positive."),
                reader.Offset
            );
        }

        var formatVersion = reader.ReadUInt16();
        if (formatVersion != ContentBundleFormat.CurrentVersion)
        {
            throw new SectionDecodeException(
                FormattableString.Invariant(
                    $"The bundle records format version {formatVersion}; this reader accepts {ContentBundleFormat.CurrentVersion}."
                ),
                reader.Offset
            );
        }

        _ = reader.ReadUInt16();

        var compilerId = reader.ReadString();
        if (compilerId.Length == 0)
        {
            throw new SectionDecodeException("The bundle records an empty compiler identity.", reader.Offset);
        }

        var metadata = new ContentBundleMetadata(
            schemaVersion,
            formatVersion,
            compilerId,
            ReadCount(ref reader, "class"),
            ReadCount(ref reader, "item"),
            ReadCount(ref reader, "npc"),
            ReadCount(ref reader, "shop"),
            ReadCount(ref reader, "tileset"),
            ReadCount(ref reader, "map"),
            ReadCount(ref reader, "asset"),
            ReadCount(ref reader, "page"),
            ReadCount(ref reader, "font"),
            ReadCount(ref reader, "locale"),
            ReadCount(ref reader, "ui document"),
            ReadCount(ref reader, "error"),
            ReadCount(ref reader, "warning")
        );

        reader.EnsureEnd();
        return metadata;
    }

    private static int ReadCount(ref SectionPayloadReader reader, string name)
    {
        var value = reader.ReadUInt32();
        if (value > int.MaxValue)
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"The bundle records {value} {name} entries, above the supported range."),
                reader.Offset
            );
        }

        return (int)value;
    }
}
