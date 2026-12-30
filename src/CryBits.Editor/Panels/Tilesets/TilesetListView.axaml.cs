using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>The tilesets and the form that makes one.</summary>
public sealed partial class TilesetListView : UserControl
{
    /// <summary>Creates the view.</summary>
    public TilesetListView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
