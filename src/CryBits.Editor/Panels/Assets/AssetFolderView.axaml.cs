using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Assets;

/// <summary>The folders of the game's files.</summary>
public sealed partial class AssetFolderView : UserControl
{
    /// <summary>Creates the view.</summary>
    public AssetFolderView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
