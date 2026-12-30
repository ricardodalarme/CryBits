using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Usage;

/// <summary>The "used by" links of an image or sound.</summary>
public sealed partial class AssetUsageListView : UserControl
{
    /// <summary>Creates the view.</summary>
    public AssetUsageListView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
