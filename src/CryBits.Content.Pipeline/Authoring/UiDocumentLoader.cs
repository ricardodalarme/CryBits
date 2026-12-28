using System.Buffers;
using System.Text.Json;
using CryBits.Content.Pipeline.Diagnostics;

namespace CryBits.Content.Pipeline.Authoring;

/// <summary>
/// Loads authored UI documents and canonicalizes them into deterministic UTF-8 JSON payloads.
/// </summary>
/// <remarks>
/// <para>
/// A UI document is opaque to the content model: the bundle stores the authored HUD tree as canonical
/// JSON. Canonicalization sorts every object's properties by ordinal name, preserves array order, and
/// writes no indentation, so the same source document always produces the same bytes regardless of the
/// authoring tool that wrote it.
/// </para>
/// <para>
/// The stable identity of a document is its <c>id</c> property, never its file path. String values
/// also contribute codepoints to the font coverage set.
/// </para>
/// </remarks>
internal static class UiDocumentLoader
{
    /// <summary>One compiled UI document.</summary>
    /// <param name="Id">The stable document identity.</param>
    /// <param name="Payload">The canonical UTF-8 JSON payload.</param>
    internal readonly record struct UiDocument(Guid Id, byte[] Payload);

    /// <summary>Loads one UI document file.</summary>
    /// <param name="root">The authoring root.</param>
    /// <param name="path">The absolute file path.</param>
    /// <param name="relativePath">The root-relative path with forward slashes.</param>
    /// <param name="codepoints">The font codepoint set to extend.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns>The document, or <see langword="null"/> when it cannot be loaded.</returns>
    internal static UiDocument? Load(
        string root,
        string path,
        string relativePath,
        HashSet<int> codepoints,
        CompileDiagnosticBag diagnostics
    )
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(relativePath);
        ArgumentNullException.ThrowIfNull(codepoints);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var source = CompileSources.Document(relativePath);
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.ReadFailed,
                "The UI document cannot be read.",
                source,
                "Check the file permissions and recompile."
            );
            return null;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(bytes);
        }
        catch (JsonException exception)
        {
            var line = exception.LineNumber;
            var position = exception.BytePositionInLine;
            diagnostics.Error(
                CompileDiagnosticCodes.MalformedJson,
                line is null || position is null
                    ? "The UI document is not valid JSON."
                    : FormattableString.Invariant(
                        $"The UI document is not valid JSON at line {line + 1}, byte {position + 1}."
                    ),
                source,
                "Correct the JSON syntax and recompile."
            );
            return null;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidUiDocument,
                    "A UI document must be a JSON object.",
                    source,
                    "Wrap the document in an object with an 'id' property."
                );
                return null;
            }

            if (
                !document.RootElement.TryGetProperty("id", out var idElement)
                || idElement.ValueKind != JsonValueKind.String
                || !Guid.TryParseExact(idElement.GetString(), "D", out var id)
                || id == Guid.Empty
            )
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidUiDocument,
                    "A UI document must carry a canonical non-empty 'id' UUID.",
                    source,
                    "Add an 'id' property in the lowercase 8-4-4-4-12 form."
                );
                return null;
            }

            CollectCodepoints(document.RootElement, codepoints);
            return new UiDocument(id, Canonicalize(document.RootElement));
        }
    }

    /// <summary>Writes a JSON element in canonical form: sorted object keys, no whitespace.</summary>
    /// <param name="element">The element to write.</param>
    /// <returns>The canonical UTF-8 bytes.</returns>
    internal static byte[] Canonicalize(JsonElement element)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false }))
        {
            Write(writer, element);
        }

        return buffer.WrittenSpan.ToArray();
    }

    private static void Write(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                WriteObject(writer, element);
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    Write(writer, item);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(element.GetString());
                break;
            case JsonValueKind.Number:
                writer.WriteRawValue(element.GetRawText(), skipInputValidation: true);
                break;
            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;
            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                writer.WriteNullValue();
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }

    private static void WriteObject(Utf8JsonWriter writer, JsonElement element)
    {
        var names = new List<string>();
        foreach (var property in element.EnumerateObject())
        {
            names.Add(property.Name);
        }

        names.Sort(StringComparer.Ordinal);

        writer.WriteStartObject();
        foreach (var name in names)
        {
            writer.WritePropertyName(name);
            Write(writer, element.GetProperty(name));
        }

        writer.WriteEndObject();
    }

    private static void CollectCodepoints(JsonElement element, HashSet<int> codepoints)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    LocalizationMapper.AddCodepoints(property.Name, codepoints);
                    CollectCodepoints(property.Value, codepoints);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    CollectCodepoints(item, codepoints);
                }

                break;
            case JsonValueKind.String:
                LocalizationMapper.AddCodepoints(element.GetString() ?? string.Empty, codepoints);
                break;
            default:
                break;
        }
    }
}
