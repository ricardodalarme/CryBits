using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Diagnostics;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Ui.Reveal;

namespace CryBits.Editor.Ui.Mvvm;

/// <summary>
/// One module of the editor: what its tab says and what the shell needs from it.
/// </summary>
public abstract class EditorModuleViewModel : ViewModelBase
{
    /// <summary>Creates a module entry.</summary>
    /// <param name="id">The stable navigation identity.</param>
    /// <param name="title">The display title.</param>
    /// <param name="description">The module description.</param>
    /// <exception cref="ArgumentException">The identity or title is blank.</exception>
    protected EditorModuleViewModel(string id, string title, string description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        Id = id;
        Title = title;
        Description = description;
    }

    /// <summary>Raised after the module changed the draft, so the shell checks it again.</summary>
    public event EventHandler? EditStaged;

    /// <summary>Raised when <see cref="EditorDiagnostics"/> changed.</summary>
    public event EventHandler? DiagnosticsChanged;

    /// <summary>The stable navigation identity, such as <c>maps</c>.</summary>
    public string Id { get; }

    /// <summary>The display title.</summary>
    public string Title { get; }

    /// <summary>The module description.</summary>
    public string Description { get; }

    /// <summary>Asks the author before something is deleted. Without it the module just deletes.</summary>
    public IEditorDialogs? Dialogs { get; set; }

    /// <summary>The module-local status line.</summary>
    public string Status
    {
        get;
        protected set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>The problems only this module can see, on top of the workspace validation.</summary>
    public virtual IReadOnlyList<Diagnostic> EditorDiagnostics => [];

    /// <summary>Shows one session in the module.</summary>
    /// <param name="session">The session the shell owns.</param>
    public virtual void AttachSession(IProjectSession session) { }

    /// <summary>Takes the documents that have an error in the problems panel, so the module can mark them.</summary>
    /// <param name="documents">The documents. Do not raise <see cref="DiagnosticsChanged"/> from here.</param>
    public virtual void ShowErrors(IReadOnlyList<DocumentPath> documents) { }

    /// <summary>Finds the document a diagnostic of this module points at.</summary>
    /// <param name="diagnostic">The diagnostic.</param>
    /// <param name="path">The document.</param>
    /// <returns>Whether the diagnostic is one of this module's.</returns>
    public virtual bool TryResolveDiagnostic(Diagnostic diagnostic, out DocumentPath path)
    {
        path = default;
        return false;
    }

    /// <summary>Whether this module edits a document.</summary>
    /// <param name="path">The document.</param>
    public virtual bool Handles(DocumentPath path) => false;

    /// <summary>Selects a document this module <see cref="Handles"/>.</summary>
    /// <param name="path">The document.</param>
    public virtual void Reveal(DocumentPath path) { }

    /// <summary>Opens whatever hides a field of the revealed document, such as an event page.</summary>
    /// <param name="path">The field.</param>
    public virtual void RevealField(ValidationPath path) { }

    /// <summary>The name an author knows a document by, or <see langword="null"/>.</summary>
    /// <param name="path">The document.</param>
    public virtual string? NameOf(DocumentPath path) => null;

    /// <summary>Asks before something is deleted, listing what uses it.</summary>
    protected async Task<bool> ConfirmDeleteAsync(string name, string kind, IReadOnlyList<DialogRow> usedBy) =>
        Dialogs is null || await Dialogs.ShowAsync(ChangeListDialog.Delete(name, kind, usedBy)).ConfigureAwait(true);

    /// <summary>Raises <see cref="EditStaged"/>.</summary>
    protected internal void RaiseEditStaged() => EditStaged?.Invoke(this, EventArgs.Empty);

    /// <summary>Raises <see cref="DiagnosticsChanged"/>.</summary>
    protected void RaiseDiagnosticsChanged() => DiagnosticsChanged?.Invoke(this, EventArgs.Empty);
}
