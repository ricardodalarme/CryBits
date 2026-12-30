using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Workspace.Documents;

/// <summary>
/// Applies a workspace change overlay to a base snapshot and produces a new immutable snapshot.
/// </summary>
/// <remarks>
/// <para>
/// Materialization is a pure function of the base snapshot and the overlay. A definition kind whose
/// catalog has no overlay entry keeps the base catalog instance; an untouched map keeps its
/// <see cref="MapContent"/> instance; and assets are always shared. Only the documents that changed
/// are rebuilt.
/// </para>
/// <para>
/// The result is canonical: catalogs sort by identity, chunk manifests sort by coordinate, chunk
/// payload dictionaries are inserted in coordinate order, empty chunks are omitted from both the
/// manifest and the payloads, and localization catalogs sort their entries by key. The apply order of
/// the overlay therefore never changes the result.
/// </para>
/// <para>
/// A language stays when its last entry is removed; only removing the language drops it. A non-empty
/// <see cref="LocalizationSet"/> always holds the fallback locale, and removing the last entry of the only
/// locale yields the empty localization set.
/// </para>
/// </remarks>
internal static class ContentMaterializer
{
    /// <summary>Materializes a draft snapshot from a base snapshot and a change overlay.</summary>
    /// <param name="baseSnapshot">The snapshot the workspace opened against. It is never mutated.</param>
    /// <param name="overlay">The change overlay keyed by document path. A null value means "removed".</param>
    /// <param name="revision">The revision the draft reports.</param>
    /// <returns>The immutable draft snapshot.</returns>
    internal static ContentSnapshot Materialize(
        ContentSnapshot baseSnapshot,
        IReadOnlyDictionary<DocumentPath, object?> overlay,
        ContentRevision revision
    )
    {
        return new ContentSnapshot(
            revision,
            baseSnapshot.SchemaVersion,
            MaterializeDefinitions(baseSnapshot.Definitions, overlay),
            MaterializeMaps(baseSnapshot.Maps, overlay),
            MaterializeAssets(baseSnapshot.Assets, overlay),
            MaterializeRules(baseSnapshot.Rules, overlay),
            MaterializeLocalization(baseSnapshot.Localization, overlay)
        );
    }

    // Edits change what an asset says about itself; only an import adds or removes one.
    private static AssetCatalog MaterializeAssets(
        AssetCatalog baseAssets,
        IReadOnlyDictionary<DocumentPath, object?> overlay
    ) =>
        overlay.Keys.Any(static path => path.Kind == DocumentKind.Asset)
            ? new AssetCatalog(
                baseAssets.Items.Select(asset =>
                    overlay.GetValueOrDefault(DocumentPath.Asset(asset.Id)) as AssetDescriptor ?? asset
                )
            )
            : baseAssets;

    // A catalog left out of the draft would be read as removed, and saving would delete its files, so
    // untouched catalogs stay.
    private static DefinitionSet MaterializeDefinitions(
        DefinitionSet baseDefinitions,
        IReadOnlyDictionary<DocumentPath, object?> overlay
    )
    {
        var result = baseDefinitions;
        foreach (
            var group in overlay
                .Where(static pair => pair.Key.Kind == DocumentKind.Definition)
                .GroupBy(static pair => pair.Key.Type!)
        )
        {
            var type = group.Key;
            var changed = group.ToDictionary(static pair => pair.Key.Id, static pair => pair.Value);
            var definitions = type.Items(baseDefinitions)
                .Where(definition => !changed.ContainsKey(type.IdOf(definition)))
                .ToList();
            foreach (var (id, value) in changed)
            {
                if (value is null)
                {
                    continue;
                }

                if (!type.RecordType.IsInstanceOfType(value))
                {
                    throw new InvalidOperationException(
                        FormattableString.Invariant(
                            $"The value for '{type.Name}/{id:D}' is not a '{type.RecordType.Name}'."
                        )
                    );
                }

                definitions.Add(value);
            }

            result = result.WithCatalog(type.CreateCatalog(definitions));
        }

        return result;
    }

    private static MapCatalog MaterializeMaps(MapCatalog baseMaps, IReadOnlyDictionary<DocumentPath, object?> overlay)
    {
        var affected = new HashSet<MapId>();
        foreach (var path in overlay.Keys)
        {
            if (path.Kind is DocumentKind.Map or DocumentKind.MapChunk)
            {
                affected.Add(new MapId(path.Id));
            }
        }

        if (affected.Count == 0)
        {
            return baseMaps;
        }

        var maps = new List<MapContent>(baseMaps.Count);
        foreach (var map in baseMaps.Items)
        {
            var id = map.Definition.Id;
            if (!affected.Contains(id))
            {
                maps.Add(map);
                continue;
            }

            var definition = map.Definition;
            if (overlay.TryGetValue(DocumentPath.Map(id), out var mapValue))
            {
                if (mapValue is null)
                {
                    continue;
                }

                definition = (MapDefinition)mapValue;
            }

            maps.Add(BuildMapContent(definition, Chunks(map.Chunks.Values, id, overlay)));
        }

        foreach (var id in affected)
        {
            if (
                !baseMaps.TryGet(id, out _)
                && overlay.TryGetValue(DocumentPath.Map(id), out var added)
                && added is MapDefinition definition
            )
            {
                maps.Add(BuildMapContent(definition, Chunks([], id, overlay)));
            }
        }

        return new MapCatalog(maps);
    }

    private static List<MapChunk> Chunks(
        IEnumerable<MapChunk> baseChunks,
        MapId id,
        IReadOnlyDictionary<DocumentPath, object?> overlay
    )
    {
        var chunks = baseChunks.ToList();
        foreach (var pair in overlay)
        {
            if (pair.Key.Kind != DocumentKind.MapChunk || pair.Key.Id != id.Value)
            {
                continue;
            }

            chunks.RemoveAll(chunk => chunk.Coord == pair.Key.ChunkCoord);
            if (pair.Value is MapChunk changed)
            {
                chunks.Add(changed);
            }
        }

        return chunks;
    }

    private static MapContent BuildMapContent(MapDefinition definition, IEnumerable<MapChunk> chunks)
    {
        var payloads = new List<MapChunk>();
        foreach (var chunk in chunks)
        {
            if (!chunk.IsEmpty)
            {
                payloads.Add(chunk);
            }
        }

        payloads.Sort(CompareChunks);

        var entries = new List<ChunkEntry>(payloads.Count);
        var payloadMap = new Dictionary<ChunkCoord, MapChunk>(payloads.Count);
        foreach (var chunk in payloads)
        {
            entries.Add(new ChunkEntry(chunk.Coord, chunk.Hash));
            payloadMap.Add(chunk.Coord, chunk);
        }

        return new MapContent(definition with { Chunks = new ChunkIndex(entries) }, payloadMap.ToImmutableDictionary());
    }

    private static GameRules MaterializeRules(
        GameRules baseRules,
        IReadOnlyDictionary<DocumentPath, object?> overlay
    ) => overlay.TryGetValue(DocumentPath.Rules(), out var rules) && rules is GameRules changed ? changed : baseRules;

    private static LocalizationSet MaterializeLocalization(
        LocalizationSet baseSet,
        IReadOnlyDictionary<DocumentPath, object?> overlay
    )
    {
        var touched = false;
        var locales = baseSet.Locales.ToBuilder();
        var fallback = baseSet.FallbackLocale;
        var languages = new List<(string Locale, bool Exists)>();
        foreach (var pair in overlay)
        {
            if (pair.Key.Kind != DocumentKind.Localization)
            {
                continue;
            }

            touched = true;
            if (pair.Key.Key.IsEmpty)
            {
                if (pair.Key.Locale.Length == 0)
                {
                    fallback = (string)pair.Value!;
                }
                else
                {
                    languages.Add((pair.Key.Locale, pair.Value is not null));
                }

                continue;
            }

            if (!locales.TryGetValue(pair.Key.Locale, out var catalog))
            {
                if (pair.Value is null)
                {
                    continue;
                }

                catalog = new LocalizationCatalog(pair.Key.Locale, []);
            }

            var entries = pair.Value is string text
                ? catalog.Entries.SetItem(pair.Key.Key, text)
                : catalog.Entries.Remove(pair.Key.Key);

            locales[pair.Key.Locale] = new LocalizationCatalog(pair.Key.Locale, entries);
        }

        if (!touched)
        {
            return baseSet;
        }

        // After the entries: a removed language takes what is left of them with it.
        foreach (var (locale, exists) in languages)
        {
            if (!exists)
            {
                locales.Remove(locale);
            }
            else if (!locales.ContainsKey(locale))
            {
                locales.Add(locale, new LocalizationCatalog(locale, []));
            }
        }

        // A language the user added or kept while removing another one stays, even with no text.
        return BuildLocalizationSet(locales, fallback, keepEmpty: languages.Count > 0);
    }

    private static LocalizationSet BuildLocalizationSet(
        ImmutableDictionary<string, LocalizationCatalog>.Builder locales,
        string fallbackLocale,
        bool keepEmpty
    )
    {
        if (!keepEmpty && locales.Count == 1 && locales.TryGetValue(fallbackLocale, out var only) && only.Count == 0)
        {
            locales.Clear();
        }

        if (locales.Count > 0 && !locales.ContainsKey(fallbackLocale))
        {
            locales.Add(fallbackLocale, new LocalizationCatalog(fallbackLocale, []));
        }

        return new LocalizationSet(locales.ToImmutable(), fallbackLocale);
    }

    private static int CompareChunks(MapChunk left, MapChunk right) =>
        left.Coord.X != right.Coord.X ? left.Coord.X.CompareTo(right.Coord.X) : left.Coord.Y.CompareTo(right.Coord.Y);
}
