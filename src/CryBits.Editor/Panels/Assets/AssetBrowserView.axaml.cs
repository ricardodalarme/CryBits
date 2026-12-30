using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Assets;

/// <summary>The search, filters and files.</summary>
public sealed partial class AssetBrowserView : UserControl
{
    /// <summary>Creates the view.</summary>
    public AssetBrowserView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
