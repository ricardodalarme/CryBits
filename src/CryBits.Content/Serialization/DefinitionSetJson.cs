using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using System.Buffers;
using System.Text.Json;

namespace CryBits.Content.Serialization;

/// <summary>Writes and reads every built-in definition of a set as one JSON object of lists.</summary>
public static class DefinitionSetJson
{
    /// <summary>Writes the definitions.</summary>
    /// <param name="output">Where the JSON goes.</param>
    /// <param name="set">The definitions.</param>
    /// <param name="effects">The effects the definitions may name; the built-in ones when omitted.</param>
    public static void Write(IBufferWriter<byte> output, DefinitionSet set, ContentVocabulary? effects)
    {
        JsonSerializerOptions options = ContentJson.Options(effects);
        using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Encoder = options.Encoder });
        writer.WriteStartObject();
        foreach (ContentType type in ContentType.BuiltIn)
        {
            writer.WritePropertyName(type.ListName);
            type.Write(writer, set, options);
        }

        writer.WriteEndObject();
    }

    /// <summary>Reads what <see cref="Write"/> wrote.</summary>
    /// <param name="json">The JSON.</param>
    /// <param name="effects">The effects the definitions may name; the built-in ones when omitted.</param>
    /// <exception cref="JsonException">The text is not the definitions.</exception>
    public static DefinitionSet Read(ReadOnlySpan<byte> json, ContentVocabulary? effects)
    {
        JsonSerializerOptions options = ContentJson.Options(effects);
        var reader = new Utf8JsonReader(json);
        DefinitionSet set = DefinitionSet.Empty;
        Expect(ref reader, JsonTokenType.StartObject);
        foreach (ContentType type in ContentType.BuiltIn)
        {
            Expect(ref reader, JsonTokenType.PropertyName);
            if (!reader.ValueTextEquals(type.ListName))
            {
                throw new JsonException($"Expected the list '{type.ListName}', but found '{reader.GetString()}'.");
            }

            set = type.Read(ref reader, set, options);
        }

        Expect(ref reader, JsonTokenType.EndObject);
        return reader.Read() ? throw new JsonException("There is data after the definitions.") : set;
    }

    private static void Expect(ref Utf8JsonReader reader, JsonTokenType token)
    {
        if (!reader.Read() || reader.TokenType != token)
        {
            throw new JsonException($"The definitions are cut short or not in order: expected {token}.");
        }
    }
}
