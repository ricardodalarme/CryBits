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
/// The session keeps the effective edit sequence itself because <see cref="ContentWorkspace"/> does not
/// expose its undo stack. Undo rebuilds the draft from the base by replaying the remaining sequence;
/// this keeps a no-op edit from desynchronizing the publish log and the visible draft.
/// </remarks>
public sealed class EditorWorkspaceSession : IEditorWorkspaceSession
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<WorkspaceEdit> _commands = [];
    private readonly List<WorkspaceEdit> _undone = [];
    private readonly ContentSnapshot _baseSnapshot;
    private readonly IContentServiceGateway _gateway;
    private readonly ContentRevision _draftRevision;
    private ContentWorkspace _workspace;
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
        _workspace = OpenWorkspace();
    }

    /// <inheritdoc />
    public ContentRevision BaseRevision => _baseSnapshot.Revision;

    /// <inheritdoc />
    public ContentRevision DraftRevision => _draftRevision;

    /// <inheritdoc />
    public bool HasChanges => Read(static workspace => workspace.HasChanges);

    /// <inheritdoc />
    public bool CanUndo => CountUnderGate(static (commands, _) => commands.Count) > 0;

    /// <inheritdoc />
    public bool CanRedo => CountUnderGate(static (_, undone) => undone.Count) > 0;

    /// <inheritdoc />
    public IReadOnlyList<DocumentPath> DirtyDocuments => Read(static workspace => workspace.DirtyDocuments);

    /// <inheritdoc />
    public string AuditIdentity { get; }

    /// <inheritdoc />
    public event EventHandler? StateChanged;

    /// <inheritdoc />
    public void Apply(WorkspaceEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        ThrowIfDisposed();

        _gate.Wait();
        try
        {
            _workspace.Apply(edit);
            _commands.Add(edit);
            _undone.Clear();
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
            _workspace = OpenWorkspace();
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
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => _workspace.Validate(_draftRevision, ct), ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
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
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_workspace.HasChanges)
            {
                return new EditorPublishResult(
                    EditorPublishOutcome.NothingToPublish,
                    null,
                    [],
                    "The workspace has no changes to publish.");
            }

            var validation = await Task.Run(() => _workspace.Validate(_draftRevision, ct), ct)
                .ConfigureAwait(false);
            if (validation.HasErrors)
            {
                return new EditorPublishResult(
                    EditorPublishOutcome.ValidationBlocked,
                    null,
                    validation.Diagnostics,
                    FormattableString.Invariant(
                        $"Publish blocked: {validation.ErrorCount} validation error(s)."));
            }

            var snapshot = _workspace.BuildDraftSnapshot();
            var hashes = snapshot.Assets.Items
                .Select(static asset => asset.ContentHash)
                .Where(static hash => hash != ContentHash.Empty)
                .Distinct()
                .ToArray();
            var edits = _commands.ToArray();

            var revision = await _gateway
                .PublishDraftAsync(BaseRevision, ContentRevision.Empty, edits, hashes, ct)
                .ConfigureAwait(false);

            return new EditorPublishResult(
                EditorPublishOutcome.Published,
                revision,
                validation.Diagnostics,
                FormattableString.Invariant($"Published validated revision {revision.Revision.Value:D}."));
        }
        catch (EditorContentConflictException exception)
        {
            return new EditorPublishResult(
                EditorPublishOutcome.Conflict,
                null,
                [],
                exception.Message);
        }
        catch (EditorContentServiceException exception)
        {
            return new EditorPublishResult(
                EditorPublishOutcome.Failed,
                null,
                [],
                FormattableString.Invariant($"Publish failed ({exception.ErrorCode}): {exception.Message}"));
        }
        finally
        {
            _gate.Release();
        }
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
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gate.Dispose();
    }

    private ContentWorkspace OpenWorkspace()
    {
        var workspace = ContentWorkspace.Open(_baseSnapshot);
        workspace.AssignDraftRevision(_draftRevision);
        return workspace;
    }

    private ContentWorkspace Rebuild()
    {
        var workspace = OpenWorkspace();
        foreach (var command in _commands)
        {
            workspace.Apply(command);
        }

        return workspace;
    }

    private T Read<T>(Func<ContentWorkspace, T> read)
    {
        ThrowIfDisposed();
        _gate.Wait();
        try
        {
            return read(_workspace);
        }
        finally
        {
            _gate.Release();
        }
    }

    private int CountUnderGate(Func<List<WorkspaceEdit>, List<WorkspaceEdit>, int> count)
    {
        ThrowIfDisposed();
        _gate.Wait();
        try
        {
            return count(_commands, _undone);
        }
        finally
        {
            _gate.Release();
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
