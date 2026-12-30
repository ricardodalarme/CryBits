using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The maps of the game.</summary>
public sealed partial class MapListView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapListView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
