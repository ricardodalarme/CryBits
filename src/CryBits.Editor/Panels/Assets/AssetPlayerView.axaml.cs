using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace CryBits.Editor.Panels.Assets;

internal sealed partial class AssetPlayerView : UserControl
{
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(100) };

    public AssetPlayerView()
    {
        AvaloniaXamlLoader.Load(this);
        _clock.Tick += (_, _) => (DataContext as AssetPlayer)?.Advance();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _clock.Start();
    }

    // Leaving the screen must not leave a sound playing.
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _clock.Stop();
        (DataContext as AssetPlayer)?.Stop();
    }
}
