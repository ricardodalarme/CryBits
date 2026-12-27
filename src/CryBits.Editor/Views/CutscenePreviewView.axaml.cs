using CryBits.Core.Time;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using CryBits.Editor.Panels.Cutscenes;

namespace CryBits.Editor.Views;

/// <summary>The live preview beside the cutscene form. Its clock runs only while it can be seen.</summary>
public sealed partial class CutscenePreviewView : UserControl
{
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1d / TickRate.DefaultHertz) };
    private readonly Stopwatch _since = new();

    /// <summary>Creates the view.</summary>
    public CutscenePreviewView()
    {
        AvaloniaXamlLoader.Load(this);
        _clock.Tick += (_, _) =>
        {
            if (IsEffectivelyVisible)
            {
                // A stall does not jump the picture forward.
                (DataContext as CutscenePreviewViewModel)?.Advance(Math.Min(_since.Elapsed.TotalSeconds, 0.1));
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
