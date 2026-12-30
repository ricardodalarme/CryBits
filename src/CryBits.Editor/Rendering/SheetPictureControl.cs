using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Folders;

namespace CryBits.Editor.Rendering;

/// <summary>Draws a whole sheet, zoomed, with the pictures of one animation outlined.</summary>
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "Disposes its image when detached from the visual tree."
)]
public sealed class SheetPictureControl : Control
{
    /// <summary>The image file.</summary>
    public static readonly StyledProperty<string?> ImagePathProperty = AvaloniaProperty.Register<
        SheetPictureControl,
        string?
    >(nameof(ImagePath));

    /// <summary>The cut sheet.</summary>
    public static readonly StyledProperty<AssetDescriptor?> AssetProperty = AvaloniaProperty.Register<
        SheetPictureControl,
        AssetDescriptor?
    >(nameof(Asset));

    /// <summary>The animation whose pictures are outlined.</summary>
    public static readonly StyledProperty<string?> AnimationProperty = AvaloniaProperty.Register<
        SheetPictureControl,
        string?
    >(nameof(Animation));

    private readonly SheetImage _image = new();

    static SheetPictureControl()
    {
        AffectsRender<SheetPictureControl>(ImagePathProperty, AssetProperty, AnimationProperty);
        AffectsMeasure<SheetPictureControl>(ImagePathProperty);
        FocusableProperty.OverrideDefaultValue<SheetPictureControl>(true);
    }

    private PixelPoint _cursor;

    /// <summary>Raised with the pixel of the image the maker picked, by click or with Enter.</summary>
    public event EventHandler<PixelPoint>? Picked;

    /// <inheritdoc cref="ImagePathProperty"/>
    public string? ImagePath
    {
        get => GetValue(ImagePathProperty);
        set => SetValue(ImagePathProperty, value);
    }

    /// <inheritdoc cref="AssetProperty"/>
    public AssetDescriptor? Asset
    {
        get => GetValue(AssetProperty);
        set => SetValue(AssetProperty, value);
    }

    /// <inheritdoc cref="AnimationProperty"/>
    public string? Animation
    {
        get => GetValue(AnimationProperty);
        set => SetValue(AnimationProperty, value);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        if (_image.Get(ImagePath) is not { } image)
        {
            return;
        }

        var zoom = Zoom(image);
        var area = new Rect(image.PixelSize.ToSize(1) * zoom);
        context.FillRectangle(Brushes.DimGray, area);
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
        {
            context.DrawImage(image, new Rect(image.PixelSize.ToSize(1)), area);
        }

        if (IsFocused && Asset is { Frames: [var cell, ..] })
        {
            context.DrawRectangle(
                new Pen(Brushes.White, 2),
                new Rect(_cursor.X * zoom, _cursor.Y * zoom, cell.Width * zoom, cell.Height * zoom)
            );
        }

        if (
            Asset is not { SpriteSheet: { } sheet } asset
            || Animation is null
            || !sheet.TryGetAnimation(Animation, out var clip)
        )
        {
            return;
        }

        var pen = new Pen(Brushes.Yellow, 1);
        foreach (var index in clip!.FrameIndices.Distinct())
        {
            var frame = asset.Frames[index];
            context.DrawRectangle(
                pen,
                new Rect(frame.X * zoom, frame.Y * zoom, frame.Width * zoom, frame.Height * zoom)
            );
        }
    }

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_image.Get(ImagePath) is not { } image)
        {
            return;
        }

        var at = e.GetPosition(this) / Zoom(image);
        Focus();
        Pick(new PixelPoint((int)at.X, (int)at.Y));
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Asset is not { Frames: [var cell, ..] } asset)
        {
            return;
        }

        var grid = SheetPatterns.Grid(asset.Frames);
        var (across, down) = e.Key switch
        {
            Key.Left => (-grid.Across, 0),
            Key.Right => (grid.Across, 0),
            Key.Up => (0, -grid.Down),
            Key.Down => (0, grid.Down),
            _ => (0, 0),
        };
        if (e.Key is Key.Enter or Key.Space)
        {
            Pick(_cursor);
        }
        else if ((across, down) != (0, 0))
        {
            var x = Math.Max(grid.Left, _cursor.X + across);
            var y = Math.Max(grid.Top, _cursor.Y + down);
            _cursor = new PixelPoint(
                x + cell.Width <= asset.Width ? x : _cursor.X,
                y + cell.Height <= asset.Height ? y : _cursor.Y
            );
            InvalidateVisual();
        }
        else
        {
            return;
        }

        e.Handled = true;
    }

    private void Pick(PixelPoint at)
    {
        if (Asset is { Frames: [_, ..] } asset)
        {
            var grid = SheetPatterns.Grid(asset.Frames);
            _cursor = new PixelPoint(
                grid.Left + (Math.Max(0, at.X - grid.Left) / grid.Across * grid.Across),
                grid.Top + (Math.Max(0, at.Y - grid.Top) / grid.Down * grid.Down)
            );
            InvalidateVisual();
        }

        Picked?.Invoke(this, at);
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize) =>
        _image.Get(ImagePath) is { } image ? image.PixelSize.ToSize(1) * Zoom(image) : default;

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _image.Dispose();
    }

    private static int Zoom(Bitmap image) =>
        Math.Clamp(420 / Math.Max(image.PixelSize.Width, image.PixelSize.Height), 1, 6);
}
