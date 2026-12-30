using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Animations;

/// <summary>The character animations of the game.</summary>
public sealed partial class AnimationsModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public AnimationsModuleView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
