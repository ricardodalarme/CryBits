using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CryBits.Content.Assets;
using CryBits.Rendering.Animation;
using System.Globalization;

namespace CryBits.Editor.Rendering;

/// <summary>Draws a whole sheet, zoomed, with the pictures of one animation outlined.</summary>
public sealed class SheetPictureControl : Control
{
    /// <summary>The image file.</summary>
    public static readonly StyledProperty<string?> ImagePathProperty =
        AvaloniaProperty.Register<SheetPictureControl, string?>(nameof(ImagePath));

    /// <summary>The cut sheet.</summary>
    public static readonly StyledProperty<AssetDescriptor?> AssetProperty =
        AvaloniaProperty.Register<SheetPictureControl, AssetDescriptor?>(nameof(Asset));

    /// <summary>The animation whose pictures are outlined.</summary>
    public static readonly StyledProperty<string?> AnimationProperty =
        AvaloniaProperty.Register<SheetPictureControl, string?>(nameof(Animation));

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
        var area = new Rect(image.Size * zoom);
        context.FillRectangle(Brushes.DimGray, area);
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
        {
            context.DrawImage(image, new Rect(image.Size), area);
        }

        if (IsFocused && Asset is { Frames: [var cell, ..] })
        {
            context.DrawRectangle(
                new Pen(Brushes.White, 2),
                new Rect(_cursor.X * zoom, _cursor.Y * zoom, cell.Width * zoom, cell.Height * zoom));
        }

        if (Asset is not { SpriteSheet: { } sheet } asset || Animation is null || !sheet.TryGetAnimation(Animation, out var clip))
        {
            return;
        }

        var pen = new Pen(Brushes.Yellow, 1);
        foreach (var index in clip!.FrameIndices.Distinct())
        {
            var frame = asset.Frames[index];
            context.DrawRectangle(pen, new Rect(frame.X * zoom, frame.Y * zoom, frame.Width * zoom, frame.Height * zoom));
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

        var (across, down) = e.Key switch
        {
            Key.Left => (-cell.Width, 0),
            Key.Right => (cell.Width, 0),
            Key.Up => (0, -cell.Height),
            Key.Down => (0, cell.Height),
            _ => (0, 0),
        };
        if (e.Key is Key.Enter or Key.Space)
        {
            Pick(_cursor);
        }
        else if ((across, down) != (0, 0))
        {
            _cursor = new PixelPoint(
                Math.Clamp(_cursor.X + across, 0, Math.Max(0, asset.Width - cell.Width)),
                Math.Clamp(_cursor.Y + down, 0, Math.Max(0, asset.Height - cell.Height)));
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
        if (Asset is { Frames: [var cell, ..] })
        {
            _cursor = new PixelPoint(at.X / cell.Width * cell.Width, at.Y / cell.Height * cell.Height);
            InvalidateVisual();
        }

        Picked?.Invoke(this, at);
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize) =>
        _image.Get(ImagePath) is { } image ? image.Size * Zoom(image) : default;

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _image.Dispose();
    }

    private static int Zoom(Bitmap image) =>
        Math.Clamp((int)(420 / Math.Max(image.Size.Width, image.Size.Height)), 1, 6);
}

/// <summary>Plays one animation in every direction, side by side.</summary>
public sealed class SheetPreviewControl : Control
{
    private const double Box = 128;
    private const double Gap = 12;
    private const double LabelHeight = 20;

    /// <summary>The image file.</summary>
    public static readonly StyledProperty<string?> ImagePathProperty =
        AvaloniaProperty.Register<SheetPreviewControl, string?>(nameof(ImagePath));

    /// <summary>The cut sheet.</summary>
    public static readonly StyledProperty<AssetDescriptor?> AssetProperty =
        AvaloniaProperty.Register<SheetPreviewControl, AssetDescriptor?>(nameof(Asset));

    /// <summary>The animation to play.</summary>
    public static readonly StyledProperty<string?> AnimationProperty =
        AvaloniaProperty.Register<SheetPreviewControl, string?>(nameof(Animation));

    /// <summary>The clock, in game ticks.</summary>
    public static readonly StyledProperty<long> TickProperty =
        AvaloniaProperty.Register<SheetPreviewControl, long>(nameof(Tick));

    private readonly SheetImage _image = new();

    static SheetPreviewControl()
    {
        AffectsRender<SheetPreviewControl>(ImagePathProperty, AssetProperty, AnimationProperty, TickProperty);
        AffectsMeasure<SheetPreviewControl>(AssetProperty);
    }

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

    /// <inheritdoc cref="TickProperty"/>
    public long Tick
    {
        get => GetValue(TickProperty);
        set => SetValue(TickProperty, value);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        if (_image.Get(ImagePath) is not { } image
            || Asset is not { SpriteSheet: { } sheet } asset
            || Animation is null
            || !sheet.TryGetAnimation(Animation, out var clip))
        {
            return;
        }

        var count = clip!.FramesPerDirection(sheet.Directions);
        var foreground = GetValue(TextElement.ForegroundProperty) ?? Brushes.Gray;
        for (var direction = 0; direction < (int)sheet.Directions; direction++)
        {
            var picture = CharacterAnimationPlayer.PictureAt(asset, clip, direction, (ulong)Tick);
            var frame = asset.Frames[clip.FrameIndices[(direction * count) + picture]];
            var zoom = Math.Max(1, Math.Floor(Box / Math.Max(frame.Width, frame.Height)));
            var (column, row) = (direction % 4, direction / 4);
            var cell = new Rect(column * (Box + Gap), row * (Box + LabelHeight + Gap), Box, Box);
            context.FillRectangle(Brushes.DimGray, cell);
            var size = new Size(frame.Width * zoom, frame.Height * zoom);
            using (context.PushClip(cell))
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
            {
                context.DrawImage(
                    image,
                    new Rect(frame.X, frame.Y, frame.Width, frame.Height),
                    new Rect(cell.Center.X - (size.Width / 2), cell.Center.Y - (size.Height / 2), size.Width, size.Height));
            }

            var label = new FormattedText(
                Facing(sheet.Directions, direction),
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                Typeface.Default,
                12,
                foreground);
            context.DrawText(label, new Point(cell.Center.X - (label.Width / 2), cell.Bottom + 2));
        }
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Asset?.SpriteSheet is not { } sheet)
        {
            return default;
        }

        var columns = Math.Min(4, (int)sheet.Directions);
        var rows = ((int)sheet.Directions + 3) / 4;
        return new Size((columns * (Box + Gap)) - Gap, (rows * (Box + LabelHeight + Gap)) - Gap);
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _image.Dispose();
    }

    private static string Facing(SpriteSheetDirections directions, int direction) => directions switch
    {
        SpriteSheetDirections.One => "Every direction",
        SpriteSheetDirections.Four => direction switch { 0 => "Up", 1 => "Right", 2 => "Down", _ => "Left" },
        _ => direction switch
        {
            0 => "Up", 1 => "Up right", 2 => "Right", 3 => "Down right",
            4 => "Down", 5 => "Down left", 6 => "Left", _ => "Up left",
        },
    };
}

/// <summary>One decoded image, read again when the file name changes.</summary>
internal sealed class SheetImage : IDisposable
{
    private string? _path;
    private Bitmap? _bitmap;

    public Bitmap? Get(string? path)
    {
        if (path != _path || (_bitmap is null && path is not null))
        {
            Dispose();
            _path = path;
            _bitmap = path is not null && File.Exists(path) ? new Bitmap(path) : null;
        }

        return _bitmap;
    }

    public void Dispose()
    {
        _bitmap?.Dispose();
        _bitmap = null;
        _path = null;
    }
}
