using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>Tilesets and where assets are used.</summary>
public sealed partial class TilesetModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public TilesetModuleView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
