using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Animations;

/// <summary>How the preview plays and what the animation does when it ends.</summary>
public sealed partial class PlaybackView : UserControl
{
    /// <summary>Creates the view.</summary>
    public PlaybackView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
