namespace CryBits.Editor.Ui.Dialogs;

/// <summary>One required text value, collected in the editor's standard modal dialog.</summary>
public sealed class TextPromptDialog : EditorDialog<string?>
{
    private readonly Func<string, string?> _validate;

    /// <summary>Creates a prompt whose input is checked as it is typed.</summary>
    /// <param name="validate">Returns a message when the value cannot be accepted.</param>
    public TextPromptDialog(Func<string, string?> validate)
    {
        ArgumentNullException.ThrowIfNull(validate);
        _validate = validate;
    }

    /// <summary>The field label.</summary>
    public string Label { get; init; } = "Name";

    /// <summary>The field's automation name.</summary>
    public string AutomationName { get; init; } = "Name";

    /// <summary>The field's placeholder.</summary>
    public string Placeholder { get; init; } = string.Empty;

    /// <summary>The typed value.</summary>
    public string Value
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? string.Empty))
            {
                Validate();
            }
        }
    } = string.Empty;

    /// <summary>Why the value is not accepted, or empty.</summary>
    public string Error
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    } = string.Empty;

    /// <summary>Whether a validation message is shown.</summary>
    public bool HasError => Error.Length > 0;

    /// <inheritdoc />
    public override bool IsForm => true;

    /// <inheritdoc />
    public override bool CanAccept => Value.Trim().Length > 0 && Error.Length == 0;

    /// <inheritdoc />
    public override string? Cancelled => null;

    /// <inheritdoc />
    public override string? Accepted => CanAccept ? Value.Trim() : null;

    private void Validate()
    {
        Error = _validate(Value.Trim()) ?? string.Empty;
        OnPropertyChanged(nameof(CanAccept));
    }
}
