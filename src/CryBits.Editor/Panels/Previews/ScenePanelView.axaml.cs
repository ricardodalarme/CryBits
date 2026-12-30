using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using CryBits.Core.Time;

namespace CryBits.Editor.Panels.Previews;

/// <summary>A preview picture. Its clock runs only while it can be seen.</summary>
public sealed partial class ScenePanelView : UserControl
{
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1d / TickRate.DefaultHertz) };
    private readonly Stopwatch _since = new();

    /// <summary>Creates the view.</summary>
    public ScenePanelView()
    {
        AvaloniaXamlLoader.Load(this);
        _clock.Tick += (_, _) =>
        {
            if (IsEffectivelyVisible)
            {
                // A stall does not jump the picture forward.
                (DataContext as ScenePanelViewModel)?.Advance(Math.Min(_since.Elapsed.TotalSeconds, 0.1));
            }

            _since.Restart();
        };
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _since.Restart();
        _clock.Start();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _clock.Stop();
        base.OnDetachedFromVisualTree(e);
    }
}
