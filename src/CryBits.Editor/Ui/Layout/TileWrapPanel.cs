using Avalonia;
using Avalonia.Controls;

namespace CryBits.Editor.Ui.Layout;

/// <summary>
/// A wrap panel of equal tiles that share its whole width: as many columns as fit, none left empty.
/// </summary>
public sealed class TileWrapPanel : WrapPanel
{
    /// <summary>The narrowest a tile gets.</summary>
    public static readonly StyledProperty<double> MinItemWidthProperty = AvaloniaProperty.Register<
        TileWrapPanel,
        double
    >(nameof(MinItemWidth), 100);

    static TileWrapPanel()
    {
        AffectsMeasure<TileWrapPanel>(MinItemWidthProperty);
    }

    /// <inheritdoc cref="MinItemWidthProperty" />
    public double MinItemWidth
    {
        get => GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size constraint)
    {
        if (double.IsFinite(constraint.Width) && constraint.Width > 0)
        {
            var columns = Math.Max(1, (int)(constraint.Width / MinItemWidth));
            var width = Math.Floor(constraint.Width / columns);
            if (ItemWidth != width)
            {
                ItemWidth = width;
            }
        }

        return base.MeasureOverride(constraint);
    }
}
