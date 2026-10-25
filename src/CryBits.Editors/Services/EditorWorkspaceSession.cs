using CryBits.Content.Catalogs;
using CryBits.Content.Workspace;
using CryBits.Content.Workspace.Diffs;
using CryBits.Content.Workspace.Documents;
using CryBits.Content.Workspace.Editing;
using CryBits.Content.Workspace.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Editors.Services;

/// <summary>
/// The content workspace session shared by the editor modules.
/// </summary>
/// <remarks>
/// <para>
/// The session keeps the effective edit sequence itself because <see cref="ContentWorkspace"/> does not
/// expose its undo stack. Undo rebuilds the draft from the base by replaying the remaining sequence;
/// this keeps a no-op edit from desynchronizing the publish log and the visible draft.
/// </para>
/// <para>
/// Validation never runs against the live session workspace and never holds the mutation gate. It
/// rebuilds a throwaway workspace from the base snapshot plus the captured command prefix on a worker
/// thread, so the UI can keep editing while a pass is running. Public state properties are cached
/// under mutation and never acquire the gate.
/// </para>
/// </remarks>
public sealed class EditorWorkspaceSession : IEditorWorkspaceSession
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<WorkspaceEdit> _commands = [];
    private readonly List<WorkspaceEdit> _undone = [];
    private readonly IContentServiceGateway _gateway;
    private ContentSnapshot _baseSnapshot;
    private ContentRevision _draftRevision;
    private ContentWorkspace _workspace;
    private bool _hasChanges;
    private bool _canUndo;
    private bool _canRedo;
    private IReadOnlyList<DocumentPath> _dirtyDocuments = Array.Empty<DocumentPath>();
    private int _mutationVersion;
    private bool _disposed;

    /// <summary>Creates a session over an opened base snapshot.</summary>
    /// <param name="baseSnapshot">The immutable base snapshot.</param>
    /// <param name="gateway">The content service gateway.</param>
    /// <param name="auditIdentity">The audit identity attributed to the session.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public EditorWorkspaceSession(
        ContentSnapshot baseSnapshot,
        IContentServiceGateway gateway,
        string auditIdentity)
    {
        ArgumentNullException.ThrowIfNull(baseSnapshot);
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentException.ThrowIfNullOrWhiteSpace(auditIdentity);

        _baseSnapshot = baseSnapshot;
        _gateway = gateway;
        AuditIdentity = auditIdentity;
        _draftRevision = baseSnapshot.Revision.IsEmpty ? ContentRevision.New() : baseSnapshot.Revision;
        _workspace = OpenWorkspace(_baseSnapshot, _draftRevision);
        UpdateCachedState();
    }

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
    public string AuditIdentity { get; }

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
            var before = _workspace.Diff();
            var canCoalesce = coalesceWithPrevious && CanCoalesce(_commands, edit);
            _workspace.Apply(edit, coalesceWithPrevious);
            var after = _workspace.Diff();
            var changed = !SameDiff(before, after);

            if (changed)
            {
                if (canCoalesce)
                {
                    if (after.HasChanges)
                    {
                        // The workspace merged the stroke into its previous undo entry; keep the publish
                        // log at one command for the whole stroke too.
                        _commands[^1] = edit;
                    }
                    else
                    {
                        // The merged stroke returned the document to its base; there is no command left.
                        _commands.RemoveAt(_commands.Count - 1);
                        if (!_workspace.HasChanges)
                        {
                            _commands.Clear();
                        }
                    }
                }
                else
                {
                    _commands.Add(edit);
                }

                _undone.Clear();
                _mutationVersion++;
            }
            else if (canCoalesce)
            {
                // A coalescible no-op still clears redo in the workspace, so mirror that.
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
    public void Undo()
    {
        ThrowIfDisposed();

        var changed = false;
        _gate.Wait();
        try
        {
            if (_commands.Count > 0)
            {
                var command = _commands[^1];
                _commands.RemoveAt(_commands.Count - 1);
                _undone.Add(command);
                _workspace = Rebuild();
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
                var command = _undone[^1];
                _undone.RemoveAt(_undone.Count - 1);
                _workspace.Apply(command);
                _commands.Add(command);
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
    public void RevertAll()
    {
        ThrowIfDisposed();

        _gate.Wait();
        try
        {
            _commands.Clear();
            _undone.Clear();
            _workspace = OpenWorkspace(_baseSnapshot, _draftRevision);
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
            return _workspace.Diff();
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
    public async Task<EditorPublishResult> PublishAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        var input = CaptureInput();
        if (!input.HasChanges)
        {
            return new EditorPublishResult(
                EditorPublishOutcome.NothingToPublish,
                null,
                [],
                "The workspace has no changes to publish.");
        }

        var validation = await Task.Run(() => Validate(input, ct), ct).ConfigureAwait(false);
        if (validation.HasErrors)
        {
            return new EditorPublishResult(
                EditorPublishOutcome.ValidationBlocked,
                null,
                validation.Diagnostics,
                FormattableString.Invariant(
                    $"Publish blocked: {validation.ErrorCount} validation error(s)."));
        }

        ContentSnapshot draftSnapshot;
        try
        {
            draftSnapshot = await Task.Run(
                    () => BuildWorkspace(input).BuildDraftSnapshot(),
                    ct)
                .ConfigureAwait(false);
        }
        catch (InvalidOperationException exception)
        {
            return new EditorPublishResult(
                EditorPublishOutcome.Failed,
                null,
                [],
                exception.Message);
        }

        var hashes = draftSnapshot.Assets.Items
            .Select(static asset => asset.ContentHash)
            .Where(static hash => hash != ContentHash.Empty)
            .Distinct()
            .ToArray();

        EditorPublishReceipt receipt;
        try
        {
            receipt = await _gateway
                .PublishDraftAsync(input.BaseRevision, ContentRevision.Empty, input.Commands, hashes, ct)
                .ConfigureAwait(false);
        }
        catch (EditorContentConflictException exception)
        {
            return new EditorPublishResult(
                EditorPublishOutcome.Conflict,
                null,
                [],
                exception.Message);
        }
        catch (EditorContentValidationException exception)
        {
            return new EditorPublishResult(
                EditorPublishOutcome.ValidationBlocked,
                null,
                exception.Diagnostics,
                FormattableString.Invariant($"Publish blocked: {exception.Message}"));
        }
        catch (EditorContentServiceException exception)
        {
            return new EditorPublishResult(
                EditorPublishOutcome.Failed,
                null,
                [],
                FormattableString.Invariant($"Publish failed ({exception.ErrorCode}): {exception.Message}"));
        }

        var rebased = RebaseIfCurrent(input, draftSnapshot, receipt.Revision.Revision);
        var diagnostics = validation.Diagnostics.AddRange(receipt.Diagnostics);
        var message = rebased
            ? FormattableString.Invariant($"Published validated revision {receipt.Revision.Revision.Value:D}. The workspace was reopened at the published base.")
            : FormattableString.Invariant($"Published validated revision {receipt.Revision.Revision.Value:D}. The draft changed during publication and was left open.");

        return new EditorPublishResult(
            EditorPublishOutcome.Published,
            receipt.Revision,
            diagnostics,
            message);
    }

    /// <inheritdoc />
    public async Task<EditorRevisionActionResult> PromoteAsync(
        ContentRevision revision,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();

        try
        {
            var record = await _gateway.PromoteAsync(revision, ct).ConfigureAwait(false);
            return new EditorRevisionActionResult(
                true,
                record,
                FormattableString.Invariant($"Revision {record.Revision.Value:D} is live."));
        }
        catch (EditorContentServiceException exception)
        {
            return new EditorRevisionActionResult(
                false,
                null,
                FormattableString.Invariant($"Promotion failed ({exception.ErrorCode}): {exception.Message}"));
        }
        catch (EditorContentConflictException exception)
        {
            return new EditorRevisionActionResult(false, null, exception.Message);
        }
    }

    /// <inheritdoc />
    public async Task<EditorRevisionActionResult> RollbackAsync(
        ContentRevision revision,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();

        try
        {
            var record = await _gateway.RollbackAsync(revision, ct).ConfigureAwait(false);
            return new EditorRevisionActionResult(
                true,
                record,
                FormattableString.Invariant($"Rolled back to revision {record.Revision.Value:D}."));
        }
        catch (EditorContentServiceException exception)
        {
            return new EditorRevisionActionResult(
                false,
                null,
                FormattableString.Invariant($"Rollback failed ({exception.ErrorCode}): {exception.Message}"));
        }
        catch (EditorContentConflictException exception)
        {
            return new EditorRevisionActionResult(false, null, exception.Message);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<EditorRevisionRecord>> ListRevisionsAsync(
        int limit,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _gateway.ListRevisionsAsync(limit, ct);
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

    private static ContentWorkspace OpenWorkspace(ContentSnapshot baseSnapshot, ContentRevision draftRevision)
    {
        var workspace = ContentWorkspace.Open(baseSnapshot);
        workspace.AssignDraftRevision(draftRevision);
        return workspace;
    }

    private static ContentWorkspace BuildWorkspace(PublishInput input)
    {
        var workspace = OpenWorkspace(input.BaseSnapshot, input.DraftRevision);
        foreach (var command in input.Commands)
        {
            workspace.Apply(command);
        }

        return workspace;
    }

    private static WorkspaceValidationResult Validate(PublishInput input, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return BuildWorkspace(input).Validate(input.DraftRevision, ct);
    }

    private ContentWorkspace Rebuild()
    {
        var workspace = OpenWorkspace(_baseSnapshot, _draftRevision);
        foreach (var command in _commands)
        {
            workspace.Apply(command);
        }

        return workspace;
    }

    private bool RebaseIfCurrent(PublishInput input, ContentSnapshot draftSnapshot, ContentRevision publishedRevision)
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
            _workspace = OpenWorkspace(_baseSnapshot, _draftRevision);
            _mutationVersion++;
            UpdateCachedState();
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    private PublishInput CaptureInput()
    {
        _gate.Wait();
        try
        {
            return new PublishInput(
                _baseSnapshot,
                _draftRevision,
                ImmutableArray.CreateRange(_commands),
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

    private static bool SameDiff(WorkspaceDiff left, WorkspaceDiff right) =>
        left.HasConflicts == right.HasConflicts &&
        left.Changes.Length == right.Changes.Length &&
        left.Changes.SequenceEqual(right.Changes);

    private static bool CanCoalesce(IReadOnlyList<WorkspaceEdit> commands, WorkspaceEdit edit) =>
        commands.Count > 0 &&
        commands[^1] is SetTileEdit previous &&
        edit is SetTileEdit next &&
        previous.Path == next.Path &&
        previous.Layer == next.Layer &&
        previous.LocalIndex - next.LocalIndex is 1 or -1;

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private readonly record struct PublishInput(
        ContentSnapshot BaseSnapshot,
        ContentRevision DraftRevision,
        ImmutableArray<WorkspaceEdit> Commands,
        int Version,
        bool HasChanges)
    {
        internal ContentRevision BaseRevision => BaseSnapshot.Revision;
    }
}
