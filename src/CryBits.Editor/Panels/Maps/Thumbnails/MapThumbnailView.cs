using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CryBits.Content.Maps;

namespace CryBits.Editor.Panels.Maps.Thumbnails;

/// <summary>The picture of one map in a list. The list only makes the rows on screen.</summary>
[SuppressMessage(
    "Design",
    "CA1001",
    Justification = "A control is not disposed; the source is only cancelled and holds nothing else."
)]
public sealed class MapThumbnailView : Control
{
    /// <summary>Where the pictures come from.</summary>
    public static readonly StyledProperty<MapThumbnails?> ThumbnailsProperty = AvaloniaProperty.Register<
        MapThumbnailView,
        MapThumbnails?
    >(nameof(Thumbnails));

    /// <summary>The map shown.</summary>
    public static readonly StyledProperty<MapContent?> MapProperty = AvaloniaProperty.Register<
        MapThumbnailView,
        MapContent?
    >(nameof(Map));

    private CancellationTokenSource? _pending;
    private Bitmap? _picture;

    /// <inheritdoc cref="ThumbnailsProperty" />
    public MapThumbnails? Thumbnails
    {
        get => GetValue(ThumbnailsProperty);
        set => SetValue(ThumbnailsProperty, value);
    }

    /// <inheritdoc cref="MapProperty" />
    public MapContent? Map
    {
        get => GetValue(MapProperty);
        set => SetValue(MapProperty, value);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        if (_picture is null)
        {
            return;
        }

        var size = _picture.PixelSize;
        var scale = Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height);
        var target = new Rect(Bounds.Size).CenterRect(new Rect(0, 0, size.Width * scale, size.Height * scale));
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
        {
            context.DrawImage(_picture, target);
        }
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ThumbnailsProperty || change.Property == MapProperty)
        {
            Load();
        }
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _pending?.Cancel();
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Load();
    }

    private async void Load()
    {
        _pending?.Cancel();
        _pending = new CancellationTokenSource();
        var ct = _pending.Token;
        if (Thumbnails is not { } thumbnails || Map is not { } map)
        {
            _picture = null;
            InvalidateVisual();
            return;
        }

        _picture = thumbnails.Kept(map);
        InvalidateVisual();
        try
        {
            var picture = await thumbnails.GetAsync(map, ct);
            if (!ct.IsCancellationRequested)
            {
                _picture = picture;
                InvalidateVisual();
            }
        }
        catch (OperationCanceledException)
        {
            // The row left the screen.
        }
        catch (IOException)
        {
            // A picture file is being replaced; the next change asks again.
        }
    }
}
