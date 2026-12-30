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

    /// <summary>Whether the typed width is not a size a map can have.</summary>
    public bool WidthRejected
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(CanAccept));
            }
        }
    }

    /// <summary>Whether the typed height is not a size a map can have.</summary>
    public bool HeightRejected
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(CanAccept));
            }
        }
    }

    /// <summary>The longest side a map may have.</summary>
    public required int LargestSide { get; init; }

    /// <inheritdoc />
    public override bool IsForm => true;

    /// <inheritdoc />
    public override bool CanAccept => Name.Trim().Length > 0 && !WidthRejected && !HeightRejected;

    /// <inheritdoc />
    public override NewMapRequest? Cancelled => null;

    /// <inheritdoc />
    public override NewMapRequest? Accepted => CanAccept ? new(Name.Trim(), Width, Height) : null;
}
