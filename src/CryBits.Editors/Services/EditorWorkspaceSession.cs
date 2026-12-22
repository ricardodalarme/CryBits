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
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Editors.Services;

/// <summary>
/// The content workspace session shared by the editor modules.
/// </summary>
/// <remarks>
/// <para>
/// The session keeps the effective edit sequence itself because <see cref="ContentWorkspace"/> does not
/// expose its undo stack. <b>Every</b> applied edit stays in the log: a coalesced stroke is a group of
/// log entries, never a replacement. Undo drops the whole last group and rebuilds the draft from the
/// base plus the remaining entries; redo re-applies the whole group. The publish log is therefore always
/// the complete replay of the draft and agrees with <see cref="Diff"/>.
/// </para>
/// <para>
/// The session caches the current <see cref="WorkspaceDiff"/> after each mutation. A staged edit is
/// ignored only when the edited document's fingerprint is unchanged, so a no-op never desynchronizes the
/// publish log from the visible draft, and a single diff pass per mutation replaces the two full passes
/// that an edit used to build.
/// </para>
/// <para>
/// Validation never runs against the live session workspace and never holds the mutation gate. It
/// rebuilds a throwaway workspace from the base snapshot plus the captured command prefix on a worker
/// thread, so the UI can keep editing while a pass is running. Public state properties are cached
/// under mutation and never acquire the gate.
/// </para>
/// <para>
/// One publish at a time: a second concurrent <see cref="PublishAsync"/> is refused with
/// <see cref="EditorPublishOutcome.Busy"/> instead of sending a base revision that the first attempt is
/// about to replace.
/// </para>
/// <para>
/// Publishing uploads referenced and editor-held asset payloads the content service does not already
/// store, streaming and hash-verifying each one, before it asks the service to store the draft. A
/// failed upload returns <see cref="EditorPublishOutcome.AssetUploadFailed"/> with a per-asset outcome
/// list and never reaches the service, so the live revision is untouched.
/// </para>
/// </remarks>
public sealed class EditorWorkspaceSession : IEditorWorkspaceSession
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<LogEntry> _commands = [];
    private readonly List<LogEntry> _undone = [];
    private readonly IContentServiceGateway _gateway;
    private readonly AssetUploadService _assetUploads;
    private readonly IAssetPayloadStore _assetPayloads;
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
    private int _publishInFlight;
    private bool _disposed;

    /// <summary>Creates a session over an opened base snapshot.</summary>
    /// <param name="baseSnapshot">The immutable base snapshot.</param>
    /// <param name="gateway">The content service gateway.</param>
    /// <param name="auditIdentity">The audit identity attributed to the session.</param>
    /// <param name="assetPayloads">
    /// The editor-owned payload store used to upload imported assets before publishing, or
    /// <see langword="null"/> for a session that holds no payloads.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public EditorWorkspaceSession(
        ContentSnapshot baseSnapshot,
        IContentServiceGateway gateway,
        string auditIdentity,
        IAssetPayloadStore? assetPayloads = null)
    {
        ArgumentNullException.ThrowIfNull(baseSnapshot);
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentException.ThrowIfNullOrWhiteSpace(auditIdentity);

        _baseSnapshot = baseSnapshot;
        _gateway = gateway;
        _assetPayloads = assetPayloads ?? EmptyAssetPayloadStore.Instance;
        _assetUploads = new AssetUploadService(gateway, _assetPayloads);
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
            var previous = _diff;
            var continuesGroup = coalesceWithPrevious &&
                _openGroupId != 0 &&
                _commands.Count > 0 &&
                _commands[^1].GroupId == _openGroupId &&
                CanCoalesce(_commands[^1].Edit, edit);

            // The workspace undo stack is never used; the session owns grouping and replays its own log,
            // so the edit is applied plainly and every applied edit is kept.
            _workspace.Apply(edit);
            var current = _workspace.Diff();
            var changed = FindChange(previous, edit.Path) != FindChange(current, edit.Path);
            _diff = current;

            if (changed)
            {
                var groupId = continuesGroup ? _openGroupId : ++_nextGroupId;
                _commands.Add(new LogEntry(edit, groupId));

                // A tile edit opens a stroke group even when it is the first tile of the stroke, so the
                // following coalescible tiles join it. Any other edit closes the open group.
                _openGroupId = edit is SetTileEdit ? groupId : 0;
                _undone.Clear();
                _mutationVersion++;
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
    public async Task<EditorPublishResult> PublishAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        if (Interlocked.CompareExchange(ref _publishInFlight, 1, 0) != 0)
        {
            return new EditorPublishResult(
                EditorPublishOutcome.Busy,
                null,
                [],
                "A publish is already in progress; this attempt was refused.");
        }

        try
        {
            return await PublishCoreAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _publishInFlight, 0);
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
        // The semaphore is deliberately left undisposed: a validation or publish pass may still be
        // completing on a worker thread, and SemaphoreSlim only owns a kernel handle when a caller has
        // requested WaitHandle. Marking the session disposed is sufficient and keeps late continuations
        // from observing ObjectDisposedException.
        _disposed = true;
    }

    private async Task<EditorPublishResult> PublishCoreAsync(CancellationToken ct)
    {
        // Every await resumes on the caller: StateChanged below reaches buttons and views.
        var input = CaptureInput();
        if (!input.HasChanges)
        {
            return new EditorPublishResult(
                EditorPublishOutcome.NothingToPublish,
                null,
                [],
                "The workspace has no changes to publish.");
        }

        var validation = await Task.Run(() => Validate(input, ct), ct).ConfigureAwait(true);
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
                .ConfigureAwait(true);
        }
        catch (InvalidOperationException exception)
        {
            return new EditorPublishResult(
                EditorPublishOutcome.Failed,
                null,
                [],
                exception.Message);
        }

        // Only the draft's own assets are revision assets. Editor-held payloads that no document declares
        // yet still have to reach the service, but they must not be reported as part of the revision.
        var referencedHashes = draftSnapshot.Assets.Items
            .Select(static asset => asset.ContentHash)
            .Where(static hash => hash != ContentHash.Empty)
            .Distinct()
            .ToArray();
        var uploadHashes = referencedHashes
            .Concat(_assetPayloads.Hashes)
            .Distinct()
            .ToArray();

        var uploads = await _assetUploads.UploadMissingAsync(uploadHashes, ct).ConfigureAwait(true);
        if (!uploads.Succeeded)
        {
            return new EditorPublishResult(
                EditorPublishOutcome.AssetUploadFailed,
                null,
                [],
                FormattableString.Invariant(
                    $"Publish blocked: {uploads.Failures.Length} asset payload(s) could not be stored. The live revision was not touched."))
            {
                AssetUploads = uploads.Assets,
            };
        }

        EditorPublishReceipt receipt;
        try
        {
            receipt = await _gateway
                .PublishDraftAsync(input.BaseRevision, ContentRevision.Empty, input.Commands, referencedHashes, ct)
                .ConfigureAwait(true);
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
        if (rebased)
        {
            // A successful publish replaces the base revision and clears the command log. Editors that
            // render the draft (the map canvas in particular) must rebuild against the new revision
            // even though no edit was staged.
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        var diagnostics = validation.Diagnostics.AddRange(receipt.Diagnostics);
        var message = rebased
            ? FormattableString.Invariant($"Published validated revision {receipt.Revision.Revision.Value:D}. The workspace was reopened at the published base.")
            : FormattableString.Invariant($"Published validated revision {receipt.Revision.Revision.Value:D}. The draft changed during publication and was left open.");

        return new EditorPublishResult(
            EditorPublishOutcome.Published,
            receipt.Revision,
            diagnostics,
            message)
        {
            AssetUploads = uploads.Assets,
        };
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

    private PublishInput CaptureInput()
    {
        _gate.Wait();
        try
        {
            return new PublishInput(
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

    private readonly record struct PublishInput(
        ContentSnapshot BaseSnapshot,
        ContentRevision DraftRevision,
        ImmutableArray<WorkspaceEdit> Commands,
        int Version,
        bool HasChanges)
    {
        internal ContentRevision BaseRevision => BaseSnapshot.Revision;
    }

    /// <summary>One command in the publish log with the undo/redo group it belongs to.</summary>
    private readonly record struct LogEntry(WorkspaceEdit Edit, int GroupId);
}
