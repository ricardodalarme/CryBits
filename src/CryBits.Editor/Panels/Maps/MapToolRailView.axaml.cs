using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The column of tools next to the canvas.</summary>
public sealed partial class MapToolRailView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapToolRailView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
