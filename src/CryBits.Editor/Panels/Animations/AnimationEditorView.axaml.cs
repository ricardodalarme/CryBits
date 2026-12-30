using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Animations;

/// <summary>The middle of the screen: the chosen animation.</summary>
public sealed partial class AnimationEditorView : UserControl
{
    /// <summary>Creates the view.</summary>
    public AnimationEditorView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
