using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Serialization;
using System.Text.Json;

namespace CryBits.Content.Reading;

internal static class DefinitionSectionReader
{
    private const uint DefinitionsMagic = 0x46454443; // "CDEF"

    internal static DefinitionSet Read(ReadOnlySpan<byte> payload, ContentVocabulary? effects = null)
    {
        var reader = new SectionPayloadReader(payload);
        reader.ReadHeader(DefinitionsMagic, "definitions", 9);
        try
        {
            return DefinitionSetJson.Read(payload[8..], effects);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or NotSupportedException)
        {
            // A record refuses a value it cannot hold, and a catalog refuses a repeated id.
            throw new SectionDecodeException(exception.Message, payload.Length);
        }
    }
}
