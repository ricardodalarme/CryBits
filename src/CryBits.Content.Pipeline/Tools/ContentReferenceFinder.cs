using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;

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
            Walk(root, value => value is LocalizationKey candidate && candidate == key, references);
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
            Walk(root, value => MatchesContentId(value, typeof(T), id.Value), references);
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

        if (ContentType.Find(kind, ModuleTypes) is { } type)
        {
            if (
                type.RecordType == typeof(StatDefinition)
                && (!Guid.TryParse(target, out var statId) || statId == Guid.Empty)
            )
            {
                if (string.IsNullOrWhiteSpace(target) || target.Length > StatDefinition.MaxCount * 32)
                {
                    throw new ContentToolException(
                        "content.stat.invalid-key",
                        "A stat target must be a UUID or a stat key such as 'luck'."
                    );
                }

                var key = target.Trim();
                foreach (var root in Roots(snapshot))
                {
                    Walk(root, value => MatchesStatKey(value, key), references);
                }

                foreach (var definition in snapshot.Definitions.Stats.Items)
                {
                    if (FormulaNames(definition.Formula, key))
                    {
                        references.Add(
                            new ReferenceUsage(
                                FormattableString.Invariant($"stat/{definition.Id.Value:D}.formula"),
                                "stat",
                                definition.Id.Value.ToString("D")
                            )
                        );
                    }
                }
            }
            else
            {
                var id = ParseTargetId(kind, target);
                var targetType = type.RecordType;
                foreach (var root in Roots(snapshot))
                {
                    Walk(root, value => MatchesContentId(value, targetType, id), references);
                }
            }
        }
        else if (IsKind(kind, "map", "maps"))
        {
            var id = ParseTargetId(kind, target);
            foreach (var root in Roots(snapshot))
            {
                Walk(root, value => MatchesStructId<MapId>(value, id), references);
            }
        }
        else if (IsKind(kind, "asset", "assets"))
        {
            var id = ParseTargetId(kind, target);
            foreach (var root in Roots(snapshot))
            {
                Walk(root, value => MatchesStructId<AssetId>(value, id), references);
            }
        }
        else if (IsKind(kind, "localization", "localizations", "text", "key"))
        {
            if (string.IsNullOrWhiteSpace(target))
            {
                throw new ContentToolException(
                    "content.localization.invalid-key",
                    "A localization key must be non-empty."
                );
            }

            var key = new LocalizationKey(target);
            foreach (var root in Roots(snapshot))
            {
                Walk(root, value => value is LocalizationKey candidate && candidate == key, references);
            }
        }
        else
        {
            throw new ContentToolException(
                "content.kind.unknown",
                FormattableString.Invariant(
                    $"'{kind}' is not a reference kind. Use a definition kind, map, asset, or localization."
                )
            );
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
                FormattableString.Invariant($"'{target}' is not a non-empty UUID for kind '{kind}'.")
            );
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

    private static bool MatchesStatKey(object value, string key) =>
        value is StatModifier modifier && string.Equals(modifier.StatKey, key, StringComparison.Ordinal);

    private static bool FormulaNames(string? formula, string key) =>
        formula is not null
        && StatFormula.TryValidate(formula, out var identifiers, out _)
        && identifiers.Contains(key);

    private static IEnumerable<RootDocument> Roots(ContentSnapshot snapshot)
    {
        foreach (var catalog in snapshot.Definitions.Catalogs)
        {
            var type = ContentType.Of(catalog.DefinitionType);
            foreach (var definition in catalog.Definitions)
            {
                yield return new RootDocument(type.Name, type.IdOf(definition), definition);
            }
        }

        foreach (var map in snapshot.Maps.Items)
        {
            yield return new RootDocument("map", map.Definition.Id.Value, map.Definition);
        }
    }

    private static void Walk(RootDocument root, Func<object, bool> match, List<ReferenceUsage> references) =>
        ContentWalk.Visit(root.Value, site =>
        {
            if (!match(site.Value))
            {
                return true;
            }

            references.Add(new ReferenceUsage($"{root.Label}.{site.Field}", root.Kind, root.IdText));
            return false;
        });

    private static bool MatchesContentId(object value, Type targetDefinitionType, Guid targetId) =>
        ContentWalk.IsDefinitionReference(value, out var target, out var id)
        && target == targetDefinitionType
        && id == targetId;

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
