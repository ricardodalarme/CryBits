using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using CryBits.Content.Definitions;
using CryBits.Content.Interface;
using CryBits.Content.Pipeline.Diagnostics;

namespace CryBits.Content.Pipeline.Authoring;

/// <summary>
/// Loads and checks the game's Gum interface project under <c>ui/</c>.
/// </summary>
/// <remarks>
/// <para>
/// The Gum project is a folder of JSON documents, bitmap fonts, cached images and font files. The compiler
/// carries every file in the bundle so the client never depends on loose files beside the bundle, and
/// checks what Gum would discover only at run time: invalid JSON, missing images, missing fonts and a
/// missing <c>Game.gumj</c> entry project.
/// </para>
/// <para>
/// The format is owned by Gum, so this loader does not rewrite or interpret documents beyond finding file
/// references. The Gum CLI (<c>gumcli check</c>) is not a library or a shipped dependency of the engine, so
/// the minimal checks are done here and reported as ordinary content diagnostics with the file name.
/// </para>
/// </remarks>
internal static class UiProjectLoader
{
    /// <summary>The interface project file name the client loads.</summary>
    internal const string ProjectFileName = "Game.gumj";

    private static readonly string[] GumJsonExtensions = [".gumj", ".gusj", ".gucj", ".gutj", ".behj", ".bej"];

    private static readonly string[] FontExtensions = [".ttf", ".otf", ".fnt", ".bmfc"];

    // A checkout may turn line feeds into CRLF, and the bundle must not depend on that. A .fnt may be
    // binary, which the zero bytes of its format give away.
    private static bool IsText(string path, byte[] bytes)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        return (GumJsonExtensions.Contains(extension, StringComparer.Ordinal) || extension is ".fnt" or ".bmfc")
            && !bytes.AsSpan().Contains((byte)0);
    }

    private static byte[] WithLineFeeds(byte[] bytes)
    {
        var result = new List<byte>(bytes.Length);
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] != '\r' || i + 1 == bytes.Length || bytes[i + 1] != '\n')
            {
                result.Add(bytes[i]);
            }
        }

        return [.. result];
    }

    /// <summary>One file carried in the client part of the bundle.</summary>
    /// <param name="Path">The path relative to the <c>ui</c> folder, with forward slashes.</param>
    /// <param name="Payload">The exact file bytes.</param>
    internal readonly record struct UiFile(string Path, byte[] Payload);

    /// <summary>Loads every file of the interface folder and checks its Gum references.</summary>
    /// <param name="authoringRoot">The authoring root that may hold a <c>ui</c> folder.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns>The files in ordinal path order, or empty when the game has no Gum project.</returns>
    /// <param name="vocabulary">The game's vocabulary, for the names it added to screen files.</param>
    internal static ImmutableArray<UiFile> Load(
        string authoringRoot,
        CompileDiagnosticBag diagnostics,
        ContentVocabulary? vocabulary = null
    )
    {
        ArgumentNullException.ThrowIfNull(authoringRoot);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var uiRoot = Path.Combine(authoringRoot, "ui");
        if (!Directory.Exists(uiRoot))
        {
            return [];
        }

        string[] absoluteFiles;
        try
        {
            // A build looking for an overlap with this folder puts a short-lived probe file in it.
            absoluteFiles =
            [
                .. Directory
                    .GetFiles(uiRoot, "*", SearchOption.AllDirectories)
                    .Where(static file =>
                        !Path.GetFileName(file).StartsWith(".crybits-probe-", StringComparison.Ordinal)
                    ),
            ];
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.ReadFailed,
                "The interface folder 'ui' cannot be enumerated.",
                "authoring/ui",
                "Check the folder permissions and recompile."
            );
            return [];
        }

        Array.Sort(absoluteFiles, StringComparer.Ordinal);
        var bytesByPath = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var file in absoluteFiles)
        {
            var relative = Relative(uiRoot, file);
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(file);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.ReadFailed,
                    FormattableString.Invariant($"The interface file 'ui/{relative}' cannot be read."),
                    CompileSources.Document("ui/" + relative),
                    "Check the file permissions and recompile."
                );
                continue;
            }

            bytesByPath[relative] = IsText(relative, bytes) ? WithLineFeeds(bytes) : bytes;
        }

        var hasGumFiles = bytesByPath.Keys.Any(static path =>
            GumJsonExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)
        );
        if (!hasGumFiles)
        {
            // Only legacy JSON UI documents; those are compiled by UiDocumentLoader.
            return [];
        }

        if (!bytesByPath.ContainsKey(ProjectFileName))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.MissingUiProject,
                "The ui folder has interface files but no Game.gumj project.",
                CompileSources.Document("ui"),
                "Add the Gum project file ui/Game.gumj."
            );
        }

        var files = ImmutableArray.CreateBuilder<UiFile>(bytesByPath.Count);
        foreach (var pair in bytesByPath.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            var extension = Path.GetExtension(pair.Key).ToLowerInvariant();
            if (GumJsonExtensions.Contains(extension, StringComparer.Ordinal))
            {
                if (
                    !CheckGumJson(
                        pair.Key,
                        pair.Value,
                        bytesByPath,
                        diagnostics,
                        vocabulary ?? ContentVocabulary.BuiltIn
                    )
                )
                {
                    continue;
                }
            }
            else if (extension == ".fnt")
            {
                CheckBitmapFont(pair.Key, pair.Value, bytesByPath, diagnostics);
            }

            files.Add(new UiFile(pair.Key, pair.Value));
        }

        return files.ToImmutable();
    }

    /// <summary>Checks the interface folder and its Gum references, discarding the loaded files.</summary>
    /// <param name="authoringRoot">The authoring root that may hold a <c>ui</c> folder.</param>
    /// <param name="vocabulary">The game's vocabulary, for the names it added to screen files.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    internal static void Validate(
        string authoringRoot,
        CompileDiagnosticBag diagnostics,
        ContentVocabulary? vocabulary = null
    ) => _ = Load(authoringRoot, diagnostics, vocabulary);

    private static bool CheckGumJson(
        string relative,
        byte[] bytes,
        IReadOnlyDictionary<string, byte[]> files,
        CompileDiagnosticBag diagnostics,
        ContentVocabulary vocabulary
    )
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(bytes);
        }
        catch (JsonException exception)
        {
            var line = exception.LineNumber is { } number ? number + 1 : (long?)null;
            var position = exception.BytePositionInLine is { } offset ? offset + 1 : (long?)null;
            var where =
                line is not null && position is not null
                    ? FormattableString.Invariant($" at line {line}, byte {position}")
                    : string.Empty;
            diagnostics.Error(
                CompileDiagnosticCodes.BrokenUiFile,
                FormattableString.Invariant($"The interface file 'ui/{relative}' is not valid JSON{where}."),
                CompileSources.Document("ui/" + relative),
                "Fix the file or open and save the project in the Gum tool."
            );
            return false;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.BrokenUiFile,
                    FormattableString.Invariant($"The interface file 'ui/{relative}' is not a Gum JSON object."),
                    CompileSources.Document("ui/" + relative),
                    "Restore the file from the Gum tool or a backup."
                );
                return false;
            }

            var missing = new HashSet<string>(StringComparer.Ordinal);
            CollectMissing(relative, document.RootElement, files, missing, diagnostics);
            CollectUnknownBindings(relative, document.RootElement, missing, diagnostics, vocabulary);
        }

        return true;
    }

    private static void CollectMissing(
        string relative,
        JsonElement element,
        IReadOnlyDictionary<string, byte[]> files,
        HashSet<string> missing,
        CompileDiagnosticBag diagnostics
    )
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                if (
                    element.TryGetProperty("Name", out var nameElement)
                    && nameElement.ValueKind == JsonValueKind.String
                    && element.TryGetProperty("ValueAsString", out var valueElement)
                    && valueElement.ValueKind == JsonValueKind.String
                )
                {
                    var name = nameElement.GetString() ?? string.Empty;
                    var value = valueElement.GetString() ?? string.Empty;
                    if (value.Length > 0)
                    {
                        var isImage =
                            name.EndsWith("SourceFile", StringComparison.Ordinal)
                            || name.EndsWith("Texture", StringComparison.Ordinal);
                        var isFont = name is "Font" || name.EndsWith(".Font", StringComparison.Ordinal);
                        if (isImage)
                        {
                            CheckReference(relative, value, files, missing, diagnostics, "image");
                        }
                        else if (isFont && LooksLikePath(value, FontExtensions))
                        {
                            CheckReference(relative, value, files, missing, diagnostics, "font");
                        }
                    }
                }

                foreach (var property in element.EnumerateObject())
                {
                    CollectMissing(relative, property.Value, files, missing, diagnostics);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    CollectMissing(relative, item, files, missing, diagnostics);
                }

                break;
            default:
                break;
        }
    }

    private static void CollectUnknownBindings(
        string relative,
        JsonElement element,
        HashSet<string> reported,
        CompileDiagnosticBag diagnostics,
        ContentVocabulary vocabulary
    )
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                if (
                    element.TryGetProperty("Name", out var nameElement)
                    && nameElement.ValueKind == JsonValueKind.String
                    && element.TryGetProperty("ValueAsString", out var valueElement)
                    && valueElement.ValueKind == JsonValueKind.String
                )
                {
                    var name = nameElement.GetString() ?? string.Empty;
                    var value = valueElement.GetString() ?? string.Empty;
                    var variable = name[(name.LastIndexOf('.', StringComparison.Ordinal) + 1)..];
                    if (
                        value.Length > 0
                        && variable is "ValueName" or "ActionName" or "VisibleName" or "ListName"
                        && !InterfaceBindingNames.Knows(variable, value)
                        && !vocabulary.KnowsWindowName(variable, value)
                        && reported.Add("binding\u0000" + variable + "\u0000" + value)
                    )
                    {
                        diagnostics.Error(
                            CompileDiagnosticCodes.UnknownUiBinding,
                            FormattableString.Invariant(
                                $"The interface file 'ui/{relative}' uses the unknown {variable} '{value}'."
                            ),
                            CompileSources.Document("ui/" + relative),
                            "Use a name from interface-bindings.json or add the name with a client module."
                        );
                    }
                }

                foreach (var property in element.EnumerateObject())
                {
                    CollectUnknownBindings(relative, property.Value, reported, diagnostics, vocabulary);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    CollectUnknownBindings(relative, item, reported, diagnostics, vocabulary);
                }

                break;
            default:
                break;
        }
    }

    private static void CheckReference(
        string relative,
        string value,
        IReadOnlyDictionary<string, byte[]> files,
        HashSet<string> missing,
        CompileDiagnosticBag diagnostics,
        string kind
    )
    {
        var path = value.Replace('\\', '/').TrimStart('/');
        if (path.StartsWith("./", StringComparison.Ordinal))
        {
            path = path[2..];
        }

        if (files.ContainsKey(path) || !missing.Add(kind + "\u0000" + path))
        {
            return;
        }

        diagnostics.Error(
            CompileDiagnosticCodes.MissingUiFile,
            FormattableString.Invariant($"The interface file 'ui/{relative}' uses the missing {kind} '{value}'."),
            CompileSources.Document("ui/" + relative),
            FormattableString.Invariant($"Add ui/{path} to the game folder or correct the name.")
        );
    }

    private static bool LooksLikePath(string value, string[] extensions) =>
        value.Contains('/', StringComparison.Ordinal)
        || value.Contains('\\', StringComparison.Ordinal)
        || extensions.Contains(Path.GetExtension(value), StringComparer.OrdinalIgnoreCase);

    private static void CheckBitmapFont(
        string relative,
        byte[] bytes,
        Dictionary<string, byte[]> files,
        CompileDiagnosticBag diagnostics
    )
    {
        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.BrokenUiFile,
                FormattableString.Invariant($"The bitmap font 'ui/{relative}' is not readable text."),
                CompileSources.Document("ui/" + relative),
                "Regenerate the font cache in the Gum tool."
            );
            return;
        }

        var folder = Path.GetDirectoryName(relative)?.Replace('\\', '/') ?? string.Empty;
        var hasGlyphs = false;
        var hasPage = false;
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("common ", StringComparison.Ordinal))
            {
                hasGlyphs = true;
            }
            else if (line.StartsWith("char ", StringComparison.Ordinal))
            {
                hasGlyphs = true;
            }
            else if (line.StartsWith("page ", StringComparison.Ordinal))
            {
                var start = line.IndexOf("file=\"", StringComparison.Ordinal);
                var end = start < 0 ? -1 : line.IndexOf('"', start + 6, StringComparison.Ordinal);
                if (start < 0 || end < 0)
                {
                    continue;
                }

                hasPage = true;
                var pageName = line[(start + 6)..end];
                var pagePath = folder.Length == 0 ? pageName : folder + "/" + pageName;
                if (!files.ContainsKey(pagePath))
                {
                    diagnostics.Error(
                        CompileDiagnosticCodes.MissingUiFile,
                        FormattableString.Invariant(
                            $"The bitmap font 'ui/{relative}' uses the missing image '{pageName}'."
                        ),
                        CompileSources.Document("ui/" + relative),
                        FormattableString.Invariant($"Add ui/{pagePath} or regenerate the font cache in the Gum tool.")
                    );
                }
            }
        }

        if (!hasGlyphs || !hasPage)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.BrokenUiFile,
                FormattableString.Invariant($"The bitmap font 'ui/{relative}' is not a readable BMFont."),
                CompileSources.Document("ui/" + relative),
                "Regenerate the font cache in the Gum tool."
            );
        }
    }

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
}
