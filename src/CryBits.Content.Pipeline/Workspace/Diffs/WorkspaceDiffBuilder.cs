using CryBits.Content.Pipeline.Workspace.Documents;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Workspace.Diffs;

/// <summary>
/// Builds the stable document diff of a draft overlay against its base snapshot.
/// </summary>
/// <remarks>
/// Only the documents present in the overlay can differ, so the builder visits exactly those. The
/// result is sorted by <see cref="DocumentPath"/>, which is the same order the editors and the dirty
/// list use.
/// </remarks>
internal static class WorkspaceDiffBuilder
{
    /// <summary>Builds the diff of one overlay.</summary>
    /// <param name="baseDocuments">The base snapshot documents.</param>
    /// <param name="overlay">The draft overlay keyed by document path.</param>
    /// <returns>The stable diff.</returns>
    internal static WorkspaceDiff Build(
        DocumentSet baseDocuments,
        IReadOnlyDictionary<DocumentPath, object?> overlay)
    {
        ArgumentNullException.ThrowIfNull(baseDocuments);
        ArgumentNullException.ThrowIfNull(overlay);

        if (overlay.Count == 0)
        {
            return WorkspaceDiff.Empty;
        }

        var paths = new DocumentPath[overlay.Count];
        var index = 0;
        foreach (var path in overlay.Keys)
        {
            paths[index++] = path;
        }

        Array.Sort(paths);

        var changes = ImmutableArray.CreateBuilder<DocumentChange>(paths.Length);
        foreach (var path in paths)
        {
            var before = baseDocuments.TryGetValue(path, out var baseValue)
                ? DocumentFingerprint.Hash(path, baseValue)
                : null;
            var after = DocumentFingerprint.Hash(path, overlay[path]);

            if (before == after)
            {
                continue;
            }

            var kind = after is null
                ? ChangeKind.Removed
                : before is null
                    ? ChangeKind.Added
                    : ChangeKind.Modified;

            changes.Add(new DocumentChange(path, kind, before, after));
        }

        return new WorkspaceDiff(changes.ToImmutable(), false);
    }
}
