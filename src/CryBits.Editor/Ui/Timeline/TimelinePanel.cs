using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;

namespace CryBits.Editor.Ui.Timeline;

/// <summary>Places its children by time: across by start and length, down by row.</summary>
public sealed class TimelinePanel : Panel
{
    /// <summary>The height of one row.</summary>
    public const double LaneHeight = 22;

    /// <summary>The time the panel's width stands for.</summary>
    public static readonly AttachedProperty<double> SpanProperty = AvaloniaProperty.RegisterAttached<
        TimelinePanel,
        Control,
        double
    >("Span", 1, inherits: true);

    /// <summary>When a child starts.</summary>
    public static readonly AttachedProperty<double> StartProperty = AvaloniaProperty.RegisterAttached<
        TimelinePanel,
        Control,
        double
    >("Start");

    /// <summary>How long a child takes; a child is never narrower than its minimum width.</summary>
    public static readonly AttachedProperty<double> LengthProperty = AvaloniaProperty.RegisterAttached<
        TimelinePanel,
        Control,
        double
    >("Length");

    /// <summary>The row of a child, or -1 for one as tall as the panel.</summary>
    public static readonly AttachedProperty<int> LaneProperty = AvaloniaProperty.RegisterAttached<
        TimelinePanel,
        Control,
        int
    >("Lane");

    static TimelinePanel()
    {
        AffectsArrange<TimelinePanel>(SpanProperty);
        AffectsParentArrange<TimelinePanel>(StartProperty, LengthProperty, LaneProperty);
        AffectsParentMeasure<TimelinePanel>(LaneProperty);
    }

    /// <summary>Reads <see cref="SpanProperty"/>.</summary>
    public static double GetSpan(Control control) => control.GetValue(SpanProperty);

    /// <summary>Writes <see cref="SpanProperty"/>.</summary>
    public static void SetSpan(Control control, double value) => control.SetValue(SpanProperty, value);

    /// <summary>Reads <see cref="StartProperty"/>.</summary>
    public static double GetStart(Control child) => child.GetValue(StartProperty);

    /// <summary>Writes <see cref="StartProperty"/>.</summary>
    public static void SetStart(Control child, double value) => child.SetValue(StartProperty, value);

    /// <summary>Reads <see cref="LengthProperty"/>.</summary>
    public static double GetLength(Control child) => child.GetValue(LengthProperty);

    /// <summary>Writes <see cref="LengthProperty"/>.</summary>
    public static void SetLength(Control child, double value) => child.SetValue(LengthProperty, value);

    /// <summary>Reads <see cref="LaneProperty"/>.</summary>
    public static int GetLane(Control child) => child.GetValue(LaneProperty);

    /// <summary>Writes <see cref="LaneProperty"/>.</summary>
    public static void SetLane(Control child, int value) => child.SetValue(LaneProperty, value);

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        var lanes = 1;
        foreach (var child in Children)
        {
            child.Measure(new Size(availableSize.Width, LaneHeight));
            lanes = Math.Max(lanes, Value(child, LaneProperty) + 1);
        }

        return new Size(0, lanes * LaneHeight);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        var span = Math.Max(1, GetSpan(this));
        foreach (var child in Children)
        {
            var width = Math.Max(Minimum(child), finalSize.Width * Value(child, LengthProperty) / span);
            var left = Math.Clamp(
                finalSize.Width * Value(child, StartProperty) / span,
                0,
                Math.Max(0, finalSize.Width - width)
            );
            var lane = Value(child, LaneProperty);
            child.Arrange(
                lane < 0
                    ? new Rect(left, 0, width, finalSize.Height)
                    : new Rect(left, lane * LaneHeight, width, LaneHeight)
            );
        }

        return finalSize;
    }

    // Items controls wrap each item in a presenter; the values sit on what it shows.
    private static Control Content(Control child) => child is ContentPresenter { Child: { } shown } ? shown : child;

    private static T Value<T>(Control child, AttachedProperty<T> property) => Content(child).GetValue(property);

    private static double Minimum(Control child) => Content(child).MinWidth;
}
