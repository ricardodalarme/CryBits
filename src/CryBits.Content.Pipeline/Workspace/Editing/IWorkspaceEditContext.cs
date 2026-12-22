using CryBits.Content.Pipeline.Workspace.Documents;

namespace CryBits.Content.Pipeline.Workspace.Editing;

/// <summary>
/// Read-only document access available to one edit application.
/// </summary>
/// <remarks>
/// The context exposes the workspace draft as it is just before the edit is applied. It never exposes
/// the base snapshot, the overlay, or any mutable state, so an edit cannot mutate a document other
/// than the one its <see cref="WorkspaceEdit.Path"/> names.
/// </remarks>
internal interface IWorkspaceEditContext
{
    /// <summary>Attempts to read one document from the current draft.</summary>
    /// <param name="path">The document path.</param>
    /// <param name="value">The current value, or <see langword="null"/> when the document is absent.</param>
    /// <returns><see langword="true"/> when the draft holds the document.</returns>
    bool TryGetDocument(DocumentPath path, out object? value);
}
