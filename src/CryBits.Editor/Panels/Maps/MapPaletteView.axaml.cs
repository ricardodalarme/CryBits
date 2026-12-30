using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The tileset to paint from and the tile picked in it.</summary>
public sealed partial class MapPaletteView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapPaletteView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
