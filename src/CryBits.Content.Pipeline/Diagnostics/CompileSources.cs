using System.Globalization;

namespace CryBits.Content.Compiler.Diagnostics;

/// <summary>
/// Builds the stable source strings used by compiler diagnostics.
/// </summary>
/// <remarks>
/// <para>
/// A source is always relative to an authoring or asset root, uses forward slashes on every platform,
/// and is formatted with the invariant culture. Absolute paths, machine names, and culture-specific
/// text therefore never reach a diagnostic, a log, or the bundle.
/// </para>
/// <para>
/// Paths are never identities: a path only names the document a person must edit.
/// </para>
/// </remarks>
internal static class CompileSources
{
    /// <summary>Formats the source of an authoring document.</summary>
    /// <param name="relativePath">The root-relative path with forward slashes.</param>
    internal static string Document(string relativePath) =>
        string.Create(CultureInfo.InvariantCulture, $"authoring/{relativePath}");

    /// <summary>Formats the source of a document entry.</summary>
    /// <param name="relativePath">The root-relative path with forward slashes.</param>
    /// <param name="entry">The entry name inside the document, such as a definition kind.</param>
    internal static string Entry(string relativePath, string entry) =>
        string.Create(CultureInfo.InvariantCulture, $"authoring/{relativePath}#{entry}");

    /// <summary>Formats the source of an asset manifest entry.</summary>
    /// <param name="relativePath">The root-relative manifest path with forward slashes.</param>
    /// <param name="id">The asset identity.</param>
    internal static string Asset(string relativePath, Guid id) =>
        string.Create(CultureInfo.InvariantCulture, $"asset/{relativePath}#{id:D}");

    /// <summary>Formats the source of a compiled asset.</summary>
    /// <param name="id">The asset identity.</param>
    internal static string CompiledAsset(Guid id) =>
        string.Create(CultureInfo.InvariantCulture, $"asset/{id:D}");

    /// <summary>Formats the source of a font glyph.</summary>
    /// <param name="id">The asset identity of the font.</param>
    /// <param name="codepoint">The Unicode codepoint.</param>
    internal static string Glyph(Guid id, int codepoint) =>
        string.Create(CultureInfo.InvariantCulture, $"asset/{id:D}/U+{codepoint:X4}");

    /// <summary>Formats the source of a map document.</summary>
    /// <param name="relativePath">The root-relative path with forward slashes.</param>
    internal static string MapDocument(string relativePath) =>
        string.Create(CultureInfo.InvariantCulture, $"authoring/{relativePath}");

    /// <summary>Formats the source of a map definition.</summary>
    /// <param name="id">The map identity.</param>
    internal static string Map(Guid id) => string.Create(CultureInfo.InvariantCulture, $"map/{id:D}");

    /// <summary>Formats the source of a map chunk.</summary>
    /// <param name="mapId">The owning map identity.</param>
    /// <param name="x">The chunk X coordinate.</param>
    /// <param name="y">The chunk Y coordinate.</param>
    internal static string Chunk(Guid mapId, int x, int y) =>
        string.Create(CultureInfo.InvariantCulture, $"map/{mapId:D}/chunk/{x},{y}");

    /// <summary>Formats the source of a UI document.</summary>
    /// <param name="id">The UI document identity.</param>
    internal static string UiDocument(Guid id) =>
        string.Create(CultureInfo.InvariantCulture, $"ui/{id:D}");

    /// <summary>Formats the source of an output path.</summary>
    /// <param name="path">The output path.</param>
    internal static string Output(string path) => string.Create(CultureInfo.InvariantCulture, $"output/{path}");
}
