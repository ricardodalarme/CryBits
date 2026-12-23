using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Workspace;
using CryBits.Content.Pipeline.Workspace.Diffs;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Pipeline.Workspace.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Editor.Services;

/// <summary>The draft session shared by the editor modules.</summary>
/// <remarks>
/// The session keeps its own log of applied edits. Undo drops the last group and replays the rest over the
/// base. Validation and saving rebuild a throwaway workspace from that log on a worker thread, so the
/// interface can keep editing while they run.
/// </remarks>
public sealed class EditorWorkspaceSession : IEditorWorkspaceSession
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<LogEntry> _commands = [];
    private readonly List<LogEntry> _undone = [];
    private readonly IContentStore _store;
    private readonly EffectRegistry _effects;
    private ContentSnapshot _baseSnapshot;
    private ContentRevision _draftRevision;
    private ContentWorkspace _workspace;
    private WorkspaceDiff _diff = WorkspaceDiff.Empty;
    private bool _hasChanges;
    private bool _canUndo;
    private bool _canRedo;
    private IReadOnlyList<DocumentPath> _dirtyDocuments = Array.Empty<DocumentPath>();
    private ContentSnapshot? _draftSnapshot;
    private int _draftSnapshotVersion = -1;
    private int _mutationVersion;
    private int _nextGroupId;
    private int _openGroupId;
    private int _forcedGroupDepth;
    private int _forcedGroupId;
    private int _saveInFlight;
    private bool _disposed;

    /// <summary>Creates a session over opened content.</summary>
    /// <param name="baseSnapshot">The base snapshot to edit against.</param>
    /// <param name="store">The store the session saves drafts to.</param>
    /// <param name="effects">
    /// The effect registry that recognizes custom effects during validation, or <see langword="null"/> for
    /// <see cref="EffectRegistry.BuiltIn"/>.
    /// </param>
    public EditorWorkspaceSession(
        ContentSnapshot baseSnapshot,
        IContentStore store,
        EffectRegistry? effects = null)
    {
        ArgumentNullException.ThrowIfNull(baseSnapshot);
        ArgumentNullException.ThrowIfNull(store);

        _baseSnapshot = baseSnapshot;
        _store = store;
        _effects = effects ?? EffectRegistry.BuiltIn;
        _draftRevision = baseSnapshot.Revision.IsEmpty ? ContentRevision.New() : baseSnapshot.Revision;
        _workspace = OpenWorkspace(_baseSnapshot, _draftRevision);
        UpdateCachedState();
    }

    /// <summary>The applied edits, oldest first.</summary>
    public IReadOnlyList<WorkspaceEdit> Edits => CaptureInput().Commands;

    /// <inheritdoc />
    public ContentRevision BaseRevision => _baseSnapshot.Revision;

    /// <inheritdoc />
    public ContentRevision DraftRevision => _draftRevision;

    /// <inheritdoc />
    public bool HasChanges => _hasChanges;

    /// <inheritdoc />
    public bool CanUndo => _canUndo;

    /// <inheritdoc />
    public bool CanRedo => _canRedo;

    /// <inheritdoc />
    public IReadOnlyList<DocumentPath> DirtyDocuments => _dirtyDocuments;

    /// <inheritdoc />
    public event EventHandler? StateChanged;

    /// <inheritdoc />
    public void Apply(WorkspaceEdit edit, bool coalesceWithPrevious = false)
    {
        ArgumentNullException.ThrowIfNull(edit);
        ThrowIfDisposed();

        _gate.Wait();
        try
        {
            var group = _forcedGroupDepth > 0
                ? _forcedGroupId
                : coalesceWithPrevious &&
                    _openGroupId != 0 &&
                    _commands.Count > 0 &&
                    _commands[^1].GroupId == _openGroupId &&
                    CanCoalesce(_commands[^1].Edit, edit)
                    ? _openGroupId
                    : ++_nextGroupId;

            if (Stage(edit, group))
            {
                // A tile edit opens a stroke group even when it is the first tile of the stroke, so the
                // following coalescible tiles join it. Any other edit closes the open group.
                _openGroupId = _forcedGroupDepth > 0
                    ? _forcedGroupId
                    : edit is SetTileEdit ? _commands[^1].GroupId : 0;
            }
            else if (coalesceWithPrevious)
            {
                // A coalescible no-op still clears redo, so mirror that without logging the edit.
                _undone.Clear();
            }

            UpdateCachedState();
        }
        finally
        {
            _gate.Release();
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public void ApplyAll(IReadOnlyList<WorkspaceEdit> edits, bool coalesceWithPrevious = false)
    {
        ArgumentNullException.ThrowIfNull(edits);
        ThrowIfDisposed();

        _gate.Wait();
        try
        {
            var group = _forcedGroupDepth > 0
                ? _forcedGroupId
                : coalesceWithPrevious &&
                    _openGroupId != 0 &&
                    _commands.Count > 0 &&
                    _commands[^1].GroupId == _openGroupId
                    ? _openGroupId
                    : ++_nextGroupId;
            var count = _commands.Count;
            try
            {
                foreach (var edit in edits)
                {
                    if (Stage(edit, group))
                    {
                        _openGroupId = _forcedGroupDepth > 0
                            ? _forcedGroupId
                            : edit is SetTileEdit ? group : 0;
                    }
                }
            }
            catch (ArgumentException)
            {
                _commands.RemoveRange(count, _commands.Count - count);
                _openGroupId = 0;
                _workspace = Rebuild();
                _diff = _workspace.Diff();
                _mutationVersion++;
                UpdateCachedState();
                throw;
            }

            UpdateCachedState();
        }
        finally
        {
            _gate.Release();
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    // The workspace undo stack is never used; the session owns grouping and replays its own log, so an
    // edit is applied plainly and every edit that changed something is kept.
    private bool Stage(WorkspaceEdit edit, int group)
    {
        var previous = _diff;
        _workspace.Apply(edit);
        var current = _workspace.Diff();
        var changed = FindChange(previous, edit.Path) != FindChange(current, edit.Path);
        _diff = current;
        if (changed)
        {
            _commands.Add(new LogEntry(edit, group));
            _undone.Clear();
            _mutationVersion++;
        }

        return changed;
    }

    /// <inheritdoc />
    public void Undo()
    {
        ThrowIfDisposed();

        var changed = false;
        _gate.Wait();
        try
        {
            if (_commands.Count > 0)
            {
                var group = TakeLastGroup(_commands);
                _undone.AddRange(group);
                _openGroupId = 0;
                if (_forcedGroupDepth > 0)
                {
                    _forcedGroupId = ++_nextGroupId;
                }
                _workspace = Rebuild();
                _diff = _workspace.Diff();
                _mutationVersion++;
                UpdateCachedState();
                changed = true;
            }
        }
        finally
        {
            _gate.Release();
        }

        if (changed)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <inheritdoc />
    public void Redo()
    {
        ThrowIfDisposed();

        var changed = false;
        _gate.Wait();
        try
        {
            if (_undone.Count > 0)
            {
                var group = TakeLastGroup(_undone);
                foreach (var entry in group)
                {
                    _workspace.Apply(entry.Edit);
                }

                _commands.AddRange(group);
                _openGroupId = 0;
                if (_forcedGroupDepth > 0)
                {
                    _forcedGroupId = ++_nextGroupId;
                }
                _diff = _workspace.Diff();
                _mutationVersion++;
                UpdateCachedState();
                changed = true;
            }
        }
        finally
        {
            _gate.Release();
        }

        if (changed)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <inheritdoc />
    public IDisposable BeginUndoGroup()
    {
        ThrowIfDisposed();
        _gate.Wait();
        try
        {
            if (_forcedGroupDepth == 0)
            {
                _forcedGroupId = ++_nextGroupId;
            }

            _forcedGroupDepth++;
        }
        finally
        {
            _gate.Release();
        }

        return new UndoGroupScope(this);
    }

    private void EndUndoGroup()
    {
        if (_disposed)
        {
            return;
        }

        _gate.Wait();
        try
        {
            if (_forcedGroupDepth > 0)
            {
                _forcedGroupDepth--;
                if (_forcedGroupDepth == 0)
                {
                    _forcedGroupId = 0;
                    _openGroupId = 0;
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void RevertAll()
    {
        ThrowIfDisposed();

        _gate.Wait();
        try
        {
            _commands.Clear();
            _undone.Clear();
            _openGroupId = 0;
            _workspace = OpenWorkspace(_baseSnapshot, _draftRevision);
            _diff = WorkspaceDiff.Empty;
            _mutationVersion++;
            UpdateCachedState();
        }
        finally
        {
            _gate.Release();
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public WorkspaceDiff Diff()
    {
        ThrowIfDisposed();

        _gate.Wait();
        try
        {
            return _diff;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public bool TryGetDraftSnapshot([NotNullWhen(true)] out ContentSnapshot? snapshot)
    {
        ThrowIfDisposed();

        _gate.Wait();
        try
        {
            if (_draftSnapshot is not null && _draftSnapshotVersion == _mutationVersion)
            {
                snapshot = _draftSnapshot;
                return true;
            }

            try
            {
                snapshot = _workspace.BuildDraftSnapshot();
            }
            catch (InvalidOperationException)
            {
                // An unmaterializable draft (for example a missing draft revision) is reported by
                // validation; the read seam stays non-throwing so the editor canvas can render nothing.
                snapshot = null;
                return false;
            }

            _draftSnapshot = snapshot;
            _draftSnapshotVersion = _mutationVersion;
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<WorkspaceValidationResult> ValidateAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        var input = CaptureInput();

        return await Task.Run(
                () => Validate(input, ct),
                ct)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public bool TryResolveDiagnostic(Diagnostic diagnostic, out DocumentPath path)
    {
        ThrowIfDisposed();

        _gate.Wait();
        try
        {
            return _workspace.TryResolveDiagnostic(diagnostic, out path);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<EditorSaveResult> SaveAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        if (Interlocked.CompareExchange(ref _saveInFlight, 1, 0) != 0)
        {
            return new EditorSaveResult(EditorSaveOutcome.Busy, [], "A save is already in progress.");
        }

        try
        {
            return await SaveCoreAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _saveInFlight, 0);
        }
    }

    /// <inheritdoc />
    public void ReplaceAssets(AssetCatalog assets)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ThrowIfDisposed();

        _gate.Wait();
        try
        {
            _baseSnapshot = _baseSnapshot.WithAssets(assets);
            _workspace = Rebuild();
            _diff = _workspace.Diff();
            _mutationVersion++;
            UpdateCachedState();
        }
        finally
        {
            _gate.Release();
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // The semaphore is deliberately left undisposed: a validation or publish pass may still be
        // completing on a worker thread, and SemaphoreSlim only owns a kernel handle when a caller has
        // requested WaitHandle. Marking the session disposed is sufficient and keeps late continuations
        // from observing ObjectDisposedException.
        _disposed = true;
    }

    private async Task<EditorSaveResult> SaveCoreAsync(CancellationToken ct)
    {
        // Every await resumes on the caller: StateChanged below reaches buttons and views.
        var input = CaptureInput();
        if (!input.HasChanges)
        {
            return new EditorSaveResult(EditorSaveOutcome.NothingToSave, [], "There is nothing to save.");
        }

        var validation = await Task.Run(() => Validate(input, ct), ct).ConfigureAwait(true);
        if (validation.HasErrors)
        {
            return new EditorSaveResult(
                EditorSaveOutcome.ValidationBlocked,
                validation.Diagnostics,
                FormattableString.Invariant($"Not saved: {validation.ErrorCount} validation error(s)."));
        }

        var revision = ContentRevision.New();
        ContentSnapshot draft;
        try
        {
            draft = await Task.Run(() => BuildWorkspace(input).BuildDraftSnapshot(), ct).ConfigureAwait(true);
            await _store.SaveAsync(draft, ct).ConfigureAwait(true);
        }
        catch (ContentConflictException exception)
        {
            return new EditorSaveResult(EditorSaveOutcome.Conflict, [], exception.Message);
        }
        catch (Exception exception) when (exception is ContentStoreException or InvalidOperationException)
        {
            return new EditorSaveResult(EditorSaveOutcome.Failed, [], exception.Message);
        }

        if (RebaseIfCurrent(input, draft, revision))
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        return new EditorSaveResult(EditorSaveOutcome.Saved, validation.Diagnostics, "Saved.");
    }

    private ContentWorkspace OpenWorkspace(ContentSnapshot baseSnapshot, ContentRevision draftRevision)
    {
        var workspace = ContentWorkspace.Open(baseSnapshot, _effects);
        workspace.AssignDraftRevision(draftRevision);
        return workspace;
    }

    private ContentWorkspace BuildWorkspace(SaveInput input)
    {
        var workspace = OpenWorkspace(input.BaseSnapshot, input.DraftRevision);
        foreach (var command in input.Commands)
        {
            workspace.Apply(command);
        }

        return workspace;
    }

    private WorkspaceValidationResult Validate(SaveInput input, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return BuildWorkspace(input).Validate(input.DraftRevision, ct);
    }

    /// <summary>
    /// Removes and returns every log entry of the trailing group.
    /// </summary>
    /// <remarks>
    /// A stroke group is contiguous and identified by one id, so the trailing group is the undo/redo
    /// unit even though the log keeps every edited tile.
    /// </remarks>
    private static List<LogEntry> TakeLastGroup(List<LogEntry> entries)
    {
        var groupId = entries[^1].GroupId;
        var start = entries.Count;
        while (start > 0 && entries[start - 1].GroupId == groupId)
        {
            start--;
        }

        var group = entries.GetRange(start, entries.Count - start);
        entries.RemoveRange(start, entries.Count - start);
        return group;
    }

    private ContentWorkspace Rebuild()
    {
        var workspace = OpenWorkspace(_baseSnapshot, _draftRevision);
        foreach (var command in _commands)
        {
            workspace.Apply(command.Edit);
        }

        return workspace;
    }

    private bool RebaseIfCurrent(SaveInput input, ContentSnapshot draftSnapshot, ContentRevision publishedRevision)
    {
        _gate.Wait();
        try
        {
            if (_disposed || input.Version != _mutationVersion)
            {
                return false;
            }

            _baseSnapshot = draftSnapshot.WithRevision(publishedRevision);
            _draftRevision = publishedRevision;
            _commands.Clear();
            _undone.Clear();
            _openGroupId = 0;
            _workspace = OpenWorkspace(_baseSnapshot, _draftRevision);
            _diff = WorkspaceDiff.Empty;
            _mutationVersion++;
            UpdateCachedState();
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    private SaveInput CaptureInput()
    {
        _gate.Wait();
        try
        {
            return new SaveInput(
                _baseSnapshot,
                _draftRevision,
                ImmutableArray.CreateRange(_commands.Select(static entry => entry.Edit)),
                _mutationVersion,
                _workspace.HasChanges);
        }
        finally
        {
            _gate.Release();
        }
    }

    private void UpdateCachedState()
    {
        _hasChanges = _workspace.HasChanges;
        _canUndo = _commands.Count > 0;
        _canRedo = _undone.Count > 0;
        _dirtyDocuments = _workspace.DirtyDocuments;
    }

    /// <summary>
    /// Returns the change of one document in a stable diff, or <see langword="null"/> when it is clean.
    /// </summary>
    /// <remarks>
    /// Changes are sorted by <see cref="DocumentPath"/>, so a binary search compares exactly the edited
    /// document's before/after fingerprints instead of comparing whole diffs.
    /// </remarks>
    private static DocumentChange? FindChange(WorkspaceDiff diff, DocumentPath path)
    {
        var changes = diff.Changes;
        var low = 0;
        var high = changes.Length - 1;
        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            var comparison = changes[middle].Path.CompareTo(path);
            if (comparison == 0)
            {
                return changes[middle];
            }

            if (comparison < 0)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return null;
    }

    private static bool CanCoalesce(WorkspaceEdit previous, WorkspaceEdit edit) =>
        previous is SetTileEdit before &&
        edit is SetTileEdit next &&
        before.Path == next.Path &&
        before.Layer == next.Layer &&
        before.LocalIndex - next.LocalIndex is 1 or -1;

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private readonly record struct SaveInput(
        ContentSnapshot BaseSnapshot,
        ContentRevision DraftRevision,
        ImmutableArray<WorkspaceEdit> Commands,
        int Version,
        bool HasChanges)
    {
        internal ContentRevision BaseRevision => BaseSnapshot.Revision;
    }

    /// <summary>One command in the edit log with the undo/redo group it belongs to.</summary>
    private readonly record struct LogEntry(WorkspaceEdit Edit, int GroupId);

    private sealed class UndoGroupScope(EditorWorkspaceSession session) : IDisposable
    {
        private int _closed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _closed, 1) == 0)
            {
                session.EndUndoGroup();
            }
        }
    }
}
