using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Folders;
using CryBits.Editor.Panels.Animations;
using CryBits.Rendering.Animation;
using SkiaSharp;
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
                y + cell.Height <= asset.Height ? y : _cursor.Y);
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
                grid.Top + (Math.Max(0, at.Y - grid.Top) / grid.Down * grid.Down));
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

/// <summary>One picture, large, with a point on it that a click or the arrow keys move.</summary>
public sealed class AnchorControl : Control
{
    private const double Box = 192;

    /// <summary>The image file.</summary>
    public static readonly StyledProperty<string?> ImagePathProperty =
        AvaloniaProperty.Register<AnchorControl, string?>(nameof(ImagePath));

    /// <summary>The picture.</summary>
    public static readonly StyledProperty<AnimationFrame?> PictureProperty =
        AvaloniaProperty.Register<AnchorControl, AnimationFrame?>(nameof(Picture));

    /// <summary>The point, in pixels of the picture.</summary>
    public static readonly StyledProperty<(int X, int Y)?> PointProperty =
        AvaloniaProperty.Register<AnchorControl, (int X, int Y)?>(nameof(Point));

    /// <summary>Whether the point is set on this picture; a guessed one is drawn hollow.</summary>
    public static readonly StyledProperty<bool> OwnPointProperty =
        AvaloniaProperty.Register<AnchorControl, bool>(nameof(OwnPoint));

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

    private static double Zoom(AnimationFrame frame) => Math.Max(1, Math.Floor(Box / Math.Max(frame.Width, frame.Height)));
}

/// <summary>Plays one animation in every direction, side by side.</summary>
public sealed class SheetPreviewControl : Control
{
    private const double Box = 128;
    private const double Gap = 12;
    private const double LabelHeight = 20;

    /// <summary>The sheets to draw, the body and what it wears.</summary>
    public static readonly StyledProperty<IReadOnlyList<PreviewLayer>?> LayersProperty =
        AvaloniaProperty.Register<SheetPreviewControl, IReadOnlyList<PreviewLayer>?>(nameof(Layers));

    /// <summary>The sheet whose directions and animation lead.</summary>
    public static readonly StyledProperty<AssetDescriptor?> AssetProperty =
        AvaloniaProperty.Register<SheetPreviewControl, AssetDescriptor?>(nameof(Asset));

    /// <summary>The animation to play.</summary>
    public static readonly StyledProperty<string?> AnimationProperty =
        AvaloniaProperty.Register<SheetPreviewControl, string?>(nameof(Animation));

    /// <summary>The clock, in game ticks.</summary>
    public static readonly StyledProperty<long> TickProperty =
        AvaloniaProperty.Register<SheetPreviewControl, long>(nameof(Tick));

    /// <summary>Whether the step before shows lightly behind the current one.</summary>
    public static readonly StyledProperty<bool> ShowPreviousProperty =
        AvaloniaProperty.Register<SheetPreviewControl, bool>(nameof(ShowPrevious));

    private readonly Dictionary<(string Path, LookTint Tint), Bitmap?> _images = [];

    static SheetPreviewControl()
    {
        AffectsRender<SheetPreviewControl>(LayersProperty, AssetProperty, AnimationProperty, TickProperty, ShowPreviousProperty);
        AffectsMeasure<SheetPreviewControl>(AssetProperty);
    }

    /// <inheritdoc cref="LayersProperty"/>
    public IReadOnlyList<PreviewLayer>? Layers
    {
        get => GetValue(LayersProperty);
        set => SetValue(LayersProperty, value);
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

    /// <inheritdoc cref="ShowPreviousProperty"/>
    public bool ShowPrevious
    {
        get => GetValue(ShowPreviousProperty);
        set => SetValue(ShowPreviousProperty, value);
    }

    /// <summary>
    /// The time into an animation at a tick of the preview clock. One that plays once starts again
    /// after a short pause, so it can be watched.
    /// </summary>
    public static long Elapsed(AssetDescriptor asset, SpriteSheetAnimation clip, long tick)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(clip);
        var total = 0L;
        for (var step = 0; step < clip.FramesPerDirection(asset.SpriteSheet!.Directions); step++)
        {
            total += clip.FrameTicks ?? asset.Frames[clip.FrameIndices[step]].DurationTicks;
        }

        return tick % (clip.Loop ? total : total + 20);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        if (Asset is not { SpriteSheet: { } sheet } body
            || Layers is not { } layers
            || Animation is null
            || !sheet.TryGetAnimation(Animation, out var clip))
        {
            return;
        }

        var elapsed = (ulong)Elapsed(body, clip!, Tick);
        var size = body.Frames[0];
        var zoom = Math.Max(1, Math.Floor(Box / Math.Max(size.Width, size.Height)));
        var foreground = GetValue(TextElement.ForegroundProperty) ?? Brushes.Gray;
        for (var direction = 0; direction < (int)sheet.Directions; direction++)
        {
            var (column, row) = (direction % 4, direction / 4);
            var cell = new Rect(column * (Box + Gap), row * (Box + LabelHeight + Gap), Box, Box);
            context.FillRectangle(Brushes.DimGray, cell);
            var corner = new Point(cell.Center.X - (size.Width * zoom / 2), cell.Center.Y - (size.Height * zoom / 2));
            var facing = LayerPreview.Facing(sheet.Directions, direction);
            using (context.PushClip(cell))
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
            {
                foreach (var layer in layers.OrderBy(layer => layer.Layer.OrderFor(facing)))
                {
                    var theirs = layer.Asset.SpriteSheet!;
                    if (ImageOf(layer) is not { } image
                        || (!theirs.TryGetAnimation(Animation, out var played) && !theirs.TryGetAnimation("idle", out played)))
                    {
                        continue;
                    }

                    var facingRow = LayerPreview.Row(sheet.Directions, direction, theirs.Directions);
                    var picture = CharacterAnimationPlayer.PictureAt(layer.Asset, played!, facingRow, elapsed);
                    var count = played!.FramesPerDirection(theirs.Directions);
                    var frame = layer.Asset.Frames[played.FrameIndices[(facingRow * count) + picture]];
                    // Layers meet at their pivots, as in the game.
                    var at = corner + new Point(
                        (body.PivotX - layer.Asset.PivotX) * zoom,
                        (body.PivotY - layer.Asset.PivotY) * zoom);
                    var mirrored = false;
                    if (layer.Layer.HeldAt is var held and not AnchorPoint.None)
                    {
                        var pose = body.Frames[clip!.FrameIndices[
                            (direction * clip.FramesPerDirection(sheet.Directions))
                            + CharacterAnimationPlayer.PictureAt(body, clip, direction, elapsed)]];
                        var (x, y) = SheetAnchors.On(body, pose, direction, held);
                        var grip = theirs.AnchorOn(frame, held) ?? (frame.Width / 2, frame.Height / 2);
                        mirrored = theirs.Directions == SpriteSheetDirections.One
                            && SheetAnchors.FacesLeft(sheet.Directions, direction);
                        at = corner + new Point((x - (mirrored ? frame.Width - grip.X : grip.X)) * zoom, (y - grip.Y) * zoom);
                    }

                    var to = new Rect(at, new Size(frame.Width * zoom, frame.Height * zoom));
                    if (ShowPrevious && count > 1 && !mirrored)
                    {
                        var before = layer.Asset.Frames[played.FrameIndices[(facingRow * count) + ((picture + count - 1) % count)]];
                        using (context.PushOpacity(0.35))
                        {
                            Draw(context, image, before, to);
                        }
                    }

                    Draw(context, image, mirrored ? frame with { Mirrored = !frame.Mirrored } : frame, to);
                }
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
        foreach (var image in _images.Values)
        {
            image?.Dispose();
        }

        _images.Clear();
    }

    private static void Draw(DrawingContext context, Bitmap image, AnimationFrame frame, Rect to)
    {
        // Flipped around the middle of where it lands.
        using (context.PushTransform(frame.Mirrored
            ? new Matrix(-1, 0, 0, 1, to.Left + to.Right, 0)
            : Matrix.Identity))
        {
            context.DrawImage(image, new Rect(frame.X, frame.Y, frame.Width, frame.Height), to);
        }
    }

    // A layer's colour is multiplied in, as the game does.
    private Bitmap? ImageOf(PreviewLayer layer)
    {
        if (layer.ImagePath is not { } path)
        {
            return null;
        }

        var tint = layer.Layer.Tint ?? LookTint.White;
        if (!_images.TryGetValue((path, tint), out var image))
        {
            _images[(path, tint)] = image = Load(path, tint);
        }

        return image;
    }

    private static Bitmap? Load(string path, LookTint tint)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        if (tint == LookTint.White)
        {
            return new Bitmap(path);
        }

        using var source = SKBitmap.Decode(path);
        if (source is null)
        {
            return null;
        }

        using var surface = SKSurface.Create(new SKImageInfo(source.Width, source.Height));
        using var filter = SKColorFilter.CreateBlendMode(new SKColor(tint.R, tint.G, tint.B, tint.A), SKBlendMode.Modulate);
        using var paint = new SKPaint { ColorFilter = filter };
        surface.Canvas.DrawBitmap(source, 0, 0, paint);
        using var picture = surface.Snapshot();
        using var data = picture.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = data.AsStream();
        return new Bitmap(stream);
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
