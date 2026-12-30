using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Animations;

/// <summary>The animations and character sheets on the left.</summary>
public sealed partial class AnimationListView : UserControl
{
    /// <summary>Creates the view.</summary>
    public AnimationListView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
