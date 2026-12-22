using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Workspace.Documents;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Content.Pipeline.Workspace.Diffs;

/// <summary>
/// Performs a three-way merge of two content snapshots over their common base.
/// </summary>
/// <remarks>
/// <para>
/// The merge runs at document granularity: one definition, the metadata of one map, one chunk, the
/// rules, and one localization entry are each merged independently. A document that only one side
/// changed takes that side; a document both sides changed to the same value takes either side; and a
/// document both sides changed differently is a conflict that is reported and never guessed.
/// </para>
/// <para>
/// A local snapshot whose revision differs from a non-empty merge base is stale: it was not derived
/// from the base being merged and its missing changes cannot be computed. Publishing code must reopen
/// the draft against the current base instead of merging. An empty merge-base revision means there is
/// no published ancestor yet (the first publish), so there is nothing to compare against and the
/// staleness check is skipped.
/// </para>
/// <para>
/// UI documents are not merged here. The merge inputs are approved snapshots, which cannot carry UI
/// documents yet, so UI conflict merging is W2-H/W9 ownership until the snapshot model grows a UI
/// catalog. The workspace diff still reports UI document changes.
/// </para>
/// <para>
/// The merged snapshot reports the remote revision when the remote has one, because the remote
/// snapshot is the publication the merge builds on; on the first publish it reports the local draft
/// revision. The merged content is a draft, so the publisher assigns the new candidate revision when it
/// compiles a candidate and must not treat the merged revision as the publication identity.
/// </para>
/// </remarks>
public static class WorkspaceMerge
{
    /// <summary>Merges a local snapshot with a remote snapshot over their common base.</summary>
    /// <param name="mergeBase">The ancestor snapshot both sides were derived from.</param>
    /// <param name="local">The local draft snapshot.</param>
    /// <param name="remote">The current remote snapshot.</param>
    /// <param name="merged">The merged snapshot on success; otherwise <see langword="null"/>.</param>
    /// <param name="report">The conflict, staleness, or success report.</param>
    /// <returns><see langword="true"/> when the merge produced a snapshot.</returns>
    /// <exception cref="ArgumentNullException">A snapshot argument is <see langword="null"/>.</exception>
    public static bool TryMerge(
        ContentSnapshot mergeBase,
        ContentSnapshot local,
        ContentSnapshot remote,
        [NotNullWhen(true)] out ContentSnapshot? merged,
        out WorkspaceMergeReport report)
    {
        ArgumentNullException.ThrowIfNull(mergeBase);
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(remote);

        merged = null;

        if (!mergeBase.Revision.IsEmpty && local.Revision != mergeBase.Revision)
        {
            report = new WorkspaceMergeReport(WorkspaceMergeFailure.StaleBase, []);
            return false;
        }

        if (local.SchemaVersion != mergeBase.SchemaVersion ||
            remote.SchemaVersion != mergeBase.SchemaVersion)
        {
            report = new WorkspaceMergeReport(WorkspaceMergeFailure.SchemaMismatch, []);
            return false;
        }

        var ancestor = DocumentSet.FromSnapshot(mergeBase);
        var mine = DocumentSet.FromSnapshot(local);
        var theirs = DocumentSet.FromSnapshot(remote);

        var paths = new SortedSet<DocumentPath>();
        foreach (var path in ancestor.Documents.Keys)
        {
            paths.Add(path);
        }

        foreach (var path in mine.Documents.Keys)
        {
            paths.Add(path);
        }

        foreach (var path in theirs.Documents.Keys)
        {
            paths.Add(path);
        }

        var resolved = new Dictionary<DocumentPath, object?>(paths.Count);
        var conflicts = ImmutableArray.CreateBuilder<WorkspaceConflict>();

        foreach (var path in paths)
        {
            Read(ancestor, path, out var baseValue);
            Read(mine, path, out var localValue);
            Read(theirs, path, out var remoteValue);

            var localChanged = !DocumentFingerprint.Same(path, baseValue, localValue);
            var remoteChanged = !DocumentFingerprint.Same(path, baseValue, remoteValue);

            if (!localChanged)
            {
                resolved[path] = remoteValue;
                continue;
            }

            if (!remoteChanged)
            {
                resolved[path] = localValue;
                continue;
            }

            if (DocumentFingerprint.Same(path, localValue, remoteValue))
            {
                resolved[path] = localValue;
                continue;
            }

            conflicts.Add(
                new WorkspaceConflict(
                    path,
                    path.Kind == DocumentKind.MapChunk
                        ? WorkspaceConflictKind.Chunk
                        : WorkspaceConflictKind.Document));

            // Keep the ancestor value in the working set. The caller must resolve the conflict; the
            // merge never picks a side for a contested document.
            resolved[path] = baseValue;
        }

        if (conflicts.Count > 0)
        {
            report = new WorkspaceMergeReport(
                WorkspaceMergeFailure.Conflicts,
                conflicts.ToImmutable());
            return false;
        }

        merged = ContentMaterializer.FromDocuments(
            remote,
            DocumentSet.FromDocuments(resolved),
            remote.Revision.IsEmpty ? local.Revision : remote.Revision);
        report = WorkspaceMergeReport.Clean;
        return true;
    }

    private static void Read(DocumentSet documents, DocumentPath path, out object? value)
    {
        if (!documents.TryGetValue(path, out value))
        {
            value = null;
        }
    }
}
