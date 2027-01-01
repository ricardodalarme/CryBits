using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CryBits.Editor.Panels.Effects;
using CryBits.Rendering.DrawLists;

namespace CryBits.Editor.Panels.Previews;

/// <summary>Tiles the same ground used by the spell-casting preview.</summary>
public sealed class PreviewGroundControl : Control
{
    /// <summary>The ground tile's display size.</summary>
    public static readonly StyledProperty<int> TileSizeProperty = AvaloniaProperty.Register<PreviewGroundControl, int>(
        nameof(TileSize),
        64
    );

    private readonly SolidColorBrush _one;
    private readonly SolidColorBrush _two;

    static PreviewGroundControl()
    {
        AffectsRender<PreviewGroundControl>(TileSizeProperty);
    }

    /// <summary>Creates a ground preview using the casting preview's daytime palette.</summary>
    public PreviewGroundControl()
    {
        var (one, two) = PreviewGround.Colors(EffectBackground.Day);
        _one = BrushFor(one);
        _two = BrushFor(two);
    }

    /// <inheritdoc cref="TileSizeProperty" />
    public int TileSize
    {
        get => GetValue(TileSizeProperty);
        set => SetValue(TileSizeProperty, value);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context) => Draw(context, new Rect(Bounds.Size), TileSize, _one, _two);

    private static void Draw(
        DrawingContext context,
        Rect bounds,
        int tileSize,
        SolidColorBrush one,
        SolidColorBrush two
    )
    {
        var tile = Math.Max(1, tileSize);
        var rows = (int)Math.Ceiling(bounds.Height / tile);
        var columns = (int)Math.Ceiling(bounds.Width / tile);
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var brush = ((row + column) & 1) == 0 ? one : two;
                context.FillRectangle(brush, new Rect(column * tile, row * tile, tile, tile));
            }
        }
    }

    private static SolidColorBrush BrushFor(Rgba colour) => new(Color.FromArgb(colour.A, colour.R, colour.G, colour.B));
}

internal static class PreviewGround
{
    internal static (Rgba One, Rgba Two) Colors(EffectBackground background) =>
        background switch
        {
            EffectBackground.Light => (new Rgba(214, 214, 208, 255), new Rgba(202, 202, 196, 255)),
            EffectBackground.Dark => (new Rgba(38, 40, 48, 255), new Rgba(46, 48, 58, 255)),
            _ => (new Rgba(92, 140, 72, 255), new Rgba(100, 150, 78, 255)),
        };
}
