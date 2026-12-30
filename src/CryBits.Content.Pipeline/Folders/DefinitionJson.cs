using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Serialization;

namespace CryBits.Content.Pipeline.Folders;

/// <summary>
/// Definition files: <c>definitions/items/*.json</c> holding <c>{ "items": [ ... ] }</c>, each entry being the
/// record itself.
/// </summary>
internal static partial class DefinitionJson
{
    /// <summary>Reads one file of a kind's folder, reporting every entry that cannot be read.</summary>
    internal static void Read(
        string path,
        string relativePath,
        ContentType list,
        ContentVocabulary effects,
        CompileDiagnosticBag diagnostics,
        List<object> into
    )
    {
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
                "Check the file permissions and recompile."
            );
            return;
        }

        if (!AuthoringJson.HasValidSyntax(bytes, source, diagnostics))
        {
            return;
        }

        var text = bytes.AsMemory(bytes.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0);
        using var document = JsonDocument.Parse(text);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidDocument,
                "A definition file is a JSON object with one list.",
                source,
                FormattableString.Invariant($"Write {{ \"{list.ListName}\": [ ... ] }}.")
            );
            return;
        }

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Name != list.ListName || property.Value.ValueKind != JsonValueKind.Array)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidDocument,
                    FormattableString.Invariant($"'{property.Name}' is not the list of this folder."),
                    source,
                    FormattableString.Invariant(
                        $"Files in definitions/{list.ListName}/ hold a '{list.ListName}' list. Other kinds go in their own folder."
                    )
                );
                continue;
            }

            var index = 0;
            foreach (var entry in property.Value.EnumerateArray())
            {
                var at = CompileSources.Entry(relativePath, FormattableString.Invariant($"{list.ListName}[{index++}]"));
                if (ReadOne(entry, list, at, effects, diagnostics) is { } definition)
                {
                    into.Add(definition);
                }
            }
        }
    }

    /// <summary>Reads one entry, or reports why it cannot be read.</summary>
    internal static object? ReadOne(
        JsonElement entry,
        ContentType list,
        string source,
        ContentVocabulary effects,
        CompileDiagnosticBag diagnostics
    )
    {
        var definition = ReadValue(entry, list.RecordType, source, effects, diagnostics);
        if (definition is not null && list.IdOf(definition) == Guid.Empty)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                "The field 'id' is required.",
                source,
                "Give the definition its own GUID."
            );
            return null;
        }

        return definition;
    }

    /// <summary>Reads one record, or reports why it cannot be read in words a game maker knows.</summary>
    internal static object? ReadValue(
        JsonElement entry,
        Type type,
        string source,
        ContentVocabulary effects,
        CompileDiagnosticBag diagnostics
    )
    {
        var options = ContentJson.Options(effects);
        try
        {
            var value = entry.Deserialize(type, options);
            if (value is null)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidDocument,
                    "An entry cannot be null.",
                    source,
                    "Remove the entry."
                );
            }

            return value;
        }
        catch (Exception exception)
            when (exception is JsonException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            var (code, message) = Explain(exception, options, effects);
            var path = PathOf(exception);
            // The content model refuses a null entry without saying which list holds it.
            if (
                exception is ArgumentException
                && string.IsNullOrEmpty(path)
                && NullEntry(entry, string.Empty) is { } at
            )
            {
                (message, path) = (FormattableString.Invariant($"A list cannot hold a null entry, at '{at}'."), at);
            }

            var where = string.IsNullOrEmpty(path) ? source : FormattableString.Invariant($"{source}.{path}");
            diagnostics.Error(code, message, where, "Correct the field named and recompile.");
            return null;
        }
    }

    // The first null inside a list, as a path such as looks[0].layers[1].
    private static string? NullEntry(JsonElement element, string path)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            return element
                .EnumerateObject()
                .Select(field => NullEntry(field.Value, path.Length == 0 ? field.Name : $"{path}.{field.Name}"))
                .FirstOrDefault(static found => found is not null);
        }

        if (element.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        return element
            .EnumerateArray()
            .Select(
                (item, index) =>
                {
                    var at = FormattableString.Invariant($"{path}[{index}]");
                    return item.ValueKind == JsonValueKind.Null ? at : NullEntry(item, at);
                }
            )
            .FirstOrDefault(static found => found is not null);
    }

    /// <summary>Every definition of a set as it is written, by list and identity.</summary>
    internal static Dictionary<(string List, Guid Id), JsonObject> All(DefinitionSet set, ContentVocabulary effects)
    {
        var all = new Dictionary<(string, Guid), JsonObject>();
        foreach (var list in ContentType.BuiltIn)
        {
            foreach (var definition in list.Items(set))
            {
                all.Add((list.ListName, list.IdOf(definition)), WriteOne(definition, effects));
            }
        }

        return all;
    }

    /// <summary>One definition as it is written in a file.</summary>
    internal static JsonObject WriteOne(object definition, ContentVocabulary effects) =>
        (JsonObject)JsonSerializer.SerializeToNode(definition, definition.GetType(), ContentJson.Options(effects))!;

    // The serializer names .NET types; a game maker knows fields.
    private static (string Code, string Message) Explain(
        Exception exception,
        JsonSerializerOptions options,
        ContentVocabulary effects
    )
    {
        var message = exception.Message;
        var path = PathOf(exception);
        var at = string.IsNullOrEmpty(path) ? string.Empty : FormattableString.Invariant($" at '{path}'");
        if (UnknownField().Match(message) is { Success: true } unknown)
        {
            return (
                CompileDiagnosticCodes.UnknownField,
                FormattableString.Invariant(
                    $"'{unknown.Groups[1].Value}' is not a field{at}.{FieldsOf(unknown.Groups[2].Value, options, effects)}"
                )
            );
        }

        if (UnknownKind().Match(message) is { Success: true } kind)
        {
            var code =
                path?.Contains("ffects", StringComparison.Ordinal) == true
                    ? CompileDiagnosticCodes.UnknownEffectType
                    : CompileDiagnosticCodes.UnknownEnum;
            return (
                code,
                FormattableString.Invariant(
                    $"'{kind.Groups[1].Value}' is not a known type{at}.{KindsFor(path, options)}"
                )
            );
        }

        if (NoKind().Match(message) is { Success: true } none)
        {
            var (discriminator, names) = Kinds(none.Groups[1].Value, options);
            return (
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"'{discriminator}' is required{at}. Use one of: {names}.")
            );
        }

        if (MissingFields().Match(message) is { Success: true } missing)
        {
            return (
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"Required fields are missing{at}: {missing.Groups[1].Value.TrimEnd('.')}.")
            );
        }

        if (message.Contains("could not be converted", StringComparison.Ordinal))
        {
            return (
                CompileDiagnosticCodes.InvalidDocument,
                FormattableString.Invariant($"The value{at} has the wrong type.")
            );
        }

        var first =
            message.Split(" Path:", 2)[0]
            + (at.Length > 0 ? FormattableString.Invariant($" (field{at})") : string.Empty);
        var found =
            message.Contains(" is not a value of ", StringComparison.Ordinal) ? CompileDiagnosticCodes.UnknownEnum
            : message.StartsWith("An id is written", StringComparison.Ordinal) ? CompileDiagnosticCodes.InvalidId
            : CompileDiagnosticCodes.InvalidValue;
        return (found, first);
    }

    // Only a JsonException carries the path; the others write it into the message.
    private static string? PathOf(Exception exception) =>
        (exception as JsonException)?.Path?.TrimStart('$', '.')
        ?? (
            PathInMessage().Match(exception.Message) is { Success: true } found
                ? found.Groups[1].Value.TrimStart('.')
                : null
        );

    private static (string Discriminator, string Names) Kinds(string baseType, JsonSerializerOptions options)
    {
        var polymorphism = options.GetTypeInfo(typeof(Effect).Assembly.GetType(baseType)!).PolymorphismOptions!;
        return (
            polymorphism.TypeDiscriminatorPropertyName,
            string.Join(", ", polymorphism.DerivedTypes.Select(static derived => (string)derived.TypeDiscriminator!))
        );
    }

    private static string KindsFor(string? path, JsonSerializerOptions options)
    {
        var baseType = path switch
        {
            null => null,
            _ when path.LastIndexOf("ffects[", StringComparison.Ordinal)
                    > path.LastIndexOf("ommands[", StringComparison.Ordinal) => typeof(Effect),
            _ when path.LastIndexOf("onditions[", StringComparison.Ordinal)
                    > path.LastIndexOf("ommands[", StringComparison.Ordinal) => typeof(Condition),
            _ => typeof(EventCommand),
        };
        return baseType is null ? string.Empty : " Use one of: " + Kinds(baseType.FullName!, options).Names + ".";
    }

    private static string FieldsOf(string typeName, JsonSerializerOptions options, ContentVocabulary effects)
    {
        var type = typeof(Effect).Assembly.GetType(typeName)
            ?? effects
                .Names.Select(name => effects.TryGetType(name, out var found) ? found : null)
                .FirstOrDefault(found => found?.FullName == typeName);
        return type is null
            ? string.Empty
            : " The fields are: "
                + string.Join(", ", options.GetTypeInfo(type).Properties.Select(static property => property.Name))
                + ".";
    }

    [GeneratedRegex("Path: \\$([^ |]*)")]
    private static partial Regex PathInMessage();

    [GeneratedRegex("type '([^']+)' must specify a type discriminator")]
    private static partial Regex NoKind();

    [GeneratedRegex("The JSON property '([^']+)' could not be mapped to any .NET member contained in type '([^']+)'")]
    private static partial Regex UnknownField();

    [GeneratedRegex("unrecognized type discriminator id '([^']+)'")]
    private static partial Regex UnknownKind();

    [GeneratedRegex("missing required properties(?: including)?: (.+)")]
    private static partial Regex MissingFields();
}
