using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CryBits.Content.Definitions.Tilesets;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>A three by three picture of which neighbours a pattern has.</summary>
public sealed class NeighborIcon : Control
{
    /// <summary>The neighbour mask.</summary>
    public static readonly StyledProperty<byte> MaskProperty = AvaloniaProperty.Register<NeighborIcon, byte>(
        nameof(Mask)
    );

    /// <summary>The colour of the tile and its neighbours.</summary>
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<NeighborIcon, IBrush?>(
        nameof(Fill)
    );

    // Row by row around the centre; zero is the tile itself.
    private static readonly AutotileNeighbors[] Cells =
    [
        AutotileNeighbors.NorthWest,
        AutotileNeighbors.North,
        AutotileNeighbors.NorthEast,
        AutotileNeighbors.West,
        AutotileNeighbors.None,
        AutotileNeighbors.East,
        AutotileNeighbors.SouthWest,
        AutotileNeighbors.South,
        AutotileNeighbors.SouthEast,
    ];

    static NeighborIcon()
    {
        AffectsRender<NeighborIcon>(MaskProperty, FillProperty);
    }

    /// <inheritdoc cref="MaskProperty" />
    public byte Mask
    {
        get => GetValue(MaskProperty);
        set => SetValue(MaskProperty, value);
    }

    /// <inheritdoc cref="FillProperty" />
    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        var (width, height) = (Bounds.Width / 3, Bounds.Height / 3);
        for (var index = 0; index < Cells.Length; index++)
        {
            var on = Cells[index] == AutotileNeighbors.None || (Mask & (byte)Cells[index]) != 0;
            if (on)
            {
                context.FillRectangle(
                    Fill ?? Brushes.Gray,
                    new Rect(index % 3 * width, index / 3 * height, width - 1, height - 1)
                );
            }
        }
    }
}
