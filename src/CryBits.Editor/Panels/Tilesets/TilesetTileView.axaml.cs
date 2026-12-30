using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>The tile picked on the atlas.</summary>
public sealed partial class TilesetTileView : UserControl
{
    /// <summary>Creates the view.</summary>
    public TilesetTileView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
