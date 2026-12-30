using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Rendering.Animation;
using SkiaSharp;

namespace CryBits.Editor.Rendering;

/// <summary>Plays one animation in every direction, side by side.</summary>
public sealed class SheetPreviewControl : Control
{
    private const double Box = 128;
    private const double Gap = 12;
    private const double LabelHeight = 20;

    /// <summary>The sheets to draw, the body and what it wears.</summary>
    public static readonly StyledProperty<IReadOnlyList<PreviewLayer>?> LayersProperty = AvaloniaProperty.Register<
        SheetPreviewControl,
        IReadOnlyList<PreviewLayer>?
    >(nameof(Layers));

    /// <summary>The sheet whose directions and animation lead.</summary>
    public static readonly StyledProperty<AssetDescriptor?> AssetProperty = AvaloniaProperty.Register<
        SheetPreviewControl,
        AssetDescriptor?
    >(nameof(Asset));

    /// <summary>The animation to play.</summary>
    public static readonly StyledProperty<string?> AnimationProperty = AvaloniaProperty.Register<
        SheetPreviewControl,
        string?
    >(nameof(Animation));

    /// <summary>The clock, in game ticks.</summary>
    public static readonly StyledProperty<long> TickProperty = AvaloniaProperty.Register<SheetPreviewControl, long>(
        nameof(Tick)
    );

    /// <summary>Whether the step before shows lightly behind the current one.</summary>
    public static readonly StyledProperty<bool> ShowPreviousProperty = AvaloniaProperty.Register<
        SheetPreviewControl,
        bool
    >(nameof(ShowPrevious));

    /// <summary>The one direction to draw; every direction when <see langword="null"/>.</summary>
    public static readonly StyledProperty<int?> DirectionProperty = AvaloniaProperty.Register<
        SheetPreviewControl,
        int?
    >(nameof(Direction));

    private readonly Dictionary<(string Path, LookTint Tint), Bitmap?> _images = [];

    static SheetPreviewControl()
    {
        AffectsRender<SheetPreviewControl>(
            TextElement.ForegroundProperty,
            LayersProperty,
            AssetProperty,
            AnimationProperty,
            TickProperty,
            ShowPreviousProperty,
            DirectionProperty
        );
        AffectsMeasure<SheetPreviewControl>(AssetProperty, DirectionProperty);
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

    /// <inheritdoc cref="DirectionProperty"/>
    public int? Direction
    {
        get => GetValue(DirectionProperty);
        set => SetValue(DirectionProperty, value);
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
        if (
            Asset is not { SpriteSheet: { } sheet } body
            || Layers is not { } layers
            || Animation is null
            || !sheet.TryGetAnimation(Animation, out var clip)
        )
        {
            return;
        }

        var elapsed = (ulong)Elapsed(body, clip!, Tick);
        var size = body.Frames[0];
        var zoom = Math.Max(1, Math.Floor(Box / Math.Max(size.Width, size.Height)));
        var foreground = GetValue(TextElement.ForegroundProperty) ?? Brushes.Gray;
        var (first, last) = Shown(sheet);
        for (var direction = first; direction <= last; direction++)
        {
            var (column, row) = ((direction - first) % 4, (direction - first) / 4);
            var cell = new Rect(column * (Box + Gap), row * (Box + LabelHeight + Gap), Box, Box);
            context.FillRectangle(Brushes.DimGray, cell);
            var corner = new Point(cell.Center.X - (size.Width * zoom / 2), cell.Center.Y - (size.Height * zoom / 2));
            using (context.PushClip(cell))
            using (
                context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None })
            )
            {
                foreach (
                    var placed in LayerPreview.Place(body, layers, Animation, direction, (asset, played, row) =>
                        CharacterAnimationPlayer.PictureAt(asset, played, row, elapsed)
                    )
                )
                {
                    if (ImageOf(placed.Layer) is not { } image)
                    {
                        continue;
                    }

                    var to = new Rect(
                        corner + new Point(placed.X * zoom, placed.Y * zoom),
                        new Size(placed.Frame.Width * zoom, placed.Frame.Height * zoom)
                    );
                    if (ShowPrevious && placed.Before is { } before)
                    {
                        using (context.PushOpacity(0.35))
                        {
                            Draw(context, image, before, to);
                        }
                    }

                    Draw(context, image, placed.Frame, to);
                }
            }

            var label = new FormattedText(
                Facing(sheet.Directions, direction),
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                Typeface.Default,
                12,
                foreground
            );
            context.DrawText(label, new Point(cell.Center.X - (label.Width / 2), cell.Bottom + 2));
        }
    }

    private (int First, int Last) Shown(SpriteSheetDefinition sheet) =>
        Direction is { } one && one >= 0 && one < (int)sheet.Directions ? (one, one) : (0, (int)sheet.Directions - 1);

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Asset?.SpriteSheet is not { } sheet)
        {
            return default;
        }

        var (first, last) = Shown(sheet);
        var count = last - first + 1;
        var columns = Math.Min(4, count);
        var rows = (count + 3) / 4;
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
        using (context.PushTransform(frame.Mirrored ? new Matrix(-1, 0, 0, 1, to.Left + to.Right, 0) : Matrix.Identity))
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
        using var filter = SKColorFilter.CreateBlendMode(
            new SKColor(tint.R, tint.G, tint.B, tint.A),
            SKBlendMode.Modulate
        );
        using var paint = new SKPaint { ColorFilter = filter };
        surface.Canvas.DrawBitmap(source, 0, 0, paint);
        using var picture = surface.Snapshot();
        using var data = picture.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = data.AsStream();
        return new Bitmap(stream);
    }

    private static string Facing(SpriteSheetDirections directions, int direction) =>
        directions switch
        {
            SpriteSheetDirections.One => "Every direction",
            SpriteSheetDirections.Four => direction switch
            {
                0 => "Up",
                1 => "Right",
                2 => "Down",
                _ => "Left",
            },
            _ => direction switch
            {
                0 => "Up",
                1 => "Up right",
                2 => "Right",
                3 => "Down right",
                4 => "Down",
                5 => "Down left",
                6 => "Left",
                _ => "Up left",
            },
        };
}
