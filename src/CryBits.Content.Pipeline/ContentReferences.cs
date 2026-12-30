using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline;

/// <summary>One place in the content that references a definition, map, asset, or text key.</summary>
/// <param name="Source">The referencing document and field path, such as <c>class/{id}.startingItems[0].item</c>.</param>
/// <param name="Kind">The referencing root kind, such as <c>item</c> or <c>map</c>.</param>
/// <param name="Id">The referencing root identity.</param>
public sealed record ReferenceUsage(string Source, string Kind, string Id);

/// <summary>Finds the built-in documents of a snapshot that reference a definition or text key.</summary>
public static class ContentReferences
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

    /// <summary>
    /// Removes a definition together with the words only it used, so no translation is left without an owner.
    /// </summary>
    /// <param name="snapshot">The content that holds the definition.</param>
    /// <param name="kind">The kind of the definition.</param>
    /// <param name="id">The definition to remove.</param>
    /// <returns>The edits that make one step to undo.</returns>
    public static ImmutableArray<WorkspaceEdit> Removal(ContentSnapshot snapshot, ContentType kind, Guid id)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(kind);
        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>();
        edits.Add(DefinitionEdit.Remove(kind, id));
        var removed = kind.Items(snapshot.Definitions).FirstOrDefault(definition => kind.IdOf(definition) == id);
        if (removed is null)
        {
            return edits.ToImmutable();
        }

        var keys = new HashSet<LocalizationKey>();
        ContentWalk.Visit(removed, site =>
        {
            if (site.Value is LocalizationKey key && !key.IsEmpty)
            {
                keys.Add(key);
                return false;
            }

            return true;
        });

        var owner = id.ToString("D");
        foreach (var key in keys.Order())
        {
            if (UsesOfLocalizationKey(snapshot, key).Any(use => use.Id != owner))
            {
                continue;
            }

            foreach (var locale in snapshot.Localization.SortedLocales)
            {
                if (snapshot.Localization.Locales[locale].Entries.ContainsKey(key))
                {
                    edits.Add(new SetLocalizationEdit(locale, key, null));
                }
            }
        }

        return edits.ToImmutable();
    }

    /// <summary>Finds every built-in definition of a snapshot that names one definition.</summary>
    /// <param name="snapshot">The content to search.</param>
    /// <param name="id">The definition looked for.</param>
    /// <returns>One use for each definition that names it.</returns>
    public static IReadOnlyList<ReferenceUsage> UsesOfDefinition<T>(ContentSnapshot snapshot, ContentId<T> id)
        where T : Definition<T> => UsesOfDefinition(snapshot, typeof(T), id.Value);

    /// <summary>Finds every built-in definition of a snapshot that names one definition.</summary>
    /// <param name="snapshot">The content to search.</param>
    /// <param name="definitionType">The record type of the definition looked for.</param>
    /// <param name="id">The definition looked for.</param>
    /// <returns>One use for each definition that names it.</returns>
    public static IReadOnlyList<ReferenceUsage> UsesOfDefinition(ContentSnapshot snapshot, Type definitionType, Guid id)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var references = new List<ReferenceUsage>();
        foreach (var root in Roots(snapshot))
        {
            Walk(root, value => MatchesContentId(value, definitionType, id), references);
        }

        return [.. references.DistinctBy(static usage => (usage.Kind, usage.Id))];
    }

    /// <summary>Finds every place in another definition or map that leads to one map, such as a warp.</summary>
    /// <param name="snapshot">The content to search.</param>
    /// <param name="map">The map looked for.</param>
    /// <returns>One use for each place, so one document can appear more than once.</returns>
    public static IReadOnlyList<ReferenceUsage> UsesOfMap(ContentSnapshot snapshot, MapId map)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var references = new List<ReferenceUsage>();
        foreach (var root in Roots(snapshot).Where(root => root.Id != map.Value))
        {
            Walk(root, value => value is MapId candidate && candidate == map, references);
        }

        return references;
    }

    internal static IEnumerable<RootDocument> Roots(ContentSnapshot snapshot)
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

    internal static void Walk(RootDocument root, Func<object, bool> match, List<ReferenceUsage> references) =>
        ContentWalk.Visit(root.Value, site =>
        {
            if (!match(site.Value))
            {
                return true;
            }

            references.Add(new ReferenceUsage($"{root.Label}.{site.Field}", root.Kind, root.IdText));
            return false;
        });

    internal static bool MatchesContentId(object value, Type targetDefinitionType, Guid targetId) =>
        ContentWalk.IsDefinitionReference(value, out var target, out var id)
        && target == targetDefinitionType
        && id == targetId;

    internal static bool MatchesStructId<TId>(object value, Guid targetId)
        where TId : struct
    {
        if (value.GetType() != typeof(TId))
        {
            return false;
        }

        return value.GetType().GetProperty("Value")?.GetValue(value) is Guid valueId && valueId == targetId;
    }
}

internal sealed record RootDocument(string Kind, Guid Id, object Value)
{
    public string IdText { get; } = Id.ToString("D");

    public string Label { get; } = FormattableString.Invariant($"{Kind}/{Id:D}");
}
