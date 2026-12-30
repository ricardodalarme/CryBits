using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using CryBits.Core.Time;

namespace CryBits.Editor.Panels.Animations;

/// <summary>The animation playing, on a map or alone.</summary>
public sealed partial class AnimationPreviewView : UserControl
{
    // The game runs at 30 ticks a second.
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1d / TickRate.DefaultHertz) };

    /// <summary>Creates the view.</summary>
    public AnimationPreviewView()
    {
        AvaloniaXamlLoader.Load(this);
        _clock.Tick += (_, _) => (DataContext as AnimationPreview)?.Advance();
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _clock.Start();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _clock.Stop();
        base.OnDetachedFromVisualTree(e);
    }
}
