namespace CryBits.Editor.Ui.Dialogs;

/// <summary>The answer of the New map dialog.</summary>
public sealed record NewMapRequest(string Name, int Width, int Height);

/// <summary>The name and size of a new map.</summary>
public sealed class NewMapDialog : EditorDialog<NewMapRequest?>
{
    /// <summary>The map name.</summary>
    public string Name
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(CanAccept));
            }
        }
    } = string.Empty;

    /// <summary>The width in tiles.</summary>
    public int Width
    {
        get;
        set => SetProperty(ref field, value);
    } = 40;

    /// <summary>The height in tiles.</summary>
    public int Height
    {
        get;
        set => SetProperty(ref field, value);
    } = 30;

    /// <summary>The longest side a map may have.</summary>
    public int LargestSide { get; init; } = 1000;

    /// <inheritdoc />
    public override bool IsForm => true;

    /// <inheritdoc />
    public override bool CanAccept => Name.Trim().Length > 0;

    /// <inheritdoc />
    public override NewMapRequest? Cancelled => null;

    /// <inheritdoc />
    public override NewMapRequest? Accepted => CanAccept ? new(Name.Trim(), Width, Height) : null;
}
