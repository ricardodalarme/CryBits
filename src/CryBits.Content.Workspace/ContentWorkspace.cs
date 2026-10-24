using CryBits.Content.Catalogs;
using CryBits.Content.Workspace.Diffs;
using CryBits.Content.Workspace.Documents;
using CryBits.Content.Workspace.Editing;
using CryBits.Core.Ids;
using System.Collections.ObjectModel;

namespace CryBits.Content.Workspace;

/// <summary>
/// An editable draft of a content snapshot, with reversible edits and document diffs.
/// </summary>
/// <remarks>
/// <para>
/// A workspace opens against one immutable base snapshot and never mutates it. Edits are stored as a
/// change overlay keyed by <see cref="DocumentPath"/>; a draft is materialized on demand by applying
/// the overlay to the base catalogs. Untouched documents keep the exact base instances, so opening a
/// workspace is cheap and a draft never copies the whole content set.
/// </para>
/// <para>
/// Applying an edit either succeeds or rejects the edit with an <see cref="ArgumentException"/> before
/// touching any state. Undo and redo are bounded by the command stack, and reverting all changes
/// returns the workspace to its base revision with no documents dirty.
/// </para>
/// </remarks>
public sealed class ContentWorkspace : IWorkspaceEditContext
{
    private readonly ContentSnapshot _base;
    private readonly Dictionary<DocumentPath, object?> _overlay = [];
    private readonly List<AppliedEdit> _undo = [];
    private readonly List<AppliedEdit> _redo = [];
    private DocumentSet? _baseDocuments;
    private ReadOnlyCollection<DocumentPath>? _dirty;

    private ContentWorkspace(ContentSnapshot baseSnapshot) => _base = baseSnapshot;

    /// <summary>The published revision the workspace opened against.</summary>
    public ContentRevision BaseRevision => _base.Revision;

    /// <summary>The immutable base snapshot. The workspace never mutates it.</summary>
    public ContentSnapshot BaseSnapshot => _base;

    /// <summary>The content model version of the base snapshot.</summary>
    public ContentSchemaVersion SchemaVersion => _base.SchemaVersion;

    /// <summary>Returns <see langword="true"/> when at least one document is dirty.</summary>
    public bool HasChanges => _overlay.Count > 0;

    /// <summary>Returns <see langword="true"/> when there is an edit to undo.</summary>
    public bool CanUndo => _undo.Count > 0;

    /// <summary>Returns <see langword="true"/> when there is an undone edit to redo.</summary>
    public bool CanRedo => _redo.Count > 0;

    /// <summary>The dirty documents in stable path order.</summary>
    public IReadOnlyList<DocumentPath> DirtyDocuments => _dirty ??= BuildDirtyDocuments();

    /// <summary>The UI documents the draft holds, in identity order.</summary>
    /// <remarks>
    /// UI documents are not part of <see cref="ContentSnapshot"/> yet. They are exposed here so the
    /// host can stage them alongside the draft snapshot.
    /// </remarks>
    public IReadOnlyList<UiDocument> DraftUiDocuments
    {
        get
        {
            var documents = new List<UiDocument>();
            foreach (var pair in _overlay)
            {
                if (pair.Key.Kind == DocumentKind.UiDocument && pair.Value is UiDocument document)
                {
                    documents.Add(document);
                }
            }

            documents.Sort(static (left, right) => left.Id.CompareTo(right.Id));
            return documents.AsReadOnly();
        }
    }

    /// <summary>Opens a workspace against a base snapshot.</summary>
    /// <param name="baseSnapshot">The immutable snapshot to edit against.</param>
    /// <returns>An empty workspace with no changes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="baseSnapshot"/> is <see langword="null"/>.</exception>
    public static ContentWorkspace Open(ContentSnapshot baseSnapshot)
    {
        ArgumentNullException.ThrowIfNull(baseSnapshot);
        return new ContentWorkspace(baseSnapshot);
    }

    /// <summary>Applies one edit and records it in the undo stack.</summary>
    /// <param name="edit">The edit to apply.</param>
    /// <exception cref="ArgumentNullException"><paramref name="edit"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The edit is not applicable to the current draft.</exception>
    public void Apply(WorkspaceEdit edit) => Apply(edit, coalesceWithPrevious: false);

    /// <summary>Applies one edit, optionally coalescing a tile stroke into the previous edit.</summary>
    /// <param name="edit">The edit to apply.</param>
    /// <param name="coalesceWithPrevious">
    /// When <see langword="true"/> and the previous applied edit is a <see cref="SetTileEdit"/> on the
    /// same chunk, layer, and an adjacent local index, the two edits become one undo entry.
    /// Coalescing is explicit so a caller can opt out for scripted or non-stroke edits.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="edit"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The edit is not applicable to the current draft.</exception>
    public void Apply(WorkspaceEdit edit, bool coalesceWithPrevious)
    {
        ArgumentNullException.ThrowIfNull(edit);

        var before = Read(edit.Path, out var existing) ? existing : null;
        var after = edit.ApplyTo(this, before);
        if (after is not null && before is not null && after.GetType() != before.GetType())
        {
            throw new InvalidOperationException(
                FormattableString.Invariant($"The edit for '{edit.Path}' changed the document type."));
        }

        if (coalesceWithPrevious && _undo.Count > 0 && CanCoalesce(_undo[^1], edit))
        {
            var previous = _undo[^1];
            _undo.RemoveAt(_undo.Count - 1);
            _redo.Clear();

            if (DocumentFingerprint.Same(edit.Path, after, previous.Before))
            {
                SetValue(edit.Path, after);
                return;
            }

            _undo.Add(previous with { After = after });
            SetValue(edit.Path, after);
            return;
        }

        if (DocumentFingerprint.Same(edit.Path, before, after))
        {
            return;
        }

        _undo.Add(new AppliedEdit(edit, edit.Path, before, after));
        _redo.Clear();
        SetValue(edit.Path, after);
    }

    /// <summary>Reverts the most recent edit.</summary>
    /// <remarks>Undoing when there is nothing to undo is a no-op.</remarks>
    public void Undo()
    {
        if (_undo.Count == 0)
        {
            return;
        }

        var command = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        SetValue(command.Path, command.Before);
        _redo.Add(command);
    }

    /// <summary>Reapplies the most recently undone edit.</summary>
    /// <remarks>Redoing when there is nothing to redo is a no-op.</remarks>
    public void Redo()
    {
        if (_redo.Count == 0)
        {
            return;
        }

        var command = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        SetValue(command.Path, command.After);
        _undo.Add(command);
    }

    /// <summary>Removes every change and clears the undo and redo stacks.</summary>
    public void RevertAll()
    {
        _overlay.Clear();
        _undo.Clear();
        _redo.Clear();
        _dirty = null;
    }

    /// <summary>Returns the document diff of the draft against the base snapshot.</summary>
    /// <returns>The stable diff. A draft with no changes returns an empty diff.</returns>
    public WorkspaceDiff Diff() => WorkspaceDiffBuilder.Build(BaseDocuments, _overlay);

    bool IWorkspaceEditContext.TryGetDocument(DocumentPath path, out object? value) =>
        Read(path, out value);

    private DocumentSet BaseDocuments => _baseDocuments ??= DocumentSet.FromSnapshot(_base);

    private bool Read(DocumentPath path, out object? value)
    {
        if (_overlay.TryGetValue(path, out value))
        {
            return true;
        }

        return BaseDocuments.TryGetValue(path, out value);
    }

    private void SetValue(DocumentPath path, object? value)
    {
        var baseValue = BaseDocuments.TryGetValue(path, out var existing) ? existing : null;
        if (DocumentFingerprint.Same(path, value, baseValue))
        {
            _overlay.Remove(path);
        }
        else
        {
            _overlay[path] = value;
        }

        _dirty = null;
    }

    private ReadOnlyCollection<DocumentPath> BuildDirtyDocuments()
    {
        var paths = new DocumentPath[_overlay.Count];
        var index = 0;
        foreach (var path in _overlay.Keys)
        {
            paths[index++] = path;
        }

        Array.Sort(paths);
        return Array.AsReadOnly(paths);
    }

    private static bool CanCoalesce(AppliedEdit previous, WorkspaceEdit edit) =>
        previous.Path == edit.Path &&
        previous.Edit is SetTileEdit before &&
        edit is SetTileEdit after &&
        before.Layer == after.Layer &&
        before.LocalIndex - after.LocalIndex is 1 or -1;

    private sealed record AppliedEdit(
        WorkspaceEdit Edit,
        DocumentPath Path,
        object? Before,
        object? After);
}
