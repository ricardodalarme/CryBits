using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using System.Collections.Immutable;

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
/// Locale presence is derived from entries, not an independent identity: a locale whose last entry is
/// removed disappears from the set. The one exception is the fallback locale, which a non-empty
/// <see cref="LocalizationSet"/> requires; when every fallback entry is removed while another locale
/// still has text, the set keeps an empty fallback catalog. Removing the last entry of the last locale
/// yields the empty localization set.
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
        ContentRevision revision)
    {
        ArgumentNullException.ThrowIfNull(baseSnapshot);
        ArgumentNullException.ThrowIfNull(overlay);

        var definitions = baseSnapshot.Definitions;
        var materializedDefinitions = new DefinitionSet(
            MaterializeCatalog(definitions.Classes, DefinitionKind.Class, overlay),
            MaterializeCatalog(definitions.Items, DefinitionKind.Item, overlay),
            MaterializeCatalog(definitions.Npcs, DefinitionKind.Npc, overlay),
            MaterializeCatalog(definitions.Shops, DefinitionKind.Shop, overlay),
            MaterializeCatalog(definitions.Tilesets, DefinitionKind.Tileset, overlay))
        {
            Dialogues = MaterializeCatalog(definitions.Dialogues, DefinitionKind.Dialogue, overlay),
            Quests = MaterializeCatalog(definitions.Quests, DefinitionKind.Quest, overlay),
            Stats = MaterializeCatalog(definitions.Stats, DefinitionKind.Stat, overlay),
            Vitals = MaterializeCatalog(definitions.Vitals, DefinitionKind.Vital, overlay),
            EquipmentSlots = MaterializeCatalog(definitions.EquipmentSlots, DefinitionKind.EquipmentSlot, overlay),
            ItemCategories = MaterializeCatalog(definitions.ItemCategories, DefinitionKind.ItemCategory, overlay),
            DamageTypes = MaterializeCatalog(definitions.DamageTypes, DefinitionKind.DamageType, overlay),
            Rarities = MaterializeCatalog(definitions.Rarities, DefinitionKind.Rarity, overlay),
            Weathers = MaterializeCatalog(definitions.Weathers, DefinitionKind.Weather, overlay),
            Variables = MaterializeCatalog(definitions.Variables, DefinitionKind.Variable, overlay),
            Statuses = MaterializeCatalog(definitions.Statuses, DefinitionKind.Status, overlay),
            Spells = MaterializeCatalog(definitions.Spells, DefinitionKind.Spell, overlay),
            LootTables = MaterializeCatalog(definitions.LootTables, DefinitionKind.LootTable, overlay),
            Events = MaterializeCatalog(definitions.Events, DefinitionKind.Event, overlay),
            VisualEffects = MaterializeCatalog(definitions.VisualEffects, DefinitionKind.VisualEffect, overlay),
        };

        materializedDefinitions = MaterializeModuleCatalogs(definitions, materializedDefinitions, overlay);

        return new ContentSnapshot(
            revision,
            baseSnapshot.SchemaVersion,
            materializedDefinitions,
            MaterializeMaps(baseSnapshot.Maps, overlay),
            MaterializeAssets(baseSnapshot.Assets, overlay),
            MaterializeRules(baseSnapshot.Rules, overlay),
            MaterializeLocalization(baseSnapshot.Localization, overlay));
    }

    /// <summary>Materializes a snapshot from a complete, resolved document set.</summary>
    /// <param name="source">The snapshot that supplies assets, schema version, and the fallback locale.</param>
    /// <param name="documents">The resolved documents. Null values are absent and are ignored.</param>
    /// <param name="revision">The revision the snapshot reports.</param>
    /// <returns>The immutable snapshot.</returns>
    internal static ContentSnapshot FromDocuments(
        ContentSnapshot source,
        DocumentSet documents,
        ContentRevision revision)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(documents);

        var definitions = new DefinitionSet(
            BuildCatalog<ClassDefinition>(documents, DefinitionKind.Class),
            BuildCatalog<ItemDefinition>(documents, DefinitionKind.Item),
            BuildCatalog<NpcDefinition>(documents, DefinitionKind.Npc),
            BuildCatalog<ShopDefinition>(documents, DefinitionKind.Shop),
            BuildCatalog<TilesetDefinition>(documents, DefinitionKind.Tileset))
        {
            Dialogues = BuildCatalog<DialogueDefinition>(documents, DefinitionKind.Dialogue),
            Quests = BuildCatalog<QuestDefinition>(documents, DefinitionKind.Quest),
            Stats = BuildCatalog<StatDefinition>(documents, DefinitionKind.Stat),
            Vitals = BuildCatalog<VitalDefinition>(documents, DefinitionKind.Vital),
            EquipmentSlots = BuildCatalog<EquipmentSlotDefinition>(documents, DefinitionKind.EquipmentSlot),
            ItemCategories = BuildCatalog<ItemCategoryDefinition>(documents, DefinitionKind.ItemCategory),
            DamageTypes = BuildCatalog<DamageTypeDefinition>(documents, DefinitionKind.DamageType),
            Rarities = BuildCatalog<RarityDefinition>(documents, DefinitionKind.Rarity),
            Weathers = BuildCatalog<WeatherDefinition>(documents, DefinitionKind.Weather),
            Variables = BuildCatalog<VariableDefinition>(documents, DefinitionKind.Variable),
            Statuses = BuildCatalog<StatusDefinition>(documents, DefinitionKind.Status),
            Spells = BuildCatalog<SpellDefinition>(documents, DefinitionKind.Spell),
            LootTables = BuildCatalog<LootTableDefinition>(documents, DefinitionKind.LootTable),
            Events = BuildCatalog<EventDefinition>(documents, DefinitionKind.Event),
            VisualEffects = BuildCatalog<VisualEffectDefinition>(documents, DefinitionKind.VisualEffect),
        };

        foreach (var catalog in source.Definitions.ModuleCatalogs)
        {
            var name = DefinitionTypeNames.Of(catalog.DefinitionType);
            var items = new List<object>();
            foreach (var pair in documents.Documents)
            {
                if (pair.Key.Kind == DocumentKind.Definition &&
                    pair.Key.DefinitionKind == DefinitionKind.Module &&
                    string.Equals(pair.Key.DefinitionName, name, StringComparison.Ordinal) &&
                    pair.Value is not null)
                {
                    items.Add(pair.Value);
                }
            }

            definitions = definitions.WithModuleCatalog(
                ModuleDefinitionCatalogs.Create(catalog.DefinitionType, items));
        }

        var maps = new List<MapContent>();
        var definitionsById = new Dictionary<MapId, MapDefinition>();
        var chunksById = new Dictionary<MapId, List<MapChunk>>();
        foreach (var pair in documents.Documents)
        {
            if (pair.Key.Kind == DocumentKind.Map && pair.Value is MapDefinition definition)
            {
                definitionsById[new MapId(pair.Key.Id)] = definition;
            }
            else if (pair.Key.Kind == DocumentKind.MapChunk && pair.Value is MapChunk chunk)
            {
                var id = new MapId(pair.Key.Id);
                if (!chunksById.TryGetValue(id, out var chunks))
                {
                    chunks = [];
                    chunksById.Add(id, chunks);
                }

                chunks.Add(chunk);
            }
        }

        foreach (var mapId in definitionsById.Keys.Order().ToArray())
        {
            chunksById.TryGetValue(mapId, out var chunks);
            maps.Add(BuildMapContent(definitionsById[mapId], chunks ?? []));
        }

        var rules = documents.TryGetValue(DocumentPath.Rules(), out var rulesValue) &&
            rulesValue is GameRules gameRules
            ? gameRules
            : source.Rules;

        return new ContentSnapshot(
            revision,
            source.SchemaVersion,
            definitions,
            new MapCatalog(maps),
            new AssetCatalog(documents.Documents.Values.OfType<AssetDescriptor>()),
            rules,
            BuildLocalization(source.Localization.FallbackLocale, documents));
    }

    // Edits change what an asset says about itself; only an import adds or removes one.
    private static AssetCatalog MaterializeAssets(
        AssetCatalog baseAssets,
        IReadOnlyDictionary<DocumentPath, object?> overlay) =>
        overlay.Keys.Any(static path => path.Kind == DocumentKind.Asset)
            ? new AssetCatalog(baseAssets.Items.Select(asset =>
                overlay.GetValueOrDefault(DocumentPath.Asset(asset.Id)) as AssetDescriptor ?? asset))
            : baseAssets;

    private static DefinitionSet MaterializeModuleCatalogs(
        DefinitionSet baseDefinitions,
        DefinitionSet materialized,
        IReadOnlyDictionary<DocumentPath, object?> overlay)
    {
        var result = materialized;
        foreach (var catalog in baseDefinitions.ModuleCatalogs)
        {
            var name = DefinitionTypeNames.Of(catalog.DefinitionType);
            var changed = false;
            var definitions = new List<object>(catalog.Definitions);
            foreach (var pair in overlay)
            {
                if (pair.Key.Kind != DocumentKind.Definition ||
                    pair.Key.DefinitionKind != DefinitionKind.Module ||
                    !string.Equals(pair.Key.DefinitionName, name, StringComparison.Ordinal))
                {
                    continue;
                }

                changed = true;
                definitions.RemoveAll(definition => ModuleDefinitionCatalogs.IdOf(definition) == pair.Key.Id);
                if (pair.Value is null)
                {
                    continue;
                }

                if (!catalog.DefinitionType.IsInstanceOfType(pair.Value))
                {
                    throw new InvalidOperationException(
                        FormattableString.Invariant(
                            $"The overlay value for '{pair.Key}' is not a '{catalog.DefinitionType.Name}'."));
                }

                definitions.Add(pair.Value);
            }

            // A catalog left out of the draft would be read as removed, and saving would delete its files.
            result = result.WithModuleCatalog(
                changed ? ModuleDefinitionCatalogs.Create(catalog.DefinitionType, definitions) : catalog);
        }

        return result;
    }

    private static DefinitionCatalog<T> MaterializeCatalog<T>(
        DefinitionCatalog<T> baseCatalog,
        DefinitionKind kind,
        IReadOnlyDictionary<DocumentPath, object?> overlay)
        where T : Definition<T>
    {
        var changed = false;
        var definitions = new List<T>(baseCatalog.Count);
        foreach (var definition in baseCatalog.Items)
        {
            definitions.Add(definition);
        }

        foreach (var pair in overlay)
        {
            if (pair.Key.Kind != DocumentKind.Definition || pair.Key.DefinitionKind != kind)
            {
                continue;
            }

            changed = true;
            definitions.RemoveAll(definition => definition.Id.Value == pair.Key.Id);
            if (pair.Value is null)
            {
                continue;
            }

            if (pair.Value is not T definition)
            {
                throw new InvalidOperationException(
                    FormattableString.Invariant(
                        $"The overlay value for '{pair.Key}' is not a '{typeof(T).Name}'."));
            }

            definitions.Add(definition);
        }

        return changed ? new DefinitionCatalog<T>(definitions) : baseCatalog;
    }

    private static DefinitionCatalog<T> BuildCatalog<T>(DocumentSet documents, DefinitionKind kind)
        where T : Definition<T>
    {
        var definitions = new List<T>();
        foreach (var pair in documents.Documents)
        {
            if (pair.Key.Kind == DocumentKind.Definition &&
                pair.Key.DefinitionKind == kind &&
                pair.Value is T definition)
            {
                definitions.Add(definition);
            }
        }

        return new DefinitionCatalog<T>(definitions);
    }

    private static MapCatalog MaterializeMaps(
        MapCatalog baseMaps,
        IReadOnlyDictionary<DocumentPath, object?> overlay)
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
            if (!baseMaps.TryGet(id, out _) &&
                overlay.TryGetValue(DocumentPath.Map(id), out var added) && added is MapDefinition definition)
            {
                maps.Add(BuildMapContent(definition, Chunks([], id, overlay)));
            }
        }

        return new MapCatalog(maps);
    }

    private static List<MapChunk> Chunks(
        IEnumerable<MapChunk> baseChunks,
        MapId id,
        IReadOnlyDictionary<DocumentPath, object?> overlay)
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

        return new MapContent(
            definition with { Chunks = new ChunkIndex(entries) },
            payloadMap.ToImmutableDictionary());
    }

    private static GameRules MaterializeRules(GameRules baseRules, IReadOnlyDictionary<DocumentPath, object?> overlay) =>
        overlay.TryGetValue(DocumentPath.Rules(), out var rules) && rules is GameRules changed
            ? changed
            : baseRules;

    private static LocalizationSet MaterializeLocalization(
        LocalizationSet baseSet,
        IReadOnlyDictionary<DocumentPath, object?> overlay)
    {
        var touched = false;
        var locales = baseSet.Locales.ToBuilder();
        foreach (var pair in overlay)
        {
            if (pair.Key.Kind != DocumentKind.Localization)
            {
                continue;
            }

            touched = true;
            if (!locales.TryGetValue(pair.Key.Locale, out var catalog))
            {
                catalog = new LocalizationCatalog(
                    pair.Key.Locale,
                    ImmutableDictionary<LocalizationKey, string>.Empty);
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

        return BuildLocalizationSet(locales, baseSet.FallbackLocale);
    }

    private static LocalizationSet BuildLocalization(string fallbackLocale, DocumentSet documents)
    {
        var locales = ImmutableDictionary.CreateBuilder<string, LocalizationCatalog>();
        var entries = new Dictionary<string, ImmutableDictionary<LocalizationKey, string>.Builder>();
        foreach (var pair in documents.Documents)
        {
            if (pair.Key.Kind != DocumentKind.Localization || pair.Value is not string text)
            {
                continue;
            }

            if (!entries.TryGetValue(pair.Key.Locale, out var localeEntries))
            {
                localeEntries = ImmutableDictionary.CreateBuilder<LocalizationKey, string>();
                entries.Add(pair.Key.Locale, localeEntries);
            }

            localeEntries[pair.Key.Key] = text;
        }

        foreach (var pair in entries)
        {
            locales.Add(pair.Key, new LocalizationCatalog(pair.Key, pair.Value.ToImmutable()));
        }

        return BuildLocalizationSet(locales, fallbackLocale);
    }

    private static LocalizationSet BuildLocalizationSet(
        ImmutableDictionary<string, LocalizationCatalog>.Builder locales,
        string fallbackLocale)
    {
        foreach (var locale in locales.Keys.ToArray())
        {
            if (locales[locale].Count == 0 &&
                !string.Equals(locale, fallbackLocale, StringComparison.Ordinal))
            {
                locales.Remove(locale);
            }
        }

        if (locales.Count == 1 &&
            locales.TryGetValue(fallbackLocale, out var only) &&
            only.Count == 0)
        {
            locales.Clear();
        }

        if (locales.Count > 0 && !locales.ContainsKey(fallbackLocale))
        {
            locales.Add(
                fallbackLocale,
                new LocalizationCatalog(
                    fallbackLocale,
                    ImmutableDictionary<LocalizationKey, string>.Empty));
        }

        return new LocalizationSet(locales.ToImmutable(), fallbackLocale);
    }

    private static int CompareChunks(MapChunk left, MapChunk right) =>
        left.Coord.X != right.Coord.X
            ? left.Coord.X.CompareTo(right.Coord.X)
            : left.Coord.Y.CompareTo(right.Coord.Y);
}
