using CryBits.Content.Definitions;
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
    private static readonly Dictionary<DefinitionKind, (string List, Type Dto)> Shapes = new()
    {
        [DefinitionKind.Class] = ("classes", typeof(ClassDto)),
        [DefinitionKind.Item] = ("items", typeof(ItemDto)),
        [DefinitionKind.Npc] = ("npcs", typeof(NpcDto)),
        [DefinitionKind.Shop] = ("shops", typeof(ShopDto)),
        [DefinitionKind.Tileset] = ("tilesets", typeof(TilesetDto)),
        [DefinitionKind.Dialogue] = ("dialogues", typeof(DialogueDto)),
        [DefinitionKind.Quest] = ("quests", typeof(QuestDto)),
        [DefinitionKind.Stat] = ("stats", typeof(StatDto)),
        [DefinitionKind.Vital] = ("vitals", typeof(VitalDto)),
        [DefinitionKind.EquipmentSlot] = ("equipmentSlots", typeof(EquipmentSlotDto)),
        [DefinitionKind.ItemCategory] = ("itemCategories", typeof(ItemCategoryDto)),
        [DefinitionKind.DamageType] = ("damageTypes", typeof(DamageTypeDto)),
        [DefinitionKind.Rarity] = ("rarities", typeof(RarityDto)),
        [DefinitionKind.Weather] = ("weathers", typeof(WeatherDto)),
        [DefinitionKind.Variable] = ("variables", typeof(VariableDto)),
        [DefinitionKind.Status] = ("statuses", typeof(StatusDto)),
        [DefinitionKind.Spell] = ("spells", typeof(SpellDto)),
        [DefinitionKind.LootTable] = ("lootTables", typeof(LootTableDto)),
        [DefinitionKind.Event] = ("events", typeof(EventDto)),
        [DefinitionKind.VisualEffect] = ("visualEffects", typeof(VisualEffectDto)),
    };

    private static readonly Dictionary<Type, Dictionary<string, Type>> FieldCache = [];

    /// <summary>Parses one definition JSON object for a kind.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <param name="fields">The authoring fields, including a non-empty <c>id</c>.</param>
    /// <param name="effects">The effect registry that recognizes custom effects.</param>
    /// <param name="source">The diagnostic source label.</param>
    /// <returns>The typed definition.</returns>
    /// <exception cref="ContentToolException">The fields do not match the authoring schema.</exception>
    internal static object ParseDefinition(
        DefinitionKind kind,
        JsonObject fields,
        EffectRegistry effects,
        string source)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(effects);
        if (!Shapes.TryGetValue(kind, out var shape))
        {
            throw new ContentToolException(
                "content.kind.unknown",
                FormattableString.Invariant($"'{kind}' is not a definition kind."));
        }

        RequireKnownFields(shape.Dto, fields, kind.ToString().ToLowerInvariant());
        var document = new JsonObject { [shape.List] = new JsonArray(fields.DeepClone()) };
        var bytes = Encoding.UTF8.GetBytes(document.ToJsonString());
        var diagnostics = new CompileDiagnosticBag();
        var dto = AuthoringJson.Read(
            bytes,
            source,
            AuthoringJsonContext.Default.DefinitionDocumentDto,
            diagnostics);
        if (dto is null)
        {
            throw Invalid(diagnostics);
        }

        var mapped = DefinitionMapper.Map(source, dto, diagnostics, effects);
        if (diagnostics.HasErrors)
        {
            throw Invalid(diagnostics);
        }

        var values = kind switch
        {
            DefinitionKind.Class => mapped.Classes.Cast<object>().ToArray(),
            DefinitionKind.Item => mapped.Items.Cast<object>().ToArray(),
            DefinitionKind.Npc => mapped.Npcs.Cast<object>().ToArray(),
            DefinitionKind.Shop => mapped.Shops.Cast<object>().ToArray(),
            DefinitionKind.Tileset => mapped.Tilesets.Cast<object>().ToArray(),
            DefinitionKind.Dialogue => mapped.Dialogues.Cast<object>().ToArray(),
            DefinitionKind.Quest => mapped.Quests.Cast<object>().ToArray(),
            DefinitionKind.Stat => mapped.Stats.Cast<object>().ToArray(),
            DefinitionKind.Vital => mapped.Vitals.Cast<object>().ToArray(),
            DefinitionKind.EquipmentSlot => mapped.EquipmentSlots.Cast<object>().ToArray(),
            DefinitionKind.ItemCategory => mapped.ItemCategories.Cast<object>().ToArray(),
            DefinitionKind.DamageType => mapped.DamageTypes.Cast<object>().ToArray(),
            DefinitionKind.Rarity => mapped.Rarities.Cast<object>().ToArray(),
            DefinitionKind.Weather => mapped.Weathers.Cast<object>().ToArray(),
            DefinitionKind.Variable => mapped.Variables.Cast<object>().ToArray(),
            DefinitionKind.Status => mapped.Statuses.Cast<object>().ToArray(),
            DefinitionKind.Spell => mapped.Spells.Cast<object>().ToArray(),
            DefinitionKind.LootTable => mapped.LootTables.Cast<object>().ToArray(),
            DefinitionKind.Event => mapped.Events.Cast<object>().ToArray(),
            DefinitionKind.VisualEffect => mapped.VisualEffects.Cast<object>().ToArray(),
            _ => [],
        };
        return values.Length == 1
            ? values[0]
            : throw new ContentToolException(
                "content.definition.invalid",
                "The definition fields did not produce exactly one definition.");
    }

    /// <summary>Writes one typed definition in its authoring JSON shape.</summary>
    /// <param name="definition">The typed definition.</param>
    /// <param name="effects">The effect registry that recognizes custom effects.</param>
    /// <returns>The authoring JSON object.</returns>
    internal static JsonObject WriteDefinition(object definition, EffectRegistry effects)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(effects);
        return DefinitionJson.WriteOne(definition, effects);
    }

    /// <summary>Parses a full rules document object.</summary>
    /// <param name="fields">The rules fields, including <c>fallbackLocale</c> and every group.</param>
    /// <param name="source">The diagnostic source label.</param>
    /// <returns>The immutable rule set.</returns>
    /// <exception cref="ContentToolException">The rules do not match the authoring schema.</exception>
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
    internal static IReadOnlyList<string> FieldsOf(DefinitionKind kind) =>
        Shapes.TryGetValue(kind, out var shape)
            ? [.. FieldsOf(shape.Dto).Keys]
            : [];

    /// <summary>Applies a partial JSON object patch onto a target object.</summary>
    /// <param name="target">The object to change.</param>
    /// <param name="changes">The properties to set; a null value removes the property.</param>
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
        if (!Shapes.TryGetValue(kind, out var shape))
        {
            throw new ContentToolException(
                "content.kind.unknown",
                FormattableString.Invariant($"'{kind}' is not a definition kind."));
        }

        RequireKnownFields(shape.Dto, changes, kind.ToString().ToLowerInvariant());
    }

    /// <summary>Checks a rules patch contains only known top-level fields.</summary>
    /// <param name="fields">The rules patch object to inspect.</param>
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
