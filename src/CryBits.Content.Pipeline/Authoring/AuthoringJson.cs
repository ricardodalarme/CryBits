using CryBits.Content.Pipeline.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace CryBits.Content.Pipeline.Authoring;

/// <summary>
/// Reads one authoring JSON document and turns every failure into a structured diagnostic.
/// </summary>
/// <remarks>
/// <para>
/// The reader distinguishes three failure classes because they need different fixes:
/// a file that cannot be read (<c>read-failed</c>), text that is not JSON at all
/// (<c>malformed-json</c>), and JSON that is syntactically valid but does not match the authoring
/// schema (<c>invalid-document</c>) because a value has the wrong type or is out of range.
/// </para>
/// <para>
/// Messages are invariant and never contain a host path or an OS-localized exception string: only the
/// root-relative document path, the JSON line/byte position of a syntax error, and the JSON pointer of
/// a type or range error are reported.
/// </para>
/// </remarks>
internal static class AuthoringJson
{
    /// <summary>Reads and deserializes one document.</summary>
    /// <typeparam name="T">The document DTO type.</typeparam>
    /// <param name="path">The absolute file path.</param>
    /// <param name="relativePath">The root-relative path used in diagnostics.</param>
    /// <param name="typeInfo">The source-generated type metadata.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns>The document, or <see langword="null"/> when it cannot be read.</returns>
    internal static T? Read<T>(
        string path,
        string relativePath,
        JsonTypeInfo<T> typeInfo,
        CompileDiagnosticBag diagnostics)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(relativePath);
        ArgumentNullException.ThrowIfNull(typeInfo);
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
                "The document cannot be read.",
                source,
                "Check the file permissions and recompile.");
            return null;
        }

        return Read(bytes, relativePath, typeInfo, diagnostics);
    }

    /// <summary>Reads and deserializes one document from bytes.</summary>
    /// <typeparam name="T">The document DTO type.</typeparam>
    /// <param name="bytes">The document bytes.</param>
    /// <param name="relativePath">The root-relative path used in diagnostics.</param>
    /// <param name="typeInfo">The source-generated type metadata.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns>The document, or <see langword="null"/> when it cannot be read.</returns>
    internal static T? Read<T>(
        byte[] bytes,
        string relativePath,
        JsonTypeInfo<T> typeInfo,
        CompileDiagnosticBag diagnostics)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentNullException.ThrowIfNull(relativePath);
        ArgumentNullException.ThrowIfNull(typeInfo);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var source = CompileSources.Document(relativePath);
        if (!HasValidSyntax(bytes, source, diagnostics))
        {
            return null;
        }

        try
        {
            var document = JsonSerializer.Deserialize(bytes, typeInfo);
            if (document is null)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidDocument,
                    "The document is the JSON literal null.",
                    source,
                    "Replace the document with a JSON object.");
            }

            return document;
        }
        catch (JsonException exception)
        {
            var location = exception.Path;
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidDocument,
                string.IsNullOrEmpty(location)
                    ? "The document does not match the authoring schema."
                    : FormattableString.Invariant(
                        $"The document does not match the authoring schema at '{location}'."),
                source,
                "Correct the field type or range named by the JSON path.");
            return null;
        }
        catch (NotSupportedException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidDocument,
                "The document does not match the authoring schema.",
                source,
                "Correct the field type or range and recompile.");
            return null;
        }
    }

    /// <summary>Parses the bytes once to classify a syntax error apart from a schema error.</summary>
    /// <param name="bytes">The document bytes.</param>
    /// <param name="source">The diagnostic source.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns><see langword="true"/> when the bytes are syntactically valid JSON.</returns>
    internal static bool HasValidSyntax(
        byte[] bytes,
        string source,
        CompileDiagnosticBag diagnostics)
    {
        try
        {
            using var document = JsonDocument.Parse(bytes);
            return true;
        }
        catch (JsonException exception)
        {
            var line = exception.LineNumber;
            var position = exception.BytePositionInLine;
            diagnostics.Error(
                CompileDiagnosticCodes.MalformedJson,
                line is null || position is null
                    ? "The document is not valid JSON."
                    : FormattableString.Invariant(
                        $"The document is not valid JSON at line {line + 1}, byte {position + 1}."),
                source,
                "Correct the JSON syntax and recompile.");
            return false;
        }
    }
}
