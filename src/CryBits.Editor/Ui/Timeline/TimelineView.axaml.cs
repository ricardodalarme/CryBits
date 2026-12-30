using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Ui.Timeline;

/// <summary>
/// Tracks against time. Clicking the ruler or an empty part of a track looks at that moment; clips are dragged or
/// moved with the arrow keys.
/// </summary>
public sealed partial class TimelineView : UserControl
{
    internal const double NameWidth = 72;

    /// <summary>Creates the view.</summary>
    public TimelineView()
    {
        AvaloniaXamlLoader.Load(this);
        PointerPressed += OnPressed;
        _ = new TimelineEditing(this);
    }

    // Clips handle their own presses, so only the ruler and empty room arrive here.
    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        var x = e.GetPosition(this).X - NameWidth;
        var width = Bounds.Width - NameWidth;
        if (x >= 0 && width > 0 && DataContext is TimelineViewModel timeline)
        {
            timeline.SeekShare(x / width);
        }
    }
}
