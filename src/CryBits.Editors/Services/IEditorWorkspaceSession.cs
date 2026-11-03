using CryBits.Content.Catalogs;
using CryBits.Content.Workspace.Diffs;
using CryBits.Content.Workspace.Documents;
using CryBits.Content.Workspace.Editing;
using CryBits.Content.Workspace.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Editors.Services;

/// <summary>The outcome of one publish attempt.</summary>
public enum EditorPublishOutcome
{
    /// <summary>The service stored a validated revision. It is not live until promoted.</summary>
    Published = 0,

    /// <summary>Local validation found at least one error, so no service call was made.</summary>
    ValidationBlocked = 1,

    /// <summary>The base revision was stale. The live revision was not touched.</summary>
    Conflict = 2,

    /// <summary>The service rejected or failed the publish. The live revision was not touched.</summary>
    Failed = 3,

    /// <summary>The workspace has no changes to publish.</summary>
    NothingToPublish = 4,

    /// <summary>Another publish is already in flight, so this attempt was refused without a service call.</summary>
    Busy = 5,

    /// <summary>A referenced asset payload could not be streamed to the service, so nothing was published.</summary>
    AssetUploadFailed = 6,
}

/// <summary>
/// The result of one workspace publish attempt.
/// </summary>
/// <param name="Outcome">The outcome category.</param>
/// <param name="Revision">The stored revision when the publish succeeded.</param>
/// <param name="Diagnostics">The local and service diagnostics associated with the attempt.</param>
/// <param name="Message">A human-readable summary.</param>
public sealed record EditorPublishResult(
    EditorPublishOutcome Outcome,
    EditorRevisionRecord? Revision,
    ImmutableArray<Diagnostic> Diagnostics,
    string Message)
{
    /// <summary>The per-asset upload outcomes of the pre-publish upload step.</summary>
    /// <remarks>
    /// Empty when the publish never reached the upload step, for example when local validation blocked
    /// it. Every referenced payload contributes one outcome when the step ran.
    /// </remarks>
    public ImmutableArray<AssetUploadOutcome> AssetUploads { get; init; } = [];

    /// <summary>Returns <see langword="true"/> when a validated revision was stored.</summary>
    public bool Succeeded => Outcome == EditorPublishOutcome.Published;
}

/// <summary>
/// A published revision together with the service validation report that was current at publish time.
/// </summary>
/// <param name="Revision">The stored validated revision.</param>
/// <param name="Diagnostics">The diagnostics reported by the content service.</param>
public sealed record EditorPublishReceipt(
    EditorRevisionRecord Revision,
    ImmutableArray<Diagnostic> Diagnostics);

/// <summary>The outcome of one promote or rollback call.</summary>
/// <param name="Success">Whether the service accepted the operation.</param>
/// <param name="Revision">The affected revision.</param>
/// <param name="Message">A human-readable summary.</param>
public sealed record EditorRevisionActionResult(
    bool Success,
    EditorRevisionRecord? Revision,
    string Message);

/// <summary>
/// One editable workspace session, opened at an immutable base revision.
/// </summary>
/// <remarks>
/// <para>
/// The session is the only object a view model uses to stage content. Every change is a typed
/// <see cref="WorkspaceEdit"/> applied through <see cref="CryBits.Content.Workspace.ContentWorkspace"/>;
/// there is no direct catalog mutation. The session tracks the effective edit sequence so a publish can
/// replay exactly the current draft into a service-side workspace, even after undo or redo.
/// </para>
/// <para>
/// The log keeps every applied edit. A coalesced stroke groups consecutive edits into one undo/redo
/// unit, but it never replaces an edit: undo removes the whole last group, redo re-applies the whole
/// group, and the publish log always replays the complete draft. The log therefore agrees with
/// <see cref="Diff"/> at every point.
/// </para>
/// <para>
/// Validation runs against the draft and never mutates it. Publishing validates locally first, then
/// delegates compilation and asset materialization to the service; a failure leaves the previous live
/// revision untouched. Promotion and rollback are always service calls.
/// </para>
/// </remarks>
public interface IEditorWorkspaceSession : IDisposable
{
    /// <summary>The published revision the workspace was opened against.</summary>
    ContentRevision BaseRevision { get; }

    /// <summary>The revision the current draft materializes under.</summary>
    ContentRevision DraftRevision { get; }

    /// <summary>Returns <see langword="true"/> when the draft has staged changes.</summary>
    bool HasChanges { get; }

    /// <summary>Returns <see langword="true"/> when there is an edit to undo.</summary>
    bool CanUndo { get; }

    /// <summary>Returns <see langword="true"/> when there is an undone edit to redo.</summary>
    bool CanRedo { get; }

    /// <summary>The dirty documents in stable path order.</summary>
    IReadOnlyList<DocumentPath> DirtyDocuments { get; }

    /// <summary>The audit identity attributed to this editing session.</summary>
    string AuditIdentity { get; }

    /// <summary>Raised after a staged change, undo, redo, or revert.</summary>
    event EventHandler? StateChanged;

    /// <summary>Applies one typed edit. A rejected edit leaves the workspace unchanged.</summary>
    /// <param name="edit">The edit to apply.</param>
    /// <param name="coalesceWithPrevious">
    /// When <see langword="true"/> and the edit continues a tile stroke, it joins the previous stroke's
    /// undo/redo group. The edit is still appended to the publish log; grouping never discards an edit.
    /// </param>
    /// <exception cref="ArgumentException">The edit is not applicable to the current draft.</exception>
    void Apply(WorkspaceEdit edit, bool coalesceWithPrevious = false);

    /// <summary>Reverts the most recent edit, or the whole stroke group it belongs to.</summary>
    void Undo();

    /// <summary>Reapplies the most recently undone edit, or the whole stroke group it belongs to.</summary>
    void Redo();

    /// <summary>Removes every change and clears the undo and redo history.</summary>
    void RevertAll();

    /// <summary>Returns the document diff of the draft against its base.</summary>
    /// <returns>The stable diff. It always reflects the same edits the publish log replays.</returns>
    WorkspaceDiff Diff();

    /// <summary>Reads the current draft as an immutable snapshot.</summary>
    /// <param name="snapshot">
    /// The materialized draft when it can be produced; otherwise <see langword="null"/>. The snapshot is
    /// cached per mutation, so reading it repeatedly between edits does not rematerialize the catalogs.
    /// </param>
    /// <returns><see langword="true"/> when a readable draft exists.</returns>
    /// <remarks>
    /// This is the read seam the map editor uses to resolve map chunks, palettes, and assets without
    /// touching the underlying catalog. It never mutates the draft and never publishes anything.
    /// </remarks>
    bool TryGetDraftSnapshot([NotNullWhen(true)] out ContentSnapshot? snapshot);

    /// <summary>Validates the draft without mutating it.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The validation result.</returns>
    /// <exception cref="OperationCanceledException">The token is cancelled.</exception>
    Task<WorkspaceValidationResult> ValidateAsync(CancellationToken ct = default);

    /// <summary>Resolves a diagnostic source to the document an editor should open.</summary>
    /// <param name="diagnostic">The diagnostic to resolve.</param>
    /// <param name="path">The resolved document path.</param>
    /// <returns><see langword="true"/> when the source names an editable document.</returns>
    bool TryResolveDiagnostic(Diagnostic diagnostic, out DocumentPath path);

    /// <summary>Validates and publishes the current draft through the content service.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>
    /// The publish result. The revision is stored as validated, never promoted. Local validation and the
    /// service both replay the full command log. Referenced asset payloads the service does not already
    /// store are streamed and hash-verified before the draft is stored; a failed upload returns
    /// <see cref="EditorPublishOutcome.AssetUploadFailed"/> and leaves the live revision untouched. On
    /// success the session reopens at the published revision and clears its command log. Only one
    /// publish may be in flight: a concurrent attempt is refused with
    /// <see cref="EditorPublishOutcome.Busy"/>.
    /// </returns>
    Task<EditorPublishResult> PublishAsync(CancellationToken ct = default);

    /// <summary>Promotes a validated revision to live through the content service.</summary>
    /// <param name="revision">The validated revision.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The operation result.</returns>
    Task<EditorRevisionActionResult> PromoteAsync(ContentRevision revision, CancellationToken ct = default);

    /// <summary>Rolls back to a previous revision through the content service.</summary>
    /// <param name="revision">The revision to make live.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The operation result.</returns>
    Task<EditorRevisionActionResult> RollbackAsync(ContentRevision revision, CancellationToken ct = default);

    /// <summary>Lists recent revisions newest first.</summary>
    /// <param name="limit">The maximum number of records.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The revision records.</returns>
    Task<IReadOnlyList<EditorRevisionRecord>> ListRevisionsAsync(int limit, CancellationToken ct = default);
}
