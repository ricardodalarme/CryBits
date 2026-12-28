using System.Collections.Immutable;

namespace CryBits.Content.Reading;

/// <summary>
/// Decodes the compiler's UI documents section.
/// </summary>
/// <remarks>
/// <para>
/// A UI document is opaque canonical JSON. The reader validates the document identity and the payload
/// bounds and preserves the bytes exactly; it never parses or rewrites the JSON, because the UI stack
/// owns that interpretation.
/// </para>
/// <para>
/// Documents are stored in ascending identity order and the ids are unique, matching the canonical
/// order of <c>ContentSectionWriters.WriteUiDocuments</c>.
/// </para>
/// </remarks>
internal static class UiDocumentsSectionReader
{
    private const uint UiMagic = 0x44495543; // "CUID"

    /// <summary>Decodes the UI documents section.</summary>
    /// <param name="payload">The uncompressed section payload.</param>
    /// <returns>The decoded documents in ascending identity order.</returns>
    /// <exception cref="SectionDecodeException">The payload is not a supported canonical UI section.</exception>
    internal static ImmutableArray<ContentUiDocument> Read(ReadOnlySpan<byte> payload)
    {
        var reader = new SectionPayloadReader(payload);
        reader.ReadHeader(UiMagic, "ui documents");

        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 20);
        var builder = ImmutableArray.CreateBuilder<ContentUiDocument>(checked((int)count));
        var previous = Guid.Empty;

        for (var i = 0; i < count; i++)
        {
            var id = reader.ReadGuid();
            if (id == Guid.Empty)
            {
                throw new SectionDecodeException("A UI document carries an empty identity.", reader.Offset);
            }

            if (i > 0 && id.CompareTo(previous) <= 0)
            {
                throw new SectionDecodeException(
                    "The UI documents are duplicated or not in canonical identity order.",
                    reader.Offset
                );
            }

            previous = id;
            builder.Add(new ContentUiDocument(id, reader.ReadBlobCopy()));
        }

        reader.EnsureEnd();
        return builder.MoveToImmutable();
    }
}
