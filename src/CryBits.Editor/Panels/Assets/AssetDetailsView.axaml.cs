using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Assets;

/// <summary>What the chosen file is and where it is used.</summary>
public sealed partial class AssetDetailsView : UserControl
{
    /// <summary>Creates the view.</summary>
    public AssetDetailsView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
