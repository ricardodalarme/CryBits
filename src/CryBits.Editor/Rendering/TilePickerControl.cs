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

    /// <summary>Runs after a click chose a tile.</summary>
    public static readonly StyledProperty<ICommand?> PickedCommandProperty = AvaloniaProperty.Register<
        TilePickerControl,
        ICommand?
    >(nameof(PickedCommand));

    private Bitmap? _image;

    static TilePickerControl()
    {
        AffectsRender<TilePickerControl>(TileSizeProperty, ImagePathProperty, SourceXProperty, SourceYProperty);
        AffectsMeasure<TilePickerControl>(ImagePathProperty);
    }

    /// <inheritdoc cref="PickedCommandProperty" />
    public ICommand? PickedCommand
    {
        get => GetValue(PickedCommandProperty);
        set => SetValue(PickedCommandProperty, value);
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

        context.DrawRectangle(new Pen(Brushes.Yellow, 2), new Rect(SourceX, SourceY, TileSize, TileSize));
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

        SourceX = (int)point.X / TileSize * TileSize;
        SourceY = (int)point.Y / TileSize * TileSize;
        PickedCommand?.Execute(null);
        e.Handled = true;
    }
}
