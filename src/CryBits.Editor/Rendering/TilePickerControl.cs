using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace CryBits.Editor.Rendering;

/// <summary>A tileset image where a click chooses the tile to paint with.</summary>
public sealed class TilePickerControl : Control
{
    /// <summary>The tileset image file.</summary>
    public static readonly StyledProperty<string?> ImagePathProperty = AvaloniaProperty.Register<
        TilePickerControl,
        string?
    >(nameof(ImagePath));

    /// <summary>The left edge of the chosen tile, in image pixels.</summary>
    public static readonly StyledProperty<int> SourceXProperty = AvaloniaProperty.Register<TilePickerControl, int>(
        nameof(SourceX),
        defaultBindingMode: BindingMode.TwoWay
    );

    /// <summary>The top edge of the chosen tile, in image pixels.</summary>
    public static readonly StyledProperty<int> SourceYProperty = AvaloniaProperty.Register<TilePickerControl, int>(
        nameof(SourceY),
        defaultBindingMode: BindingMode.TwoWay
    );

    public static readonly StyledProperty<int> TileSizeProperty = AvaloniaProperty.Register<TilePickerControl, int>(
        nameof(TileSize),
        MapViewport.TilePixels
    );

    /// <summary>How many tiles wide the selection is.</summary>
    public static readonly StyledProperty<int> StampWidthProperty = AvaloniaProperty.Register<TilePickerControl, int>(
        nameof(StampWidth),
        1,
        defaultBindingMode: BindingMode.TwoWay
    );

    /// <summary>How many tiles tall the selection is.</summary>
    public static readonly StyledProperty<int> StampHeightProperty = AvaloniaProperty.Register<TilePickerControl, int>(
        nameof(StampHeight),
        1,
        defaultBindingMode: BindingMode.TwoWay
    );

    private (int X, int Y)? _dragFrom;

    /// <summary>Runs after a click chose a tile.</summary>
    public static readonly StyledProperty<ICommand?> PickedCommandProperty = AvaloniaProperty.Register<
        TilePickerControl,
        ICommand?
    >(nameof(PickedCommand));

    private Bitmap? _image;

    static TilePickerControl()
    {
        AffectsRender<TilePickerControl>(
            TileSizeProperty,
            ImagePathProperty,
            SourceXProperty,
            SourceYProperty,
            StampWidthProperty,
            StampHeightProperty
        );
        AffectsMeasure<TilePickerControl>(ImagePathProperty);
    }

    /// <inheritdoc cref="PickedCommandProperty" />
    public ICommand? PickedCommand
    {
        get => GetValue(PickedCommandProperty);
        set => SetValue(PickedCommandProperty, value);
    }

    /// <inheritdoc cref="StampWidthProperty" />
    public int StampWidth
    {
        get => GetValue(StampWidthProperty);
        set => SetValue(StampWidthProperty, value);
    }

    /// <inheritdoc cref="StampHeightProperty" />
    public int StampHeight
    {
        get => GetValue(StampHeightProperty);
        set => SetValue(StampHeightProperty, value);
    }

    /// <inheritdoc cref="ImagePathProperty" />
    public string? ImagePath
    {
        get => GetValue(ImagePathProperty);
        set => SetValue(ImagePathProperty, value);
    }

    /// <inheritdoc cref="SourceXProperty" />
    /// <summary>The edge of one tile of the sheet, in pixels.</summary>
    public int TileSize
    {
        get => GetValue(TileSizeProperty);
        set => SetValue(TileSizeProperty, value);
    }

    public int SourceX
    {
        get => GetValue(SourceXProperty);
        set => SetValue(SourceXProperty, value);
    }

    /// <inheritdoc cref="SourceYProperty" />
    public int SourceY
    {
        get => GetValue(SourceYProperty);
        set => SetValue(SourceYProperty, value);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        if (_image is null)
        {
            return;
        }

        var area = new Rect(_image.Size);
        context.FillRectangle(Brushes.DimGray, area);
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
        {
            context.DrawImage(_image, area);
        }

        context.DrawRectangle(
            new Pen(Brushes.Yellow, 2),
            new Rect(SourceX, SourceY, StampWidth * TileSize, StampHeight * TileSize)
        );
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize) => _image?.Size ?? default;

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ImagePathProperty)
        {
            return;
        }

        _image?.Dispose();
        _image = ImagePath is { } path && File.Exists(path) ? new Bitmap(path) : null;
    }

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_image is null)
        {
            return;
        }

        var point = e.GetPosition(this);
        if (point.X < 0 || point.Y < 0 || point.X >= _image.Size.Width || point.Y >= _image.Size.Height)
        {
            return;
        }

        var cell = ((int)point.X / TileSize, (int)point.Y / TileSize);
        _dragFrom = cell;
        e.Pointer.Capture(this);
        Select(cell, cell);
        PickedCommand?.Execute(null);
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragFrom is not { } from || _image is null)
        {
            return;
        }

        var point = e.GetPosition(this);
        var x = Math.Clamp((int)point.X, 0, Math.Max(0, (int)_image.Size.Width - 1));
        var y = Math.Clamp((int)point.Y, 0, Math.Max(0, (int)_image.Size.Height - 1));
        Select(from, (x / TileSize, y / TileSize));
    }

    /// <inheritdoc />
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragFrom = null;
        e.Pointer.Capture(null);
    }

    private void Select((int X, int Y) from, (int X, int Y) to)
    {
        SourceX = Math.Min(from.X, to.X) * TileSize;
        SourceY = Math.Min(from.Y, to.Y) * TileSize;
        StampWidth = Math.Abs(to.X - from.X) + 1;
        StampHeight = Math.Abs(to.Y - from.Y) + 1;
    }
}
