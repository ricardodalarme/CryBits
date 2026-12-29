using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Workspace.Diffs;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Pipeline.Workspace.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Session;

/// <summary>How a save ended.</summary>
public enum SaveOutcome
{
    /// <summary>The draft is written.</summary>
    Saved = 0,

    /// <summary>Nothing is written because the draft has errors.</summary>
    ValidationBlocked = 1,

    /// <summary>Nothing is written because another program changed the target.</summary>
    Conflict = 2,

    /// <summary>The draft could not be written.</summary>
    Failed = 3,

    /// <summary>There are no unsaved changes.</summary>
    NothingToSave = 4,

    /// <summary>Another save is running.</summary>
    Busy = 5,
}

/// <summary>The result of a save.</summary>
/// <param name="Outcome">How it ended.</param>
/// <param name="Diagnostics">The problems found, when the draft was checked.</param>
/// <param name="Message">What to tell the game maker.</param>
public sealed record SaveResult(SaveOutcome Outcome, ImmutableArray<Diagnostic> Diagnostics, string Message);

/// <summary>One open game being edited: edit, undo, check and save.</summary>
public interface IProjectSession : IDisposable
{
    /// <summary>The effect, condition and event command kinds this project's content may name.</summary>
    ContentVocabulary Vocabulary { get; }

    /// <summary>The revision of what was opened or last saved.</summary>
    ContentRevision BaseRevision { get; }

    /// <summary>The revision of the draft.</summary>
    ContentRevision DraftRevision { get; }

    /// <summary>Whether the draft differs from what was opened or last saved.</summary>
    bool HasChanges { get; }

    /// <summary>Whether <see cref="Undo"/> does something.</summary>
    bool CanUndo { get; }

    /// <summary>Whether <see cref="Redo"/> does something.</summary>
    bool CanRedo { get; }

    /// <summary>The documents that have unsaved changes.</summary>
    IReadOnlyList<DocumentPath> DirtyDocuments { get; }

    /// <summary>Raised after the draft or the history changes.</summary>
    event EventHandler? StateChanged;

    /// <summary>Applies one edit.</summary>
    /// <param name="edit">The edit.</param>
    /// <param name="coalesceWithPrevious">Whether it continues the stroke of the previous tile edit.</param>
    void Apply(WorkspaceEdit edit, bool coalesceWithPrevious = false);

    /// <summary>Applies several edits as one undo step; a rejected edit leaves none applied.</summary>
    /// <param name="edits">The edits.</param>
    /// <param name="coalesceWithPrevious">Whether they continue the open stroke.</param>
    void ApplyAll(IReadOnlyList<WorkspaceEdit> edits, bool coalesceWithPrevious = false);

    /// <summary>Takes the last step back. Saving does not clear the history.</summary>
    void Undo();

    /// <summary>Applies the last step taken back again.</summary>
    void Redo();

    /// <summary>Makes everything applied until the result is disposed one undo step.</summary>
    IDisposable BeginUndoGroup();

    /// <summary>Discards unsaved changes and the history.</summary>
    void RevertAll();

    /// <summary>What differs from what was opened or last saved.</summary>
    WorkspaceDiff Diff();

    /// <summary>The draft as content.</summary>
    /// <param name="snapshot">The draft.</param>
    bool TryGetDraftSnapshot([NotNullWhen(true)] out ContentSnapshot? snapshot);

    /// <summary>Checks the draft away from the calling thread.</summary>
    /// <param name="ct">Cancels the check.</param>
    Task<WorkspaceValidationResult> ValidateAsync(CancellationToken ct = default);

    /// <summary>Finds the document a problem is about.</summary>
    /// <param name="diagnostic">The problem.</param>
    /// <param name="path">The document.</param>
    bool TryResolveDiagnostic(Diagnostic diagnostic, out DocumentPath path);

    /// <summary>Saves the draft, writing away from the calling thread.</summary>
    /// <param name="ct">Cancels the save before it writes.</param>
    Task<SaveResult> SaveAsync(CancellationToken ct = default);

    /// <summary>Takes the assets the game folder now has.</summary>
    /// <param name="assets">The assets.</param>
    void ReplaceAssets(AssetCatalog assets);
}
