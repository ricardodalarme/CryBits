using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Content.Serialization;
using CryBits.Core.Ids;
using System.Collections.Immutable;
using System.Reflection;
using System.Text;

namespace CryBits.Content.Pipeline.Tools;

/// <summary>Describes the authoring fields of content types, including reflected module definitions.</summary>
/// <remarks>
/// Built-in kinds map to their immutable content types. A module definition is discovered only from
/// the assemblies the host supplies for the requested project; process-wide loaded assemblies are not
/// scanned, so one project's modules do not leak into another call. Field names are the camelCase JSON
/// names, with required markers and enum values. This type never loads a file or assembly itself, so a
/// host decides which module folder is trusted.
/// </remarks>
public static class ContentSchema
{
    private static readonly Dictionary<string, Type> BuiltInKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["class"] = typeof(ClassDefinition),
        ["classes"] = typeof(ClassDefinition),
        ["item"] = typeof(ItemDefinition),
        ["items"] = typeof(ItemDefinition),
        ["npc"] = typeof(NpcDefinition),
        ["npcs"] = typeof(NpcDefinition),
        ["shop"] = typeof(ShopDefinition),
        ["shops"] = typeof(ShopDefinition),
        ["tileset"] = typeof(TilesetDefinition),
        ["tilesets"] = typeof(TilesetDefinition),
        ["dialogue"] = typeof(DialogueDefinition),
        ["dialogues"] = typeof(DialogueDefinition),
        ["quest"] = typeof(QuestDefinition),
        ["quests"] = typeof(QuestDefinition),
        ["stat"] = typeof(StatDefinition),
        ["stats"] = typeof(StatDefinition),
        ["vital"] = typeof(VitalDefinition),
        ["vitals"] = typeof(VitalDefinition),
        ["slot"] = typeof(EquipmentSlotDefinition),
        ["slots"] = typeof(EquipmentSlotDefinition),
        ["equipmentslot"] = typeof(EquipmentSlotDefinition),
        ["category"] = typeof(ItemCategoryDefinition),
        ["categories"] = typeof(ItemCategoryDefinition),
        ["itemcategory"] = typeof(ItemCategoryDefinition),
        ["damagetype"] = typeof(DamageTypeDefinition),
        ["damagetypes"] = typeof(DamageTypeDefinition),
        ["rarity"] = typeof(RarityDefinition),
        ["rarities"] = typeof(RarityDefinition),
        ["weather"] = typeof(WeatherDefinition),
        ["weathers"] = typeof(WeatherDefinition),
        ["variable"] = typeof(VariableDefinition),
        ["variables"] = typeof(VariableDefinition),
        ["status"] = typeof(StatusDefinition),
        ["statuses"] = typeof(StatusDefinition),
        ["event"] = typeof(EventDefinition),
        ["events"] = typeof(EventDefinition),
        ["visualeffect"] = typeof(VisualEffectDefinition),
        ["visualeffects"] = typeof(VisualEffectDefinition),
        ["spell"] = typeof(SpellDefinition),
        ["spells"] = typeof(SpellDefinition),
        ["loottable"] = typeof(LootTableDefinition),
        ["loottables"] = typeof(LootTableDefinition),
        ["map"] = typeof(MapDefinition),
        ["maps"] = typeof(MapDefinition),
        ["rules"] = typeof(GameRules),
    };

    /// <summary>Describes the fields of one content kind or reflected module definition type.</summary>
    /// <param name="kind">A kind name such as <c>item</c>, <c>map</c>, <c>rules</c>, <c>localization</c>, or a module definition name or type name.</param>
    /// <returns>A readable field description in deterministic order.</returns>
    /// <exception cref="ContentToolException">The kind is unknown.</exception>
    public static string Describe(string kind) => Describe(kind, null, null);

    /// <summary>
    /// Describes the fields of one content kind or reflected module definition type, including
    /// definition types from host-supplied module assemblies.
    /// </summary>
    /// <param name="kind">A kind name such as <c>item</c>, <c>map</c>, <c>rules</c>, <c>localization</c>, or a module definition name or type name.</param>
    /// <param name="moduleAssemblies">Assemblies the host loaded from the requested project's trusted module folder, or <see langword="null"/> for built-in kinds only.</param>
    /// <param name="notes">Optional notes about module files the host skipped or could not load.</param>
    /// <returns>A readable field description in deterministic order.</returns>
    /// <exception cref="ContentToolException">The kind is unknown.</exception>
    public static string Describe(
        string kind,
        IEnumerable<Assembly>? moduleAssemblies,
        IEnumerable<string>? notes = null)
    {
        if (string.IsNullOrWhiteSpace(kind))
        {
            throw new ContentToolException("content.kind.unknown", "A content kind or definition type name is required.");
        }

        var key = kind.Trim();
        if (string.Equals(key, "localization", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "text", StringComparison.OrdinalIgnoreCase))
        {
            return """
                localization entry:
                  - locale (required): string, 1 to 32 letters/digits with '-' or '_' separators
                  - key (required): string, non-empty
                  - value: string
                Localization keys referenced by definitions and maps must exist in the fallback locale.
                """;
        }

        if (BuiltInKinds.TryGetValue(key, out var builtIn))
        {
            return DescribeType(builtIn, key.ToLowerInvariant());
        }

        var noteList = notes is null ? [] : new List<string>(notes);
        var types = DiscoverDefinitions(moduleAssemblies, noteList);
        foreach (var candidate in types)
        {
            var attribute = DefinitionAttributeName(candidate);
            if (string.Equals(candidate.Name, key, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(candidate.Name.Replace("Definition", string.Empty, StringComparison.Ordinal), key, StringComparison.OrdinalIgnoreCase) ||
                (attribute is not null && string.Equals(attribute, key, StringComparison.OrdinalIgnoreCase)))
            {
                var label = attribute ?? Camel(candidate.Name);
                return DescribeType(candidate, label);
            }
        }

        var available = types
            .Select(static type => DefinitionAttributeName(type) ?? type.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
        var moduleText = available.Length == 0 ? string.Empty : $" Reflected module definitions: {string.Join(", ", available)}.";
        var noteText = noteList.Count == 0
            ? string.Empty
            : $" Module load notes: {string.Join("; ", noteList)}.";
        throw new ContentToolException(
            "content.type.unknown",
            FormattableString.Invariant(
                $"'{key}' is not a built-in content kind or a reflected definition type. Built-in kinds: class, item, npc, shop, tileset, quest, dialogue, map, rules, localization.{moduleText}{noteText}"));
    }

    private static string DescribeType(Type type, string label)
    {
        var text = new StringBuilder();
        text.Append(FormattableString.Invariant($"{label} ({type.Name}):"));
        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                     .Where(static property => property.GetIndexParameters().Length == 0)
                     .OrderBy(static property => Camel(property.Name), StringComparer.Ordinal))
        {
            var name = Camel(property.Name);
            var description = DescribeProperty(property.PropertyType, 0);
            text.AppendLine();
            text.Append(FormattableString.Invariant(
                $"  - {name}{(IsRequired(type, name) ? " (required)" : string.Empty)}: {description}"));
        }

        return text.ToString();
    }

    // The reader decides what a file must say; a module's own definitions are read by their required members.
    private static bool IsRequired(Type type, string name) =>
        type.Namespace == typeof(ItemDefinition).Namespace
            ? ContentJson.Options().GetTypeInfo(type).Properties.Any(property => property.Name == name && property.IsRequired)
            : type.GetProperties().Any(property => Camel(property.Name) == name
                && property.IsDefined(typeof(System.Runtime.CompilerServices.RequiredMemberAttribute), inherit: true));

    private static string DescribeProperty(Type type, int depth)
    {
        if (type == typeof(string))
        {
            return "string";
        }

        if (type == typeof(bool))
        {
            return "boolean";
        }

        if (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte) ||
            type == typeof(ushort) || type == typeof(uint) || type == typeof(ulong))
        {
            return "integer";
        }

        if (type.IsEnum)
        {
            var names = Enum.GetNames(type).Select(Camel);
            return FormattableString.Invariant($"one of: {string.Join(", ", names)}");
        }

        var underlying = Nullable.GetUnderlyingType(type);
        if (underlying is not null)
        {
            return DescribeProperty(underlying, depth) + "?";
        }

        if (type == typeof(LocalizationKey))
        {
            return "localization key";
        }

        if (type == typeof(AssetId))
        {
            return "asset id (UUID)";
        }

        if (type == typeof(MapId))
        {
            return "map id (UUID)";
        }

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(ContentId<>))
            {
                var target = ((Type)type.GetGenericArguments()[0]).Name.Replace("Definition", string.Empty, StringComparison.Ordinal);
                return FormattableString.Invariant($"{target.ToLowerInvariant()} id (UUID)");
            }

            if (definition == typeof(ImmutableArray<>) || definition == typeof(IReadOnlyList<>) ||
                definition == typeof(List<>) || definition == typeof(IEnumerable<>))
            {
                var element = type.GetGenericArguments()[0];
                if (typeof(Effect).IsAssignableFrom(element))
                {
                    return "array of effect objects with 'type' and kind fields; built-in types: " +
                        string.Join(", ", EffectRegistry.BuiltIn.Names);
                }

                return FormattableString.Invariant($"array of {DescribeProperty(element, depth + 1)}");
            }

            if (definition == typeof(Nullable<>))
            {
                return DescribeProperty(type.GetGenericArguments()[0], depth) + "?";
            }
        }

        if (type.Namespace?.StartsWith("CryBits.Content", StringComparison.Ordinal) == true && depth < 2)
        {
            var fields = type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(static property => property.GetIndexParameters().Length == 0)
                .OrderBy(static property => Camel(property.Name), StringComparer.Ordinal)
                .Select(property => FormattableString.Invariant(
                    $"{Camel(property.Name)}{(IsRequired(type, Camel(property.Name)) ? " (required)" : string.Empty)}: {DescribeProperty(property.PropertyType, depth + 1)}"));
            return FormattableString.Invariant($"{{ {string.Join(", ", fields)} }}");
        }

        return Camel(type.Name);
    }

    private static List<Type> DiscoverDefinitions(
        IEnumerable<Assembly>? moduleAssemblies,
        List<string> notes)
    {
        var assemblies = new List<Assembly>();
        if (moduleAssemblies is not null)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var assembly in moduleAssemblies)
            {
                if (assembly is null)
                {
                    continue;
                }

                var name = assembly.GetName().Name ?? string.Empty;
                if (name.Length == 0 || names.Add(name))
                {
                    assemblies.Add(assembly);
                }
            }
        }

        var types = new List<Type>();
        var seen = new HashSet<Type>();
        foreach (var assembly in assemblies)
        {
            IEnumerable<Type> candidates;
            try
            {
                candidates = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException exception)
            {
                candidates = exception.Types.Where(static type => type is not null)!;
            }
            catch (Exception exception) when (exception is IOException or BadImageFormatException)
            {
                notes.Add(FormattableString.Invariant(
                    $"{(string.IsNullOrEmpty(assembly.GetName().Name) ? "assembly" : assembly.GetName().Name)}: {exception.Message}"));
                continue;
            }

            foreach (var type in candidates)
            {
                if (type is null || type.IsAbstract || !type.IsClass || !seen.Add(type))
                {
                    continue;
                }

                if (IsDefinition(type))
                {
                    types.Add(type);
                }
            }
        }

        return types;
    }

    private static bool IsDefinition(Type type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(Definition<>))
            {
                return true;
            }
        }

        return false;
    }


    private static string? DefinitionAttributeName(Type type)
    {
        foreach (var attribute in type.GetCustomAttributesData())
        {
            if (string.Equals(
                    attribute.AttributeType.FullName,
                    "CryBits.Contracts.Modules.DefinitionAttribute",
                    StringComparison.Ordinal) &&
                attribute.ConstructorArguments.Count == 1 &&
                attribute.ConstructorArguments[0].Value is string name)
            {
                return name;
            }
        }

        return null;
    }

    private static string Camel(string name) =>
        name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
