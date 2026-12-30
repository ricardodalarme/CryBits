using Nox.Avalonia;

namespace CryBits.Editor.Ui.Dialogs;

/// <summary>What every dialog shows around its content: the title and the footer buttons.</summary>
public abstract class EditorDialog : ViewModelBase
{
    /// <summary>Creates the dialog.</summary>
    protected EditorDialog()
    {
        AcceptCommand = new RelayCommand(() => Choose(DialogResult.Primary), () => CanAccept);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CanAccept))
            {
                AcceptCommand.RaiseCanExecuteChanged();
            }
        };
    }

    /// <summary>The accept button and a double click on a choice. Disabled while not <see cref="CanAccept"/>.</summary>
    public RelayCommand AcceptCommand { get; }

    /// <summary>Whether the accept button may be used now.</summary>
    public virtual bool CanAccept => true;

    /// <summary>Whether the dialog asks for input, which has to be filled in before it can be accepted.</summary>
    public virtual bool IsForm => false;

    /// <summary>The title bar text.</summary>
    public required string Title { get; init; }

    /// <summary>What kind of question it is, which styles the dialog.</summary>
    public DialogKind Kind { get; init; } = DialogKind.Confirm;

    /// <summary>The accept button, or <see langword="null"/> when there is only a way out.</summary>
    public string? PrimaryText { get; init; }

    /// <summary>The way out.</summary>
    public string? SecondaryText { get; init; } = "Cancel";

    /// <summary>The button at the left, such as Discard.</summary>
    public string? TertiaryText { get; init; }

    /// <summary>The question in one line, for logs and for an agent that cannot see the dialog.</summary>
    public virtual string Summary => Title;

    /// <summary>Whether Escape, the close button and the way out are the only answers.</summary>
    public bool IsError => Kind == DialogKind.Error;

    /// <summary>Answers the dialog with one of its buttons.</summary>
    public abstract void Choose(DialogResult button);
}

/// <summary>A dialog that ends with a <typeparamref name="TResult"/>.</summary>
public abstract class EditorDialog<TResult> : EditorDialog
{
    private readonly TaskCompletionSource<TResult> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The author's answer.</summary>
    public Task<TResult> Answer => _answer.Task;

    /// <summary>The answer of leaving without choosing.</summary>
    public abstract TResult Cancelled { get; }

    /// <summary>The answer of the accept button.</summary>
    public abstract TResult Accepted { get; }

    /// <summary>The answer of the button at the left.</summary>
    protected virtual TResult Alternative => Cancelled;

    /// <inheritdoc />
    public override void Choose(DialogResult button)
    {
        switch (button)
        {
            case DialogResult.Primary when CanAccept:
                _answer.TrySetResult(Accepted);
                break;
            case DialogResult.Tertiary:
                _answer.TrySetResult(Alternative);
                break;
            case DialogResult.Secondary:
                _answer.TrySetResult(Cancelled);
                break;
        }
    }
}
