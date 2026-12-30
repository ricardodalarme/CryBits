using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Animations;

/// <summary>What the preview wears.</summary>
public sealed partial class WardrobeView : UserControl
{
    /// <summary>Creates the view.</summary>
    public WardrobeView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
