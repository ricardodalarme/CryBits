namespace CryBits.Editor.Panels.Maps;

/// <summary>One tool of the rail.</summary>
public sealed class MapToolButton : ViewModelBase
{
    private readonly MapEditorViewModel _editor;
    private readonly MapToolKind _tool;

    internal MapToolButton(MapEditorViewModel editor, MapToolKind tool, string title)
    {
        _editor = editor;
        _tool = tool;
        Title = title;
    }

    /// <summary>The word for the tool.</summary>
    public string Title { get; }

    /// <summary>The automation name of the button.</summary>
    public string Name => "Tool " + Title;

    /// <summary>The key of the theme icon.</summary>
    public string IconKey => "NoxIcon" + _tool;

    /// <summary>Whether this is the active tool; setting it chooses the tool.</summary>
    public bool IsActive
    {
        get => _editor.ActiveTool == _tool;
        set
        {
            if (value)
            {
                _editor.ActiveTool = _tool;
            }
        }
    }

    internal void Refresh() => OnPropertyChanged(nameof(IsActive));
}
