using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using CryBits.Content.Formulas;

namespace CryBits.Editor.Panels.Rules;

/// <summary>
/// Draws a compact level-curve graph of <see cref="FormulaSamplePoint"/> values using the current theme foreground.
/// </summary>
public sealed class FormulaCurveControl : Control
{
    /// <summary>Identifies the <see cref="Points"/> styled property.</summary>
    public static readonly StyledProperty<IReadOnlyList<FormulaSamplePoint>?> PointsProperty =
        AvaloniaProperty.Register<FormulaCurveControl, IReadOnlyList<FormulaSamplePoint>?>(nameof(Points));

    /// <summary>Identifies the <see cref="Stroke"/> styled property.</summary>
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<
        FormulaCurveControl,
        IBrush?
    >(nameof(Stroke));

    static FormulaCurveControl()
    {
        AffectsRender<FormulaCurveControl>(PointsProperty, StrokeProperty, TextElement.ForegroundProperty);
    }

    /// <summary>The colour of the curve; the text colour when not set.</summary>
    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    /// <summary>The sampled level points to plot from lowest to highest level.</summary>
    public IReadOnlyList<FormulaSamplePoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width < 16 || bounds.Height < 16)
        {
            return;
        }

        var foreground = TextElement.GetForeground(this) ?? Brushes.Gray;
        var gridPen = new Pen(foreground, 1.0);
        var stroke = Stroke ?? foreground;
        var curvePen = new Pen(stroke, 2.0, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

        const double PadLeft = 6;
        const double PadRight = 6;
        const double PadTop = 8;
        const double PadBottom = 8;
        var plotW = bounds.Width - PadLeft - PadRight;
        var plotH = bounds.Height - PadTop - PadBottom;

        using (context.PushOpacity(0.16))
        {
            context.DrawRectangle(null, gridPen, bounds.Deflate(0.5), 4, 4);
            var midY = PadTop + plotH * 0.5;
            context.DrawLine(gridPen, new Point(PadLeft, midY), new Point(PadLeft + plotW, midY));
        }

        var points = Points;
        if (points is null || points.Count == 0)
        {
            return;
        }

        var minVal = long.MaxValue;
        var maxVal = long.MinValue;
        for (var i = 0; i < points.Count; i++)
        {
            var v = points[i].Value;
            if (v < minVal)
            {
                minVal = v;
            }

            if (v > maxVal)
            {
                maxVal = v;
            }
        }

        if (minVal == maxVal)
        {
            minVal -= 1;
            maxVal += 1;
        }

        var span = (double)(maxVal - minVal);
        var count = points.Count;

        Point Map(int index)
        {
            var x = count == 1 ? PadLeft + plotW * 0.5 : PadLeft + (plotW * index / (count - 1));
            var normalized = (points[index].Value - minVal) / span;
            var y = PadTop + plotH * (1.0 - normalized);
            return new Point(x, y);
        }

        var geometry = new StreamGeometry();
        using (var gc = geometry.Open())
        {
            var first = Map(0);
            gc.BeginFigure(first, isFilled: false);
            for (var i = 1; i < count; i++)
            {
                gc.LineTo(Map(i));
            }
        }

        context.DrawGeometry(null, curvePen, geometry);

        var startPt = Map(0);
        var endPt = Map(count - 1);
        context.DrawEllipse(stroke, null, startPt, 3, 3);
        context.DrawEllipse(stroke, null, endPt, 3, 3);
    }
}
