using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Ui.Reveal;

namespace CryBits.Editor.Panels.Definitions.Kinds;

/// <summary>Edits the definitions of one kind: the centre of the screen and its right panel.</summary>
internal abstract class DefinitionEditor(ContentType kind) : ViewModelBase, IDisposable
{
    /// <summary>Raised after a workspace edit was staged.</summary>
    public event EventHandler? EditStaged;

    /// <summary>Raised when <see cref="Issues"/> or <see cref="IsNew"/> changed.</summary>
    public event EventHandler? StateChanged;

    public ContentType Kind => kind;

    public abstract Guid Id { get; }

    public abstract bool IsNew { get; }

    /// <summary>Whether the editor is staging its own edit, so a reload must leave it alone.</summary>
    public virtual bool IsApplying => false;

    /// <summary>What the centre shows.</summary>
    public abstract object Body { get; }

    /// <summary>What the right panel shows, or <see langword="null"/> for no panel.</summary>
    public virtual object? Inspector => null;

    public virtual double InspectorWidth => 280;

    public virtual ImmutableArray<DefinitionFormIssue> Issues => [];

    /// <summary>Opens whatever hides a field, such as an event page or a dialogue line.</summary>
    public virtual void Reveal(ValidationPath path) { }

    public virtual bool CanFilter => false;

    public virtual string Filter
    {
        get => string.Empty;
        set { }
    }

    public virtual void Attach(IProjectSession session) { }

    /// <summary>Shows a definition the author chose, or that changed elsewhere.</summary>
    public abstract void Load(object definition, ContentSnapshot draft);

    /// <summary>Follows a new draft that holds the same definition.</summary>
    public virtual void Sync(ContentSnapshot? draft, object? definition) { }

    public abstract void StartNew(ContentSnapshot draft);

    /// <summary>Writes what is typed but not written yet, before the editor moves on.</summary>
    public virtual void Flush() { }

    /// <summary>Stages rows that are not staged as they are typed; says what happened, if anything.</summary>
    public virtual string? CommitPending() => null;

    /// <summary>Saves by hand, and says what happened.</summary>
    public virtual string Commit()
    {
        Flush();
        return "Changes are staged as you edit.";
    }

    /// <summary>Brings the right panel up to the definition.</summary>
    public virtual void Refresh(ContentSnapshot draft) { }

    public abstract void Clear();

    public virtual void Dispose() { }

    protected void RaiseEditStaged() => EditStaged?.Invoke(this, EventArgs.Empty);

    protected void RaiseStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);
}
