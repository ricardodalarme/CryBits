using System.Text.Json;
using System.Text.Json.Nodes;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Authoring;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Rules;
using CryBits.Content.Serialization;

namespace CryBits.Content.Pipeline.Tools;

/// <summary>Converts tool JSON to and from the immutable content model.</summary>
/// <remarks>
/// The tools author the same JSON shapes the content compiler reads. Parsing goes through the
/// authoring DTOs and mappers, so every field validation, enum check, and effect discriminator matches
/// a real compile instead of a second schema.
/// </remarks>
internal static class ContentDocumentCodec
{
    internal static object ParseDefinition(
        ContentType kind,
        JsonObject fields,
        ContentVocabulary effects,
        string source
    )
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(effects);
        var list = kind;
        RequireKnownNames(list, fields, effects);
        var diagnostics = new CompileDiagnosticBag();
        var element = JsonSerializer.SerializeToElement(fields);
        if (DefinitionJson.ReadOne(element, list, source, effects, diagnostics) is { } definition)
        {
            return definition;
        }

        var found = diagnostics.ToImmutableSorted();
        throw found.Any(static diagnostic => diagnostic.Code == CompileDiagnosticCodes.UnknownField)
            ? new ContentToolException(
                "content.field.unknown",
                string.Join(Environment.NewLine, found.Select(static diagnostic => diagnostic.Message))
            )
            : Invalid(diagnostics);
    }

    internal static JsonObject WriteDefinition(object definition, ContentVocabulary effects)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(effects);
        return DefinitionJson.WriteOne(definition, effects);
    }

    // The reader refuses unknown names too, but a patch that removes a field never reaches it.
    private static void RequireKnownNames(ContentType list, JsonObject fields, ContentVocabulary? effects = null)
    {
        var known = FieldNames(list, effects);
        foreach (var pair in fields)
        {
            if (!known.Contains(pair.Key, StringComparer.Ordinal))
            {
                throw new ContentToolException(
                    "content.field.unknown",
                    FormattableString.Invariant(
                        $"The field '{pair.Key}' is not part of {list.ListName}. Fields: {string.Join(", ", known.Order(StringComparer.Ordinal))}. Call describe_fields for details."
                    )
                );
            }
        }
    }

    private static string[] FieldNames(ContentType list, ContentVocabulary? effects = null) =>
        [
            .. ContentJson
                .Options(effects)
                .GetTypeInfo(list.RecordType)
                .Properties.Select(static property => property.Name),
        ];

    internal static GameRules ParseRules(JsonObject fields, string source)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var diagnostics = new CompileDiagnosticBag();
        var content = RulesDocument.Read(fields, source, diagnostics);
        return diagnostics.HasErrors ? throw Invalid(diagnostics) : content.Rules;
    }

    /// <summary>Returns the authoring field names accepted for a definition kind.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <returns>The accepted camelCase top-level field names.</returns>
    internal static IReadOnlyList<string> FieldsOf(ContentType kind) => FieldNames(kind);

    internal static void ApplyPatch(JsonObject target, JsonObject changes)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(changes);

        foreach (var pair in changes)
        {
            if (pair.Value is null)
            {
                target.Remove(pair.Key);
                continue;
            }

            if (pair.Value is JsonObject patch && target[pair.Key] is JsonObject existing)
            {
                ApplyPatch(existing, patch);
                continue;
            }

            target[pair.Key] = pair.Value.DeepClone();
        }
    }

    /// <summary>Applies patch and checks no unknown top-level field was introduced.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <param name="changes">The patch to validate.</param>
    internal static void RequireKnownPatch(ContentType kind, JsonObject changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        RequireKnownNames(kind, changes);
    }

    /// <summary>Refuses a rules patch that names a field no rule has, also one that only removes it.</summary>
    /// <param name="fields">The patch to validate.</param>
    internal static void RequireKnownRulesPatch(JsonObject fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        RequireKnownRules(typeof(GameRules), fields, string.Empty);
    }

    private static void RequireKnownRules(Type type, JsonObject fields, string path)
    {
        var properties = ContentJson.Options().GetTypeInfo(type).Properties;
        foreach (var pair in fields)
        {
            if (path.Length == 0 && pair.Key == "fallbackLocale")
            {
                continue;
            }

            var location = path.Length == 0 ? pair.Key : $"{path}.{pair.Key}";
            var found = properties.FirstOrDefault(property => property.Name == pair.Key)
                ?? throw new ContentToolException(
                    "content.field.unknown",
                    FormattableString.Invariant(
                        $"The field '{location}' is not part of rules. Fields: {string.Join(", ", properties.Select(static property => property.Name).Order(StringComparer.Ordinal))}. Call describe_fields for details."
                    )
                );
            if (pair.Value is JsonObject nested)
            {
                RequireKnownRules(
                    Nullable.GetUnderlyingType(found.PropertyType) ?? found.PropertyType,
                    nested,
                    location
                );
            }
        }
    }

    /// <summary>Builds the invalid-input exception from a diagnostic bag.</summary>
    /// <param name="diagnostics">The diagnostics produced while parsing or mapping.</param>
    /// <returns>The tool exception with readable lines.</returns>
    internal static ContentToolException Invalid(CompileDiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        var lines = diagnostics
            .ToImmutableSorted()
            .Where(static diagnostic => diagnostic.Severity == Core.Diagnostics.DiagnosticSeverity.Error)
            .Select(static diagnostic => FormattableString.Invariant($"{diagnostic.Code}: {diagnostic.Message}"))
            .ToArray();
        var text = lines.Length == 0 ? "The content fields are invalid." : string.Join(Environment.NewLine, lines);
        return new ContentToolException("content.document.invalid", text);
    }
}
