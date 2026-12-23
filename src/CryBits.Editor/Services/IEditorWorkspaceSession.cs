using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Workspace.Diffs;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Pipeline.Workspace.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Editor.Services;

/// <summary>The outcome of one save attempt.</summary>
public enum EditorSaveOutcome
{
    /// <summary>The draft was written.</summary>
    Saved = 0,

    /// <summary>Validation found at least one error, so nothing was written.</summary>
    ValidationBlocked = 1,

    /// <summary>The stored content changed outside the editor.</summary>
    Conflict = 2,

    /// <summary>The store could not write the draft.</summary>
    Failed = 3,

    /// <summary>The draft has no changes.</summary>
    NothingToSave = 4,

    /// <summary>Another save is already running.</summary>
    Busy = 5,
}

/// <summary>The result of one save attempt.</summary>
/// <param name="Outcome">The outcome category.</param>
/// <param name="Diagnostics">What validation found.</param>
/// <param name="Message">A human-readable summary.</param>
public sealed record EditorSaveResult(
    EditorSaveOutcome Outcome,
    ImmutableArray<Diagnostic> Diagnostics,
    string Message);

/// <summary>One editable draft of a game.</summary>
/// <remarks>
/// Every change is a typed <see cref="WorkspaceEdit"/>. A coalesced stroke groups consecutive edits into
/// one undo step.
/// </remarks>
public interface IEditorWorkspaceSession : IDisposable
{
    /// <summary>The revision of the content the draft is edited against.</summary>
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

    /// <summary>Stages several edits as one undo step. Nothing is kept when one of them is rejected.</summary>
    /// <param name="edits">The edits to apply in order.</param>
    /// <param name="coalesceWithPrevious">
    /// When <see langword="true"/> and a stroke group is open, the whole sequence joins that group.
    /// </param>
    /// <exception cref="ArgumentException">An edit does not apply to the draft.</exception>
    void ApplyAll(IReadOnlyList<WorkspaceEdit> edits, bool coalesceWithPrevious = false);

    /// <summary>Reverts the most recent edit, or the whole stroke group it belongs to.</summary>
    void Undo();

    /// <summary>Reapplies the most recently undone edit, or the whole stroke group it belongs to.</summary>
    void Redo();

    /// <summary>
    /// Groups every edit applied until the returned handle is disposed into a single undo/redo step.
    /// </summary>
    /// <returns>A handle that closes the undo group when disposed.</returns>
    IDisposable BeginUndoGroup();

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

    /// <summary>Validates the draft and writes it to the store. A save clears the undo history.</summary>
    Task<EditorSaveResult> SaveAsync(CancellationToken ct = default);

    /// <summary>
    /// Adopts assets that were added to the store outside the edit log, keeping the staged edits.
    /// </summary>
    void ReplaceAssets(AssetCatalog assets);
}
