using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace CryBits.Editor.Ui.Timeline;

/// <summary>
/// Dragging and arrow keys on the clips of a <see cref="TimelineView"/>. The bar follows the pointer and the
/// change is written once, when it is let go, so it is one step to undo.
/// </summary>
internal sealed class TimelineEditing
{
    private const double Slop = 3;
    private const double Edge = 8;
    private const double SnapPixels = 6;

    private readonly TimelineView _view;
    private Button? _button;
    private Point _from;
    private bool _resizes;
    private bool _dragging;
    private double _start;
    private double _length;
    private string? _refocus;

    internal TimelineEditing(TimelineView view)
    {
        _view = view;
        // Buttons handle their presses, and the release has to be taken before they click.
        view.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Bubble, handledEventsToo: true);
        view.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        view.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
        view.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        view.AddHandler(Button.ClickEvent, OnClick, RoutingStrategies.Bubble, handledEventsToo: true);
        view.LayoutUpdated += (_, _) => Refocus();
    }

    private TimelineViewModel? Timeline => _view.DataContext as TimelineViewModel;

    private static Button? ClipButton(object? source) =>
        (source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is { DataContext: TimelineClip } button
            ? button
            : null;

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        _button = null;
        if (
            ClipButton(e.Source) is not { DataContext: TimelineClip clip } button
            || !e.GetCurrentPoint(button).Properties.IsLeftButtonPressed
        )
        {
            return;
        }

        _resizes = clip.CanResize && e.GetPosition(button).X >= button.Bounds.Width - Edge;
        if (_resizes || clip.CanMove)
        {
            _button = button;
            _from = e.GetPosition(_view);
            _dragging = false;
        }
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_button?.DataContext is not TimelineClip clip || Timeline is not { } timeline)
        {
            return;
        }

        var pixels = e.GetPosition(_view).X - _from.X;
        _dragging |= Math.Abs(pixels) > Slop;
        var width = _view.Bounds.Width - TimelineView.NameWidth;
        if (!_dragging || width <= 0)
        {
            return;
        }

        var unit = timeline.Span / width;
        var near = e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? 0 : SnapPixels * unit;
        (_start, _length) = _resizes
            ? (clip.Start, timeline.ResizeTo(clip, pixels * unit, near))
            : (timeline.MoveTo(clip, pixels * unit, near), clip.Length);
        TimelinePanel.SetStart(_button, _start);
        TimelinePanel.SetLength(_button, _length);
        _button.FindAncestorOfType<TimelinePanel>()?.InvalidateArrange();
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        var button = _button;
        _button = null;
        if (!_dragging || button?.DataContext is not TimelineClip clip)
        {
            return;
        }

        _dragging = false;
        e.Handled = true;
        e.Pointer.Capture(null);
        Write(clip, _start, _length);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (
            e.Key is not (Key.Left or Key.Right)
            || ClipButton(e.Source) is not { DataContext: TimelineClip clip }
            || Timeline is not { } timeline
        )
        {
            return;
        }

        e.Handled = true;
        var step = e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? 1 : timeline.Step;
        var delta = e.Key == Key.Left ? -step : step;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            Write(clip, clip.Start, timeline.ResizeTo(clip, delta, 0));
        }
        else
        {
            Write(clip, timeline.MoveTo(clip, delta, 0), clip.Length);
        }
    }

    // Choosing another part builds the clips anew, like a change does.
    private void OnClick(object? sender, RoutedEventArgs e)
    {
        if (ClipButton(e.Source) is { DataContext: TimelineClip { IsSelected: false } clip })
        {
            _refocus = clip.Name;
        }
    }

    private void Write(TimelineClip clip, double start, double length)
    {
        if (clip.Edit is not { } edit || (start == clip.Start && length == clip.Length))
        {
            return;
        }

        _refocus = clip.Name;
        edit.Commit(start, length);
    }

    // The clips are built anew after a change; the keyboard stays on the one it was on.
    private void Refocus()
    {
        if (_refocus is not { } name)
        {
            return;
        }

        var button = _view
            .GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(found => found.DataContext is TimelineClip clip && clip.Name == name);
        if (button is { IsFocused: false })
        {
            // Once only: a later layout must not take the keyboard from a field.
            _refocus = null;
            Dispatcher.UIThread.Post(() => button.Focus(NavigationMethod.Directional));
        }
    }
}
