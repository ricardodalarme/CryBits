using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Workspace.Diffs;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Pipeline.Workspace.Validation;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Session;

/// <summary>
/// One open game being edited. The editor and the agent tools change content only through this class, so
/// there is one history, one check and one save.
/// </summary>
/// <remarks>
/// The draft is what was opened or last saved, with the changed documents on top. Each history entry keeps
/// the document before and after, so undo still works after a save.
/// </remarks>
public sealed class ProjectSession : IProjectSession, IWorkspaceEditContext
{
    private readonly Lock _gate = new();
    private readonly IContentStore? _store;
    private readonly ContentVocabulary _effects;
    private readonly Dictionary<DocumentPath, object?> _overlay = [];
    private readonly List<Change> _done = [];
    private readonly List<Change> _undone = [];
    private ReadOnlyCollection<DocumentPath>? _dirty;
    private WorkspaceDiff? _diff;
    private ContentSnapshot? _draft;
    private int _version;
    private int _groups;
    private int _openGroup;
    private int _forcedGroup;
    private int _forcedDepth;
    private int _saving;
    private bool _disposed;

    /// <summary>Opens a session on content.</summary>
    /// <param name="content">The content to edit.</param>
    /// <param name="store">Where saving writes; a session without one cannot save.</param>
    /// <param name="effects">The effects content may name; the built-in ones when omitted.</param>
    public ProjectSession(ContentSnapshot content, IContentStore? store = null, ContentVocabulary? effects = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        BaseSnapshot = content;
        _store = store;
        _effects = effects ?? ContentVocabulary.BuiltIn;
        DraftRevision = content.Revision.IsEmpty ? ContentRevision.New() : content.Revision;
    }

    /// <summary>Opens a session on a game folder.</summary>
    /// <param name="folder">The folder.</param>
    public static ProjectSession Open(ProjectFolder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
    }

    /// <summary>The edits of the history, oldest first.</summary>
    public IReadOnlyList<WorkspaceEdit> Edits
    {
        get
        {
            lock (_gate)
            {
                return [.. _done.Select(static change => change.Edit)];
            }
        }
    }

    /// <summary>How many steps <see cref="Undo"/> can take.</summary>
    public int UndoDepth
    {
        get
        {
            lock (_gate)
            {
                return _done.Select(static change => change.Group).Distinct().Count();
            }
        }
    }

    /// <inheritdoc />
    public ContentRevision BaseRevision => BaseSnapshot.Revision;

    /// <summary>What was opened or last saved.</summary>
    public ContentSnapshot BaseSnapshot { get; private set; }

    /// <inheritdoc />
    public ContentRevision DraftRevision { get; private set; }

    /// <inheritdoc />
    public bool HasChanges => _overlay.Count > 0;

    /// <inheritdoc />
    public bool CanUndo => _done.Count > 0;

    /// <inheritdoc />
    public bool CanRedo => _undone.Count > 0;

    /// <inheritdoc />
    public IReadOnlyList<DocumentPath> DirtyDocuments
    {
        get
        {
            lock (_gate)
            {
                return _dirty ??= Array.AsReadOnly(_overlay.Keys.Order().ToArray());
            }
        }
    }

    /// <summary>The changed UI documents.</summary>
    public IReadOnlyList<UiDocument> DraftUiDocuments
    {
        get
        {
            lock (_gate)
            {
                return [.. _overlay.Values.OfType<UiDocument>().OrderBy(static document => document.Id)];
            }
        }
    }

    /// <inheritdoc />
    public event EventHandler? StateChanged;

    /// <inheritdoc />
    public void Apply(WorkspaceEdit edit, bool coalesceWithPrevious = false)
    {
        ArgumentNullException.ThrowIfNull(edit);
        ThrowIfDisposed();
        lock (_gate)
        {
            var group =
                _forcedDepth > 0 ? _forcedGroup
                : coalesceWithPrevious && ContinuesStroke() && CanCoalesce(_done[^1].Edit, edit) ? _openGroup
                : ++_groups;
            if (Stage(edit, group))
            {
                // A tile edit opens a stroke even as its first tile, so the next ones join it. Any other edit closes it.
                _openGroup = _forcedDepth > 0 || edit is SetTileEdit ? group : 0;
                DropIfStrokeUndidItself(edit.Path, group);
            }
            else if (coalesceWithPrevious)
            {
                _undone.Clear();
            }
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public void ApplyAll(IReadOnlyList<WorkspaceEdit> edits, bool coalesceWithPrevious = false)
    {
        ArgumentNullException.ThrowIfNull(edits);
        ThrowIfDisposed();
        lock (_gate)
        {
            var group =
                _forcedDepth > 0 ? _forcedGroup
                : coalesceWithPrevious && ContinuesStroke() ? _openGroup
                : ++_groups;
            var count = _done.Count;
            try
            {
                foreach (var edit in edits)
                {
                    if (Stage(edit, group))
                    {
                        _openGroup = _forcedDepth > 0 || edit is SetTileEdit ? group : 0;
                    }
                }
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                for (var index = _done.Count - 1; index >= count; index--)
                {
                    Set(_done[index].Edit.Path, _done[index].Before);
                }

                _done.RemoveRange(count, _done.Count - count);
                _openGroup = 0;
                throw;
            }
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public void Undo() => Step(_done, _undone, redo: false);

    /// <inheritdoc />
    public void Redo() => Step(_undone, _done, redo: true);

    /// <inheritdoc />
    public IDisposable BeginUndoGroup()
    {
        ThrowIfDisposed();
        lock (_gate)
        {
            if (_forcedDepth++ == 0)
            {
                _forcedGroup = ++_groups;
            }
        }

        return new UndoGroup(this);
    }

    /// <inheritdoc />
    public void RevertAll()
    {
        ThrowIfDisposed();
        lock (_gate)
        {
            _overlay.Clear();
            _done.Clear();
            _undone.Clear();
            _openGroup = 0;
            Touch();
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public WorkspaceDiff Diff()
    {
        ThrowIfDisposed();
        lock (_gate)
        {
            return _diff ??= WorkspaceDiffBuilder.Build(BaseDocuments, _overlay);
        }
    }

    /// <summary>The draft as content.</summary>
    public ContentSnapshot BuildDraftSnapshot()
    {
        ThrowIfDisposed();
        lock (_gate)
        {
            return _draft ??= Materialize(BaseSnapshot, _overlay, DraftRevision);
        }
    }

    /// <inheritdoc />
    public bool TryGetDraftSnapshot([NotNullWhen(true)] out ContentSnapshot? snapshot)
    {
        try
        {
            snapshot = BuildDraftSnapshot();
            return true;
        }
        catch (InvalidOperationException)
        {
            // Checking reports a draft that cannot be built; readers such as the map canvas draw nothing.
            snapshot = null;
            return false;
        }
    }

    /// <summary>Checks the draft: the content rules and what the store knows.</summary>
    /// <param name="ct">Cancels the check.</param>
    public WorkspaceValidationResult Validate(CancellationToken ct = default) => Check(Capture(), ct);

    /// <inheritdoc />
    public async Task<WorkspaceValidationResult> ValidateAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        var input = Capture();
        return await Task.Run(() => Check(input, ct), ct).ConfigureAwait(false);
    }

    /// <summary>Saves the draft. A draft with errors is not written.</summary>
    public SaveResult Save()
    {
        ThrowIfDisposed();
        var input = Capture();
        if (input.Overlay.Count == 0)
        {
            return NothingToSave();
        }

        var validation = ValidateContent(input, CancellationToken.None);
        if (validation.HasErrors)
        {
            return Blocked(validation);
        }

        var draft = Materialize(input.Base, input.Overlay, input.Revision);
        if (Write(draft) is { } failure)
        {
            return failure;
        }

        if (Rebase(input.Version, draft))
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        return new SaveResult(SaveOutcome.Saved, validation.Diagnostics, "Saved.");
    }

    /// <inheritdoc />
    public async Task<SaveResult> SaveAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        if (Interlocked.CompareExchange(ref _saving, 1, 0) != 0)
        {
            return new SaveResult(SaveOutcome.Busy, [], "A save is already in progress.");
        }

        try
        {
            // Every await resumes on the caller: StateChanged reaches buttons and views.
            var input = Capture();
            if (input.Overlay.Count == 0)
            {
                return NothingToSave();
            }

            var validation = await Task.Run(() => ValidateContent(input, ct), ct).ConfigureAwait(true);
            if (validation.HasErrors)
            {
                return Blocked(validation);
            }

            var draft = await Task.Run(() => Materialize(input.Base, input.Overlay, input.Revision), ct)
                .ConfigureAwait(true);
            if (await Task.Run(() => Write(draft), ct).ConfigureAwait(true) is { } failure)
            {
                return failure;
            }

            if (Rebase(input.Version, draft))
            {
                StateChanged?.Invoke(this, EventArgs.Empty);
            }

            return new SaveResult(SaveOutcome.Saved, validation.Diagnostics, "Saved.");
        }
        finally
        {
            Volatile.Write(ref _saving, 0);
        }
    }

    /// <inheritdoc />
    public void ReplaceAssets(AssetCatalog assets)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ThrowIfDisposed();
        lock (_gate)
        {
            BaseSnapshot = BaseSnapshot.WithAssets(assets);
            BaseDocuments = null;
            Touch();
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public void Dispose() => _disposed = true;

    /// <inheritdoc />
    public bool TryResolveDiagnostic(Diagnostic diagnostic, out DocumentPath path)
    {
        ThrowIfDisposed();
        lock (_gate)
        {
            if (
                !WorkspaceDiagnosticTargets.TryResolve(
                    diagnostic.Source,
                    BaseSnapshot.Localization.FallbackLocale,
                    out path
                )
            )
            {
                return false;
            }

            if (path.Kind == DocumentKind.Localization)
            {
                path = DocumentPath.Localization(ResolveLocalizationLocale(path.Key, path.Locale), path.Key);
            }

            return true;
        }
    }

    bool IWorkspaceEditContext.TryGetDocument(DocumentPath path, out object? value) => TryRead(path, out value);

    [AllowNull]
    private DocumentSet BaseDocuments
    {
        get => field ??= DocumentSet.FromSnapshot(BaseSnapshot);
        set;
    }

    private bool TryRead(DocumentPath path, out object? value) =>
        (_overlay.TryGetValue(path, out value) || BaseDocuments.TryGetValue(path, out value)) && value is not null;

    private object? Read(DocumentPath path) => TryRead(path, out var value) ? value : null;

    private bool ContinuesStroke() => _openGroup != 0 && _done.Count > 0 && _done[^1].Group == _openGroup;

    // Applies one edit and records it when it changed something.
    private bool Stage(WorkspaceEdit edit, int group)
    {
        edit.Validate();
        var before = Read(edit.Path);
        var after = edit.ApplyTo(this, before);
        if (after is not null && before is not null && after.GetType() != before.GetType())
        {
            throw new InvalidOperationException(
                FormattableString.Invariant($"The edit for '{edit.Path}' changed the document type.")
            );
        }

        if (DocumentFingerprint.Same(edit.Path, before, after))
        {
            return false;
        }

        Set(edit.Path, after);
        _done.Add(new Change(edit, before, after, group));
        _undone.Clear();
        return true;
    }

    // A stroke that paints a tile and then erases it must not leave a step that does nothing.
    private void DropIfStrokeUndidItself(DocumentPath path, int group)
    {
        if (_forcedDepth > 0 || _overlay.ContainsKey(path))
        {
            return;
        }

        var first = _done.Count;
        while (first > 0 && _done[first - 1].Group == group && _done[first - 1].Edit.Path == path)
        {
            first--;
        }

        if (
            first < _done.Count - 1
            && (first == 0 || _done[first - 1].Group != group)
            && DocumentFingerprint.Same(path, _done[first].Before, _done[^1].After)
        )
        {
            _done.RemoveRange(first, _done.Count - first);
            _openGroup = 0;
        }
    }

    private void Set(DocumentPath path, object? value)
    {
        var original = BaseDocuments.TryGetValue(path, out var existing) ? existing : null;
        if (DocumentFingerprint.Same(path, value, original))
        {
            _overlay.Remove(path);
        }
        else
        {
            _overlay[path] = value;
        }

        Touch();
    }

    private void Touch()
    {
        _version++;
        _dirty = null;
        _diff = null;
        _draft = null;
    }

    // Moves the last group from one side of the history to the other.
    private void Step(List<Change> from, List<Change> to, bool redo)
    {
        ThrowIfDisposed();
        lock (_gate)
        {
            if (from.Count == 0)
            {
                return;
            }

            var group = from[^1].Group;
            while (from.Count > 0 && from[^1].Group == group)
            {
                var change = from[^1];
                from.RemoveAt(from.Count - 1);
                Set(change.Edit.Path, redo ? change.After : change.Before);
                to.Add(change);
            }

            _openGroup = 0;
            if (_forcedDepth > 0)
            {
                _forcedGroup = ++_groups;
            }
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void EndUndoGroup()
    {
        lock (_gate)
        {
            if (_forcedDepth > 0 && --_forcedDepth == 0)
            {
                _forcedGroup = 0;
                _openGroup = 0;
            }
        }
    }

    private Input Capture()
    {
        lock (_gate)
        {
            return new Input(BaseSnapshot, [with(_overlay)], DraftRevision, _version);
        }
    }

    private static ContentSnapshot Materialize(
        ContentSnapshot content,
        Dictionary<DocumentPath, object?> overlay,
        ContentRevision revision
    ) =>
        overlay.Count > 0 ? ContentMaterializer.Materialize(content, overlay, revision)
        : revision == content.Revision ? content
        : content.WithRevision(revision);

    private WorkspaceValidationResult ValidateContent(Input input, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var result = WorkspaceValidationResult.FromReport(
            ContentValidator.Validate(Materialize(input.Base, input.Overlay, input.Revision), _effects)
        );
        ct.ThrowIfCancellationRequested();
        return result;
    }

    private WorkspaceValidationResult Check(Input input, CancellationToken ct)
    {
        var result = ValidateContent(input, ct);
        return _store is null ? result : WorkspaceValidationResult.WithDiagnostics(result, [.. _store.Check()]);
    }

    private SaveResult? Write(ContentSnapshot draft)
    {
        var store = _store ?? throw new InvalidOperationException("This session has nowhere to save.");
        try
        {
            store.Save(draft);
            return null;
        }
        catch (ContentConflictException exception)
        {
            return new SaveResult(SaveOutcome.Conflict, [], exception.Message);
        }
        catch (Exception exception) when (exception is ContentStoreException or InvalidOperationException)
        {
            return new SaveResult(SaveOutcome.Failed, [], exception.Message);
        }
    }

    // What was written is the new base. An edit made while writing keeps the old one, so it is saved next time.
    private bool Rebase(int version, ContentSnapshot written)
    {
        lock (_gate)
        {
            if (_disposed || version != _version)
            {
                return false;
            }

            DraftRevision = ContentRevision.New();
            BaseSnapshot = written.WithRevision(DraftRevision);
            BaseDocuments = null;
            _overlay.Clear();
            _openGroup = 0;
            Touch();
            return true;
        }
    }

    private static SaveResult NothingToSave() => new(SaveOutcome.NothingToSave, [], "There is nothing to save.");

    private static SaveResult Blocked(WorkspaceValidationResult validation) =>
        new(
            SaveOutcome.ValidationBlocked,
            validation.Diagnostics,
            FormattableString.Invariant($"Not saved: {validation.ErrorCount} validation error(s).")
        );

    private string ResolveLocalizationLocale(LocalizationKey key, string fallbackLocale)
    {
        var locales = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var locale in BaseSnapshot.Localization.SortedLocales)
        {
            locales.Add(locale);
        }

        foreach (var path in _overlay.Keys)
        {
            if (path.Kind == DocumentKind.Localization)
            {
                locales.Add(path.Locale);
            }
        }

        string? blank = null;
        foreach (var locale in locales)
        {
            var value = Read(DocumentPath.Localization(locale, key)) as string;
            if (string.IsNullOrWhiteSpace(value))
            {
                if (string.Equals(locale, fallbackLocale, StringComparison.Ordinal))
                {
                    return locale;
                }

                blank ??= locale;
            }
        }

        return blank ?? fallbackLocale;
    }

    private static bool CanCoalesce(WorkspaceEdit previous, WorkspaceEdit edit) =>
        previous is SetTileEdit before
        && edit is SetTileEdit next
        && before.Path == next.Path
        && before.Layer == next.Layer
        && before.LocalIndex - next.LocalIndex is 1 or -1;

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private sealed record Change(WorkspaceEdit Edit, object? Before, object? After, int Group);

    private sealed record Input(
        ContentSnapshot Base,
        Dictionary<DocumentPath, object?> Overlay,
        ContentRevision Revision,
        int Version
    );

    private sealed class UndoGroup(ProjectSession session) : IDisposable
    {
        private int _closed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _closed, 1) == 0 && !session._disposed)
            {
                session.EndUndoGroup();
            }
        }
    }
}
