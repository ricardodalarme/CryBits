using System.Collections.Immutable;
using CryBits.Content.Workspace.Documents;

namespace CryBits.Content.Service.Content;

/// <summary>
/// Merges the base bundle's UI documents with the draft overlay.
/// </summary>
/// <remarks>
/// The workspace only exposes UI documents that the overlay changed, because UI documents are not part
/// of the snapshot model. A publish must carry the untouched base documents too, otherwise every
/// publish silently deletes them. An overlay entry for a base identity wins; an overlay tombstone
/// (a dirty UI path with no value) removes the base document.
/// </remarks>
public static class UiDocumentMerge
{
    /// <summary>Merges base and overlay UI documents.</summary>
    /// <param name="baseDocuments">The UI documents decoded from the base bundle.</param>
    /// <param name="overlayDocuments">The UI documents the draft overlay defines.</param>
    /// <param name="dirtyPaths">Every dirty document path of the draft.</param>
    /// <returns>The merged documents in identity order.</returns>
    public static ImmutableArray<UiDocument> Merge(
        ImmutableArray<UiDocument> baseDocuments,
        ImmutableArray<UiDocument> overlayDocuments,
        IEnumerable<DocumentPath> dirtyPaths)
    {
        ArgumentNullException.ThrowIfNull(dirtyPaths);

        var merged = new Dictionary<UiDocumentId, UiDocument>();
        foreach (var document in baseDocuments)
        {
            merged[document.Id] = document;
        }

        var overlay = new Dictionary<UiDocumentId, UiDocument>();
        foreach (var document in overlayDocuments)
        {
            overlay[document.Id] = document;
            merged[document.Id] = document;
        }

        foreach (var path in dirtyPaths)
        {
            if (path.Kind != DocumentKind.UiDocument)
            {
                continue;
            }

            var id = new UiDocumentId(path.Id);
            if (overlay.ContainsKey(id))
            {
                continue;
            }

            merged.Remove(id);
        }

        return [.. merged.Values.OrderBy(static document => document.Id)];
    }
}
