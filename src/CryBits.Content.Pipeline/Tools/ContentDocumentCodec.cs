using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Serialization;
using CryBits.Content.Pipeline.Authoring;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Rules;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CryBits.Content.Pipeline.Tools;

/// <summary>Converts tool JSON to and from the immutable content model.</summary>
/// <remarks>
/// The tools author the same JSON shapes the content compiler reads. Parsing goes through the
/// authoring DTOs and mappers, so every field validation, enum check, and effect discriminator matches
/// a real compile instead of a second schema.
/// </remarks>
internal static class ContentDocumentCodec
{
    private static readonly Dictionary<Type, Dictionary<string, Type>> FieldCache = [];

    internal static object ParseDefinition(
        DefinitionKind kind,
        JsonObject fields,
        EffectRegistry effects,
        string source)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(effects);
        var list = ListOf(kind);
        RequireKnownNames(list, fields, effects);
        var diagnostics = new CompileDiagnosticBag();
        var element = JsonSerializer.SerializeToElement(fields);
        if (DefinitionJson.ReadOne(element, list, source, effects, diagnostics) is { } definition)
        {
            return definition;
        }

        var found = diagnostics.ToImmutableSorted();
        throw found.Any(static diagnostic => diagnostic.Code == CompileDiagnosticCodes.UnknownField)
            ? new ContentToolException("content.field.unknown", string.Join(Environment.NewLine, found.Select(static diagnostic => diagnostic.Message)))
            : Invalid(diagnostics);
    }

    internal static JsonObject WriteDefinition(object definition, EffectRegistry effects)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(effects);
        return DefinitionJson.WriteOne(definition, effects);
    }

    private static DefinitionList ListOf(DefinitionKind kind) =>
        DefinitionList.All.FirstOrDefault(list => list.RecordType.Name == kind + "Definition")
        ?? throw new ContentToolException(
            "content.kind.unknown",
            FormattableString.Invariant($"'{kind}' is not a definition kind."));

    // The reader refuses unknown names too, but a patch that removes a field never reaches it.
    private static void RequireKnownNames(DefinitionList list, JsonObject fields, EffectRegistry? effects = null)
    {
        var known = FieldNames(list, effects);
        foreach (var pair in fields)
        {
            if (!known.Contains(pair.Key, StringComparer.Ordinal))
            {
                throw new ContentToolException(
                    "content.field.unknown",
                    FormattableString.Invariant(
                        $"The field '{pair.Key}' is not part of {list.Name}. Fields: {string.Join(", ", known.Order(StringComparer.Ordinal))}. Call describe_fields for details."));
            }
        }
    }

    private static string[] FieldNames(DefinitionList list, EffectRegistry? effects = null) =>
        [.. ContentJson.Options(effects).GetTypeInfo(list.RecordType).Properties.Select(static property => property.Name)];

    internal static GameRules ParseRules(JsonObject fields, string source)
    {
        ArgumentNullException.ThrowIfNull(fields);
        RequireKnownFields(typeof(RulesDocumentDto), fields, "rules");
        var bytes = Encoding.UTF8.GetBytes(fields.ToJsonString());
        var diagnostics = new CompileDiagnosticBag();
        var dto = AuthoringJson.Read(
            bytes,
            source,
            AuthoringJsonContext.Default.RulesDocumentDto,
            diagnostics);
        if (dto is null)
        {
            throw Invalid(diagnostics);
        }

        var mapped = RulesMapper.Map(source, dto, diagnostics);
        if (diagnostics.HasErrors)
        {
            throw Invalid(diagnostics);
        }

        return mapped.Rules;
    }

    /// <summary>Writes the rule tunables and fallback locale in the rules JSON shape.</summary>
    /// <param name="rules">The rule tunables.</param>
    /// <param name="fallbackLocale">The localization fallback locale.</param>
    /// <returns>The authoring rules object.</returns>
    internal static JsonObject WriteRules(GameRules rules, string fallbackLocale)
    {
        var json = RulesJson.Write(rules);
        json["fallbackLocale"] = fallbackLocale;
        return json;
    }

    /// <summary>Returns the authoring field names accepted for a definition kind.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <returns>The accepted camelCase top-level field names.</returns>
    internal static IReadOnlyList<string> FieldsOf(DefinitionKind kind) => FieldNames(ListOf(kind));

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
    internal static void RequireKnownPatch(DefinitionKind kind, JsonObject changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        RequireKnownNames(ListOf(kind), changes);
    }

    internal static void RequireKnownRulesPatch(JsonObject fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        RequireKnownFields(typeof(RulesDocumentDto), fields, "rules");
    }

    /// <summary>Builds the invalid-input exception from a diagnostic bag.</summary>
    /// <param name="diagnostics">The diagnostics produced while parsing or mapping.</param>
    /// <returns>The tool exception with readable lines.</returns>
    internal static ContentToolException Invalid(CompileDiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        var lines = diagnostics.ToImmutableSorted()
            .Where(static diagnostic => diagnostic.Severity == CryBits.Core.Diagnostics.DiagnosticSeverity.Error)
            .Select(static diagnostic => FormattableString.Invariant($"{diagnostic.Code}: {diagnostic.Message}"))
            .ToArray();
        var text = lines.Length == 0
            ? "The content fields are invalid."
            : string.Join(Environment.NewLine, lines);
        return new ContentToolException("content.document.invalid", text);
    }

    private static void RequireKnownFields(Type dtoType, JsonObject fields, string label) =>
        RequireKnownFields(dtoType, fields, label, string.Empty);

    private static void RequireKnownFields(Type dtoType, JsonObject fields, string label, string path)
    {
        var allowed = FieldsOf(dtoType);
        foreach (var pair in fields)
        {
            var location = string.IsNullOrEmpty(path)
                ? pair.Key
                : FormattableString.Invariant($"{path}.{pair.Key}");
            if (!allowed.TryGetValue(pair.Key, out var propertyType))
            {
                throw new ContentToolException(
                    "content.field.unknown",
                    FormattableString.Invariant(
                        $"The field '{location}' is not part of {label}. Fields: {string.Join(", ", allowed.Keys.Order(StringComparer.Ordinal))}. Call describe_fields for details."));
            }

            if (pair.Value is not null)
            {
                ValidateValue(propertyType, pair.Value, label, location);
            }
        }
    }

    private static void ValidateValue(Type propertyType, JsonNode value, string label, string path)
    {
        propertyType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
        if (propertyType == typeof(JsonElement) || propertyType == typeof(JsonElement?))
        {
            return;
        }

        if (typeof(System.Collections.IDictionary).IsAssignableFrom(propertyType))
        {
            return;
        }

        if (TryElementType(propertyType, out var elementType))
        {
            if (value is not JsonArray array ||
                elementType == typeof(JsonElement) ||
                elementType == typeof(object) ||
                !IsDtoType(elementType))
            {
                return;
            }

            for (var index = 0; index < array.Count; index++)
            {
                if (array[index] is JsonObject element)
                {
                    RequireKnownFields(
                        elementType,
                        element,
                        label,
                        FormattableString.Invariant($"{path}[{index}]"));
                }
            }

            return;
        }

        if (value is JsonObject nested && IsDtoType(propertyType))
        {
            RequireKnownFields(propertyType, nested, label, path);
        }
    }

    private static bool TryElementType(Type type, out Type elementType)
    {
        elementType = type;
        if (!type.IsGenericType)
        {
            return false;
        }

        var definition = type.GetGenericTypeDefinition();
        if (definition == typeof(List<>) ||
            definition == typeof(IReadOnlyList<>) ||
            definition == typeof(IEnumerable<>) ||
            definition == typeof(IList<>) ||
            definition == typeof(IReadOnlyCollection<>) ||
            definition == typeof(IEnumerable<>))
        {
            elementType = type.GetGenericArguments()[0];
            return true;
        }

        return false;
    }

    private static bool IsDtoType(Type type) =>
        type.IsClass && type != typeof(string) && !type.IsAbstract &&
        type.Assembly == typeof(ContentDocumentCodec).Assembly;

    private static Dictionary<string, Type> FieldsOf(Type dtoType)
    {
        lock (FieldCache)
        {
            if (!FieldCache.TryGetValue(dtoType, out var map))
            {
                map = new Dictionary<string, Type>(StringComparer.Ordinal);
                foreach (var property in dtoType.GetProperties(
                             System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public))
                {
                    map[JsonNamingPolicy.CamelCase.ConvertName(property.Name)] = property.PropertyType;
                }

                FieldCache.Add(dtoType, map);
            }

            return map;
        }
    }
}
