using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>Where the image is used.</summary>
public sealed partial class TilesetUsageView : UserControl
{
    /// <summary>Creates the view.</summary>
    public TilesetUsageView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
