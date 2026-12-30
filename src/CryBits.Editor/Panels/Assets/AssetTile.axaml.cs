using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Assets;

/// <summary>One file in the grid or the list.</summary>
public sealed partial class AssetTile : UserControl
{
    /// <summary>Creates the view.</summary>
    public AssetTile()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
