using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Maps;

/// <summary>What the canvas shows and how it is zoomed.</summary>
public sealed partial class MapToolbarView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapToolbarView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
