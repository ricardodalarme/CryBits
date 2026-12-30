using CryBits.Content.Catalogs;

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

    private DocumentSet(Dictionary<DocumentPath, object?> documents)
    {
        _documents = documents;
    }

    /// <summary>The document entries, keyed by path.</summary>
    internal IReadOnlyDictionary<DocumentPath, object?> Documents => _documents;

    /// <summary>The number of documents in the set.</summary>
    internal int Count => _documents.Count;

    /// <summary>Builds the document set of one snapshot.</summary>
    /// <param name="snapshot">The snapshot to read. It is never mutated.</param>
    /// <returns>A document set sharing the snapshot's instances.</returns>
    internal static DocumentSet FromSnapshot(ContentSnapshot snapshot)
    {
        var documents = new Dictionary<DocumentPath, object?>();

        foreach (var map in snapshot.Maps.Items)
        {
            documents.Add(DocumentPath.Map(map.Definition.Id), map.Definition);
            foreach (var pair in map.Chunks)
            {
                documents.Add(DocumentPath.Chunk(map.Definition.Id, pair.Key), pair.Value);
            }
        }

        foreach (var catalog in snapshot.Definitions.Catalogs)
        {
            var type = ContentType.Of(catalog.DefinitionType);
            foreach (var definition in catalog.Definitions)
            {
                documents.Add(DocumentPath.Definition(type, type.IdOf(definition)), definition);
            }
        }

        documents.Add(DocumentPath.Rules(), snapshot.Rules);

        foreach (var asset in snapshot.Assets.Items)
        {
            documents.Add(DocumentPath.Asset(asset.Id), asset);
        }

        documents.Add(DocumentPath.FallbackLocale(), snapshot.Localization.FallbackLocale);
        foreach (var locale in snapshot.Localization.SortedLocales)
        {
            documents.Add(DocumentPath.Language(locale), string.Empty);
            var catalog = snapshot.Localization.Locales[locale];
            foreach (var entry in catalog.EntriesSortedByKey)
            {
                documents.Add(DocumentPath.Localization(locale, entry.Key), entry.Value);
            }
        }

        return new DocumentSet(documents);
    }

    /// <summary>Attempts to read one document.</summary>
    /// <param name="path">The document path.</param>
    /// <param name="value">The document value when present.</param>
    /// <returns><see langword="true"/> when the snapshot holds the document.</returns>
    internal bool TryGetValue(DocumentPath path, out object? value) => _documents.TryGetValue(path, out value);
}
