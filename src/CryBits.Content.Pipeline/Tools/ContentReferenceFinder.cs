using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using System.Collections;
using System.Reflection;

namespace CryBits.Content.Pipeline.Tools;

/// <summary>One place in the content that references a definition, map, asset, or text key.</summary>
/// <param name="Source">The referencing document and field path, such as <c>class/{id}.startingItems[0].item</c>.</param>
/// <param name="Kind">The referencing root kind, such as <c>item</c> or <c>map</c>.</param>
/// <param name="Id">The referencing root identity.</param>
public sealed record ReferenceUsage(string Source, string Kind, string Id);

public sealed partial class ContentProject
{
    /// <summary>Finds every built-in definition or map of a snapshot that uses a localization key.</summary>
    /// <param name="snapshot">The content to search.</param>
    /// <param name="key">The localization key looked for.</param>
    /// <returns>One use for each root document that references the key.</returns>
    public static IReadOnlyList<ReferenceUsage> UsesOfLocalizationKey(ContentSnapshot snapshot, LocalizationKey key)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (key.IsEmpty)
        {
            return [];
        }

        var references = new List<ReferenceUsage>();
        foreach (var root in Roots(snapshot))
        {
            Walk(root, root.Value, null, 0, value => value is LocalizationKey candidate && candidate == key, references);
        }

        return [.. references.DistinctBy(static usage => (usage.Kind, usage.Id))];
    }

    /// <summary>Finds every built-in definition of a snapshot that names one definition.</summary>
    /// <param name="snapshot">The content to search.</param>
    /// <param name="id">The definition looked for.</param>
    /// <returns>One use for each definition that names it.</returns>
    public static IReadOnlyList<ReferenceUsage> UsesOfDefinition<T>(ContentSnapshot snapshot, ContentId<T> id)
        where T : Definition<T>
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var references = new List<ReferenceUsage>();
        foreach (var root in Roots(snapshot))
        {
            Walk(root, root.Value, null, 0, value => MatchesContentId(value, typeof(T), id.Value), references);
        }

        return [.. references.DistinctBy(static usage => (usage.Kind, usage.Id))];
    }

    /// <summary>Finds every reference to one definition, map, asset, or localization key.</summary>
    /// <remarks>
    /// Module-defined definition roots are loaded by the runtime module loader and are not part of the
    /// folder draft yet, so this search covers built-in definitions, maps, assets and localization.
    /// </remarks>
    /// <param name="kind">
    /// A definition kind (<c>item</c>, <c>npc</c>, and so on), <c>map</c>, <c>asset</c>, or
    /// <c>localization</c>.
    /// </param>
    /// <param name="target">The target UUID, or the localization key when <paramref name="kind"/> is localization.</param>
    /// <returns>The references in deterministic order.</returns>
    /// <exception cref="ContentToolException">The kind or target is invalid.</exception>
    public IReadOnlyList<ReferenceUsage> FindUses(string kind, string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var snapshot = Snapshot;
        var references = new List<ReferenceUsage>();

        if (ContentKinds.TryParse(kind, out var definitionKind))
        {
            if (definitionKind == DefinitionKind.Stat
                && (!Guid.TryParse(target, out var statId) || statId == Guid.Empty))
            {
                if (string.IsNullOrWhiteSpace(target) || target.Length > StatDefinition.MaxCount * 32)
                {
                    throw new ContentToolException(
                        "content.stat.invalid-key",
                        "A stat target must be a UUID or a stat key such as 'luck'.");
                }

                var key = target.Trim();
                foreach (var root in Roots(snapshot))
                {
                    Walk(root, root.Value, null, 0, value => MatchesStatKey(value, key), references);
                }

                foreach (var definition in snapshot.Definitions.Stats.Items)
                {
                    if (FormulaNames(definition.Formula, key))
                    {
                        references.Add(new ReferenceUsage(
                            FormattableString.Invariant($"stat/{definition.Id.Value:D}.formula"),
                            "stat",
                            definition.Id.Value.ToString("D")));
                    }
                }
            }
            else
            {
                var id = ParseTargetId(kind, target);
                var targetType = DefinitionTypeOf(definitionKind);
                foreach (var root in Roots(snapshot))
                {
                    Walk(root, root.Value, null, 0, value =>
                        MatchesContentId(value, targetType, id), references);
                }
            }
        }
        else if (IsKind(kind, "map", "maps"))
        {
            var id = ParseTargetId(kind, target);
            foreach (var root in Roots(snapshot))
            {
                Walk(root, root.Value, null, 0, value => MatchesStructId<MapId>(value, id), references);
            }
        }
        else if (IsKind(kind, "asset", "assets"))
        {
            var id = ParseTargetId(kind, target);
            foreach (var root in Roots(snapshot))
            {
                Walk(root, root.Value, null, 0, value => MatchesStructId<AssetId>(value, id), references);
            }
        }
        else if (IsKind(kind, "localization", "localizations", "text", "key"))
        {
            if (string.IsNullOrWhiteSpace(target))
            {
                throw new ContentToolException(
                    "content.localization.invalid-key",
                    "A localization key must be non-empty.");
            }

            var key = new LocalizationKey(target);
            foreach (var root in Roots(snapshot))
            {
                Walk(root, root.Value, null, 0, value =>
                    value is LocalizationKey candidate && candidate == key, references);
            }
        }
        else
        {
            throw new ContentToolException(
                "content.kind.unknown",
                FormattableString.Invariant(
                    $"'{kind}' is not a reference kind. Use a definition kind, map, asset, or localization."));
        }

        return references
            .GroupBy(static usage => usage.Source, StringComparer.Ordinal)
            .Select(static group => group.First())
            .OrderBy(static usage => usage.Source, StringComparer.Ordinal)
            .ToArray();
    }

    private static Guid ParseTargetId(string kind, string target)
    {
        if (!Guid.TryParse(target, out var id) || id == Guid.Empty)
        {
            throw new ContentToolException(
                "content.id.invalid",
                FormattableString.Invariant(
                    $"'{target}' is not a non-empty UUID for kind '{kind}'."));
        }

        return id;
    }

    private static bool IsKind(string value, params string[] names)
    {
        foreach (var name in names)
        {
            if (string.Equals(value, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static Type DefinitionTypeOf(DefinitionKind kind) => DefinitionKinds.TypeOf(kind);

    private static bool MatchesStatKey(object value, string key) =>
        value is StatModifier modifier && string.Equals(modifier.StatKey, key, StringComparison.Ordinal);

    private static bool FormulaNames(string? formula, string key) =>
        formula is not null
        && StatFormula.TryValidate(formula, out var identifiers, out _)
        && identifiers.Contains(key);

    private static IEnumerable<RootDocument> Roots(ContentSnapshot snapshot)
    {
        foreach (var definition in snapshot.Definitions.Classes.Items)
        {
            yield return new RootDocument("class", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.Items.Items)
        {
            yield return new RootDocument("item", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.Npcs.Items)
        {
            yield return new RootDocument("npc", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.Shops.Items)
        {
            yield return new RootDocument("shop", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.Tilesets.Items)
        {
            yield return new RootDocument("tileset", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.Get<DialogueDefinition>().Items)
        {
            yield return new RootDocument("dialogue", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.Get<SpellDefinition>().Items)
        {
            yield return new RootDocument("spell", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.Get<StatusDefinition>().Items)
        {
            yield return new RootDocument("status", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.VisualEffects.Items)
        {
            yield return new RootDocument("visual-effect", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.Events.Items)
        {
            yield return new RootDocument("event", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.Get<QuestDefinition>().Items)
        {
            yield return new RootDocument("quest", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.Stats.Items)
        {
            yield return new RootDocument("stat", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.Vitals.Items)
        {
            yield return new RootDocument("vital", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.EquipmentSlots.Items)
        {
            yield return new RootDocument("slot", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.ItemCategories.Items)
        {
            yield return new RootDocument("category", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.DamageTypes.Items)
        {
            yield return new RootDocument("damageType", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.Rarities.Items)
        {
            yield return new RootDocument("rarity", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.Weathers.Items)
        {
            yield return new RootDocument("weather", definition.Id.Value, definition);
        }

        foreach (var definition in snapshot.Definitions.LootTables.Items)
        {
            yield return new RootDocument("loot-table", definition.Id.Value, definition);
        }

        foreach (var map in snapshot.Maps.Items)
        {
            yield return new RootDocument("map", map.Definition.Id.Value, map.Definition);
        }
    }

    private static void Walk(
        RootDocument root,
        object? value,
        string? path,
        int depth,
        Func<object, bool> match,
        List<ReferenceUsage> references)
    {
        if (value is null || depth > 24)
        {
            return;
        }

        if (depth > 0 && match(value))
        {
            references.Add(new ReferenceUsage(
                string.IsNullOrEmpty(path) ? root.Label : $"{root.Label}.{path}",
                root.Kind,
                root.IdText));
            return;
        }

        if (value is string || value.GetType().IsPrimitive || value.GetType().IsEnum)
        {
            return;
        }

        if (value is IEnumerable sequence)
        {
            var index = 0;
            foreach (var element in sequence)
            {
                if (element is not null)
                {
                    Walk(
                        root,
                        element,
                        FormattableString.Invariant($"{path}[{index}]"),
                        depth + 1,
                        match,
                        references);
                }

                index++;
                if (index > 4096)
                {
                    break;
                }
            }

            return;
        }

        var type = value.GetType();
        if (!IsTraversable(type, root.Value.GetType()))
        {
            return;
        }

        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (property.GetIndexParameters().Length > 0 ||
                property.PropertyType.IsByRefLike ||
                (depth == 0 && (string.Equals(property.Name, "Id", StringComparison.Ordinal) ||
                    string.Equals(property.Name, "Chunks", StringComparison.Ordinal))))
            {
                continue;
            }

            var child = property.GetValue(value);
            if (child is null)
            {
                continue;
            }

            var childPath = string.IsNullOrEmpty(path)
                ? Camel(property.Name)
                : $"{path}.{Camel(property.Name)}";
            Walk(root, child, childPath, depth + 1, match, references);
        }
    }

    private static string Camel(string name) =>
        name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];

    private static bool IsTraversable(Type type, Type rootType)
    {
        if (type.Namespace is { } ns &&
            (ns.StartsWith("CryBits.Content", StringComparison.Ordinal) ||
             ns.StartsWith("CryBits.Core.Ids", StringComparison.Ordinal)))
        {
            return true;
        }

        var assemblyName = type.Assembly.GetName().Name ?? string.Empty;
        if (assemblyName is "System" or "mscorlib" or "netstandard" ||
            assemblyName.StartsWith("System.", StringComparison.Ordinal) ||
            assemblyName.StartsWith("Microsoft.", StringComparison.Ordinal))
        {
            return false;
        }

        // Any non-framework type can belong to a module assembly loaded for the project.
        return type.Assembly == rootType.Assembly || type.Namespace is not null;
    }

    private static bool MatchesContentId(object value, Type targetDefinitionType, Guid targetId)
    {
        var type = value.GetType();
        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(ContentId<>))
        {
            return false;
        }

        if (type.GetGenericArguments()[0] != targetDefinitionType)
        {
            return false;
        }

        return type.GetProperty("Value")?.GetValue(value) is Guid valueId && valueId == targetId;
    }

    private static bool MatchesStructId<TId>(object value, Guid targetId)
        where TId : struct
    {
        if (value.GetType() != typeof(TId))
        {
            return false;
        }

        return value.GetType().GetProperty("Value")?.GetValue(value) is Guid valueId && valueId == targetId;
    }

    private sealed record RootDocument(string Kind, Guid Id, object Value)
    {
        public string IdText { get; } = Id.ToString("D");

        public string Label { get; } = FormattableString.Invariant($"{Kind}/{Id:D}");
    }
}
