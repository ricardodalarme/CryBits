using CryBits.Content.Pipeline.Workspace.Validation;

namespace CryBits.Content.Pipeline.Tools;

/// <summary>The outcome of one staged content change, undo, or revert.</summary>
/// <param name="Saved">Whether the folder was saved with the draft.</param>
/// <param name="Files">The files written or deleted, relative to the project folder.</param>
/// <param name="Validation">The validation pass over the draft after the operation.</param>
public sealed record ContentEditResult(
    bool Saved,
    IReadOnlyList<string> Files,
    WorkspaceValidationResult Validation)
{
    /// <summary>Whether the draft has no blocking validation errors.</summary>
    public bool IsValid => !Validation.HasErrors;
}
