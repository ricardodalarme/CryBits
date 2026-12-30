using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Assets;

/// <summary>The images and sounds of the game.</summary>
public sealed partial class AssetsModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public AssetsModuleView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
