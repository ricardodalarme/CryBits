using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>The picture of the tileset with its tile grid.</summary>
public sealed partial class TilesetAtlasView : UserControl
{
    /// <summary>Creates the view.</summary>
    public TilesetAtlasView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
