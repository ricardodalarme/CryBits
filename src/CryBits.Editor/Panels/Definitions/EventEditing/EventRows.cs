namespace CryBits.Editor.Panels.Definitions.EventEditing;

/// <summary>One command line of the list.</summary>
public sealed class EventLineRow : ViewModelBase
{
    /// <summary>The command as a sentence, indented under what holds it.</summary>
    public override string ToString() => Text.Trim();

    public string Text
    {
        get;
        set => SetProperty(ref field, value);
    } = string.Empty;
}

/// <summary>One editable field of a custom game event command.</summary>
/// <param name="label">The words a game maker reads.</param>
/// <param name="path">The property path on the command record.</param>
/// <param name="value">The initial value as text.</param>
/// <param name="apply">Writes the updated text back to the command.</param>
public sealed class CustomCommandField(string label, string path, string value, Action<string> apply) : ViewModelBase
{
    /// <summary>The words a game maker reads.</summary>
    public string Label { get; } = label;

    /// <summary>The property path on the command record.</summary>
    public string Path { get; } = path;

    /// <summary>The field value edited as text.</summary>
    public string Value
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                apply(value);
            }
        }
    } = value;
}
