using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;

namespace CryBits.Content.Pipeline.Workspace.Documents;

/// <summary>
/// The complete, immutable document set of one content snapshot, keyed by <see cref="DocumentPath"/>.
/// </summary>
/// <remarks>
/// <para>
/// The set is the document-granularity view of a snapshot: one entry per definition, map metadata
/// document, chunk payload, the rules document, and every localization entry. UI documents are absent
/// because <see cref="ContentSnapshot"/> does not carry a UI catalog; workspace drafts add them from
/// their own overlay.
/// </para>
/// <para>
/// A <see langword="null"/> value means "no document". Builders never store a null value; the set
/// exposes absence through <see cref="TryGetValue"/>. The instance is immutable after construction and
/// keeps the exact catalog instances the snapshot holds, so unchanged documents are shared rather than
/// copied.
/// </para>
/// </remarks>
internal sealed class DocumentSet
{
    private readonly Dictionary<DocumentPath, object?> _documents;

    private DocumentSet(Dictionary<DocumentPath, object?> documents) => _documents = documents;

    /// <summary>The document entries, keyed by path.</summary>
    internal IReadOnlyDictionary<DocumentPath, object?> Documents => _documents;

    /// <summary>The number of documents in the set.</summary>
    internal int Count => _documents.Count;

    /// <summary>Builds the document set of one snapshot.</summary>
    /// <param name="snapshot">The snapshot to read. It is never mutated.</param>
    /// <returns>A document set sharing the snapshot's instances.</returns>
    internal static DocumentSet FromSnapshot(ContentSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var documents = new Dictionary<DocumentPath, object?>();

        AddDefinitions(documents, DefinitionKind.Class, snapshot.Definitions.Classes);
        AddDefinitions(documents, DefinitionKind.Item, snapshot.Definitions.Items);
        AddDefinitions(documents, DefinitionKind.Npc, snapshot.Definitions.Npcs);
        AddDefinitions(documents, DefinitionKind.Shop, snapshot.Definitions.Shops);
        AddDefinitions(documents, DefinitionKind.Tileset, snapshot.Definitions.Tilesets);
        AddDefinitions(documents, DefinitionKind.Dialogue, snapshot.Definitions.Get<DialogueDefinition>());
        AddDefinitions(documents, DefinitionKind.Quest, snapshot.Definitions.Get<QuestDefinition>());
        AddDefinitions(documents, DefinitionKind.Stat, snapshot.Definitions.Stats);
        AddDefinitions(documents, DefinitionKind.Vital, snapshot.Definitions.Vitals);
        AddDefinitions(documents, DefinitionKind.EquipmentSlot, snapshot.Definitions.EquipmentSlots);
        AddDefinitions(documents, DefinitionKind.ItemCategory, snapshot.Definitions.ItemCategories);
        AddDefinitions(documents, DefinitionKind.DamageType, snapshot.Definitions.DamageTypes);
        AddDefinitions(documents, DefinitionKind.Rarity, snapshot.Definitions.Rarities);
        AddDefinitions(documents, DefinitionKind.Weather, snapshot.Definitions.Weathers);
        AddDefinitions(documents, DefinitionKind.Variable, snapshot.Definitions.Variables);
        AddDefinitions(documents, DefinitionKind.Status, snapshot.Definitions.Statuses);
        AddDefinitions(documents, DefinitionKind.Spell, snapshot.Definitions.Spells);
        AddDefinitions(documents, DefinitionKind.LootTable, snapshot.Definitions.LootTables);
        AddDefinitions(documents, DefinitionKind.Event, snapshot.Definitions.Events);
        AddDefinitions(documents, DefinitionKind.VisualEffect, snapshot.Definitions.VisualEffects);

        foreach (var map in snapshot.Maps.Items)
        {
            documents.Add(DocumentPath.Map(map.Definition.Id), map.Definition);
            foreach (var pair in map.Chunks)
            {
                documents.Add(DocumentPath.Chunk(map.Definition.Id, pair.Key), pair.Value);
            }
        }

        foreach (var catalog in snapshot.Definitions.ModuleCatalogs)
        {
            var name = DefinitionTypeNames.Of(catalog.DefinitionType);
            foreach (var definition in catalog.Definitions)
            {
                documents.Add(
                    DocumentPath.ForDefinition(DefinitionKind.Module, ModuleDefinitionCatalogs.IdOf(definition), name),
                    definition);
            }
        }

        documents.Add(DocumentPath.Rules(), snapshot.Rules);

        foreach (var asset in snapshot.Assets.Items)
        {
            documents.Add(DocumentPath.Asset(asset.Id), asset);
        }

        foreach (var locale in snapshot.Localization.SortedLocales)
        {
            var catalog = snapshot.Localization.Locales[locale];
            foreach (var entry in catalog.EntriesSortedByKey)
            {
                documents.Add(DocumentPath.Localization(locale, entry.Key), entry.Value);
            }
        }

        return new DocumentSet(documents);
    }

    /// <summary>Creates a document set from already resolved entries.</summary>
    /// <param name="documents">The resolved entries. Null values mean "absent" and are dropped.</param>
    /// <returns>The document set.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="documents"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Two entries share the same path.</exception>
    internal static DocumentSet FromDocuments(IEnumerable<KeyValuePair<DocumentPath, object?>> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);

        var map = new Dictionary<DocumentPath, object?>();
        foreach (var pair in documents)
        {
            if (pair.Value is not null)
            {
                map.Add(pair.Key, pair.Value);
            }
        }

        return new DocumentSet(map);
    }

    /// <summary>Attempts to read one document.</summary>
    /// <param name="path">The document path.</param>
    /// <param name="value">The document value when present.</param>
    /// <returns><see langword="true"/> when the snapshot holds the document.</returns>
    internal bool TryGetValue(DocumentPath path, out object? value) =>
        _documents.TryGetValue(path, out value);

    private static void AddDefinitions<T>(
        Dictionary<DocumentPath, object?> documents,
        DefinitionKind kind,
        DefinitionCatalog<T> catalog)
        where T : CryBits.Content.Definitions.Definition<T>
    {
        foreach (var definition in catalog.Items)
        {
            documents.Add(DocumentPath.ForDefinition(kind, definition.Id.Value), definition);
        }
    }
}
