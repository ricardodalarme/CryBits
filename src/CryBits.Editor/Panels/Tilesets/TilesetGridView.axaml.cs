using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>Cutting the tileset into tiles.</summary>
public sealed partial class TilesetGridView : UserControl
{
    /// <summary>Creates the view.</summary>
    public TilesetGridView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
