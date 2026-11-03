using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Skia;

namespace CryBits.Editors.Rendering;

/// <summary>
/// The Skia-backed map canvas.
/// </summary>
/// <remarks>
/// <para>
/// The control owns only input routing and the Avalonia custom draw operation. The frame itself comes
/// from <see cref="IMapCanvasSource"/>, which builds an immutable draw list from the cached chunk
/// lists; the control never builds geometry and never reads a surface back to the CPU.
/// </para>
/// <para>
/// Left-drag applies the active tool, the middle or right button pans, and the wheel zooms around the
/// pointer. Pan and zoom are viewport intent only: they invalidate the frame and rebuild the draw list
/// from cached chunk lists rather than rasterizing a zoomed bitmap.
/// </para>
/// </remarks>
public sealed class MapCanvasControl : Control
{
    /// <summary>The editor canvas source the control renders and drives.</summary>
    public static readonly StyledProperty<IMapCanvasSource?> SourceProperty =
        AvaloniaProperty.Register<MapCanvasControl, IMapCanvasSource?>(nameof(Source));

    private bool _panning;
    private Point _panOrigin;
    private bool _toolStroke;

    /// <summary>Creates the canvas.</summary>
    public MapCanvasControl()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    /// <summary>The editor canvas source the control renders and drives.</summary>
    public IMapCanvasSource? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property != SourceProperty)
        {
            return;
        }

        if (change.OldValue is IMapCanvasSource previous)
        {
            previous.FrameInvalidated -= OnFrameInvalidated;
        }

        if (change.NewValue is IMapCanvasSource current)
        {
            current.FrameInvalidated += OnFrameInvalidated;
        }

        InvalidateVisual();
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);

        if (Source is not { } source)
        {
            return;
        }

        int width = (int)Math.Floor(Bounds.Width);
        int height = (int)Math.Floor(Bounds.Height);
        if (width < 1 || height < 1)
        {
            return;
        }

        MapCanvasFrame? frame = source.BuildFrame(width, height);
        if (frame is null)
        {
            return;
        }

        // A frame from a newer revision must never resolve its asset identities against the previous
        // revision's uploads.
        source.Renderer.Activate(frame.Revision);

        context.Custom(new SkiaMapDrawOperation(
            source.Renderer,
            frame.DrawList,
            frame.Camera,
            new RectI(0, 0, width, height)));
    }

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        if (Source is not { } source)
        {
            return;
        }

        PointerPoint point = e.GetCurrentPoint(this);
        Point position = point.Position;
        int x = (int)Math.Floor(position.X);
        int y = (int)Math.Floor(position.Y);

        if (point.Properties.IsLeftButtonPressed)
        {
            source.SelectTile(x, y);
            _toolStroke = true;
            source.ApplyToolAt(x, y, beginStroke: true);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (point.Properties.IsMiddleButtonPressed || point.Properties.IsRightButtonPressed)
        {
            _panning = true;
            _panOrigin = position;
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    /// <inheritdoc />
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        if (Source is not { } source)
        {
            return;
        }

        PointerPoint point = e.GetCurrentPoint(this);
        Point position = point.Position;

        if (_panning)
        {
            int deltaX = (int)Math.Round(position.X - _panOrigin.X);
            int deltaY = (int)Math.Round(position.Y - _panOrigin.Y);
            if (deltaX != 0 || deltaY != 0)
            {
                source.PanByScreen(deltaX, deltaY);
                _panOrigin = position;
            }

            e.Handled = true;
            return;
        }

        if (_toolStroke && point.Properties.IsLeftButtonPressed)
        {
            source.ApplyToolAt(
                (int)Math.Floor(position.X),
                (int)Math.Floor(position.Y),
                beginStroke: false);
            e.Handled = true;
        }
    }

    /// <inheritdoc />
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (!_panning && !_toolStroke)
        {
            return;
        }

        _panning = false;
        _toolStroke = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);

        _panning = false;
        _toolStroke = false;
    }

    /// <inheritdoc />
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        if (Source is not { } source)
        {
            return;
        }

        Point position = e.GetPosition(this);
        source.ZoomAt(
            (int)Math.Floor(position.X),
            (int)Math.Floor(position.Y),
            e.Delta.Y > 0 ? 1 : -1);
        e.Handled = true;
    }

    private void OnFrameInvalidated(object? sender, EventArgs e) => InvalidateVisual();
}
