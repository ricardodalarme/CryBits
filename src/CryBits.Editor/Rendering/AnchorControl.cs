using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CryBits.Content.Assets;

namespace CryBits.Editor.Rendering;

/// <summary>One picture, large, with a point on it that a click or the arrow keys move.</summary>
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "Disposes its image when detached from the visual tree."
)]
public sealed class AnchorControl : Control
{
    private const double Box = 192;

    /// <summary>The image file.</summary>
    public static readonly StyledProperty<string?> ImagePathProperty = AvaloniaProperty.Register<
        AnchorControl,
        string?
    >(nameof(ImagePath));

    /// <summary>The picture.</summary>
    public static readonly StyledProperty<AnimationFrame?> PictureProperty = AvaloniaProperty.Register<
        AnchorControl,
        AnimationFrame?
    >(nameof(Picture));

    /// <summary>The point, in pixels of the picture.</summary>
    public static readonly StyledProperty<(int X, int Y)?> PointProperty = AvaloniaProperty.Register<
        AnchorControl,
        (int X, int Y)?
    >(nameof(Point));

    /// <summary>Whether the point is set on this picture; a guessed one is drawn hollow.</summary>
    public static readonly StyledProperty<bool> OwnPointProperty = AvaloniaProperty.Register<AnchorControl, bool>(
        nameof(OwnPoint)
    );

    private readonly SheetImage _image = new();

    static AnchorControl()
    {
        AffectsRender<AnchorControl>(ImagePathProperty, PictureProperty, PointProperty, OwnPointProperty);
        AffectsMeasure<AnchorControl>(PictureProperty);
        FocusableProperty.OverrideDefaultValue<AnchorControl>(true);
    }

    /// <summary>Raised with the pixel of the picture the maker picked.</summary>
    public event EventHandler<PixelPoint>? Picked;

    /// <inheritdoc cref="ImagePathProperty"/>
    public string? ImagePath
    {
        get => GetValue(ImagePathProperty);
        set => SetValue(ImagePathProperty, value);
    }

    /// <inheritdoc cref="PictureProperty"/>
    public AnimationFrame? Picture
    {
        get => GetValue(PictureProperty);
        set => SetValue(PictureProperty, value);
    }

    /// <inheritdoc cref="PointProperty"/>
    public (int X, int Y)? Point
    {
        get => GetValue(PointProperty);
        set => SetValue(PointProperty, value);
    }

    /// <inheritdoc cref="OwnPointProperty"/>
    public bool OwnPoint
    {
        get => GetValue(OwnPointProperty);
        set => SetValue(OwnPointProperty, value);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        if (Picture is not { } frame || _image.Get(ImagePath) is not { } image)
        {
            return;
        }

        var zoom = Zoom(frame);
        var area = new Rect(0, 0, frame.Width * zoom, frame.Height * zoom);
        context.FillRectangle(Brushes.DimGray, area);
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
        using (context.PushTransform(frame.Mirrored ? new Matrix(-1, 0, 0, 1, area.Width, 0) : Matrix.Identity))
        {
            context.DrawImage(image, new Rect(frame.X, frame.Y, frame.Width, frame.Height), area);
        }

        if (Point is { } point)
        {
            var at = new Rect(point.X * zoom, point.Y * zoom, zoom, zoom);
            context.DrawRectangle(OwnPoint ? Brushes.Magenta : null, new Pen(Brushes.Magenta, 2), at);
            context.DrawRectangle(new Pen(Brushes.White, 1), at.Inflate(2));
        }
    }

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Picture is { } frame)
        {
            var at = e.GetPosition(this) / Zoom(frame);
            Focus();
            Picked?.Invoke(this, new PixelPoint((int)at.X, (int)at.Y));
            e.Handled = true;
        }
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var (across, down) = e.Key switch
        {
            Key.Left => (-1, 0),
            Key.Right => (1, 0),
            Key.Up => (0, -1),
            Key.Down => (0, 1),
            _ => (0, 0),
        };
        if (Point is { } point && ((across, down) != (0, 0) || e.Key is Key.Enter or Key.Space))
        {
            Picked?.Invoke(this, new PixelPoint(point.X + across, point.Y + down));
            e.Handled = true;
        }
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize) =>
        Picture is { } frame ? new Size(frame.Width * Zoom(frame), frame.Height * Zoom(frame)) : default;

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _image.Dispose();
    }

    private static double Zoom(AnimationFrame frame) =>
        Math.Max(1, Math.Floor(Box / Math.Max(frame.Width, frame.Height)));
}
