using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>The tile grid drawn over a tileset image, where a click picks a tile.</summary>
public sealed class TileGridControl : Control
{
    /// <summary>The tiles to outline, in image pixels.</summary>
    public static readonly StyledProperty<IReadOnlyList<AtlasTileRow>?> TilesProperty = AvaloniaProperty.Register<
        TileGridControl,
        IReadOnlyList<AtlasTileRow>?
    >(nameof(Tiles));

    /// <summary>The picked tile.</summary>
    public static readonly StyledProperty<AtlasTileRow?> SelectedProperty = AvaloniaProperty.Register<
        TileGridControl,
        AtlasTileRow?
    >(nameof(Selected), defaultBindingMode: BindingMode.TwoWay);

    /// <summary>The magnification the grid is shown at, so the lines stay one screen pixel wide.</summary>
    public static readonly StyledProperty<double> ZoomProperty = AvaloniaProperty.Register<TileGridControl, double>(
        nameof(Zoom),
        1
    );

    /// <summary>The colour of the grid lines.</summary>
    public static readonly StyledProperty<IBrush?> GridBrushProperty = AvaloniaProperty.Register<
        TileGridControl,
        IBrush?
    >(nameof(GridBrush));

    /// <summary>The colour of the outline around the picked tile.</summary>
    public static readonly StyledProperty<IBrush?> SelectionBrushProperty = AvaloniaProperty.Register<
        TileGridControl,
        IBrush?
    >(nameof(SelectionBrush));

    /// <summary>Whether blocked tiles are tinted.</summary>
    public static readonly StyledProperty<bool> ShowBlockedProperty = AvaloniaProperty.Register<TileGridControl, bool>(
        nameof(ShowBlocked)
    );

    /// <summary>Runs after a click picked a tile, also the one already picked.</summary>
    public static readonly StyledProperty<ICommand?> PickedCommandProperty = AvaloniaProperty.Register<
        TileGridControl,
        ICommand?
    >(nameof(PickedCommand));

    static TileGridControl()
    {
        AffectsRender<TileGridControl>(
            TilesProperty,
            SelectedProperty,
            ZoomProperty,
            GridBrushProperty,
            SelectionBrushProperty,
            ShowBlockedProperty
        );
    }

    /// <inheritdoc cref="ShowBlockedProperty" />
    public bool ShowBlocked
    {
        get => GetValue(ShowBlockedProperty);
        set => SetValue(ShowBlockedProperty, value);
    }

    /// <inheritdoc cref="PickedCommandProperty" />
    public ICommand? PickedCommand
    {
        get => GetValue(PickedCommandProperty);
        set => SetValue(PickedCommandProperty, value);
    }

    /// <inheritdoc cref="TilesProperty" />
    public IReadOnlyList<AtlasTileRow>? Tiles
    {
        get => GetValue(TilesProperty);
        set => SetValue(TilesProperty, value);
    }

    /// <inheritdoc cref="SelectedProperty" />
    public AtlasTileRow? Selected
    {
        get => GetValue(SelectedProperty);
        set => SetValue(SelectedProperty, value);
    }

    /// <inheritdoc cref="ZoomProperty" />
    public double Zoom
    {
        get => GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    /// <inheritdoc cref="GridBrushProperty" />
    public IBrush? GridBrush
    {
        get => GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    /// <inheritdoc cref="SelectionBrushProperty" />
    public IBrush? SelectionBrush
    {
        get => GetValue(SelectionBrushProperty);
        set => SetValue(SelectionBrushProperty, value);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        // Without a fill the control would only take clicks on its lines.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var scale = Zoom > 0 ? Zoom : 1;
        var line = new Pen(GridBrush, 1 / scale);
        foreach (var tile in Tiles ?? [])
        {
            var area = new Rect(tile.X, tile.Y, tile.Width, tile.Height);
            context.DrawRectangle(line, area);
            if (ShowBlocked && tile.Blocked)
            {
                context.FillRectangle(new SolidColorBrush(Color.FromArgb(110, 230, 70, 60)), area);
            }
        }

        if (Selected is { } picked)
        {
            context.DrawRectangle(
                new Pen(SelectionBrush, 2 / scale),
                new Rect(picked.X, picked.Y, picked.Width, picked.Height)
            );
        }
    }

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var at = e.GetPosition(this);
        Selected = Tiles?.FirstOrDefault(tile => new Rect(tile.X, tile.Y, tile.Width, tile.Height).Contains(at));
        PickedCommand?.Execute(null);
    }
}
