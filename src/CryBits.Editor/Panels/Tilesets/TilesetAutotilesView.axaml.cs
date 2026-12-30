using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>The autotile rules of the tileset.</summary>
public sealed partial class TilesetAutotilesView : UserControl
{
    /// <summary>Creates the view.</summary>
    public TilesetAutotilesView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
