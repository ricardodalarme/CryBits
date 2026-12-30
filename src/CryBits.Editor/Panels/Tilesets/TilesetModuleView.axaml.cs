using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>The Tilesets module: the tilesets, the atlas and what is selected.</summary>
public sealed partial class TilesetModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public TilesetModuleView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
