using Gum.DataTypes;
using Gum.GueDeriving;
using Gum.Wireframe;
using Microsoft.Xna.Framework;

namespace CryBits.Client.Interface;

/// <summary>A small box of text beside the pointer.</summary>
internal sealed class Tooltip
{
    private const int Padding = 6;

    /// <summary>The font of the starter interface, for widgets built in code.</summary>
    public const string Font = "Fonts/LiberationSans-Regular.ttf";

    private readonly TextRuntime _text = new()
    {
        X = Padding,
        Y = Padding,
        Font = Font,
        FontSize = 14,
    };

    public Tooltip()
    {
        Visual = new ContainerRuntime
        {
            Name = "Tooltip",
            WidthUnits = DimensionUnitType.RelativeToChildren,
            Width = Padding,
            HeightUnits = DimensionUnitType.RelativeToChildren,
            Height = Padding,
            Visible = false,
        };
        var back = new RectangleRuntime
        {
            WidthUnits = DimensionUnitType.RelativeToParent,
            Width = 0,
            HeightUnits = DimensionUnitType.RelativeToParent,
            Height = 0,
            FillColor = new Color(12, 14, 22, 245),
            IsFilled = true,
        };
        _text.WidthUnits = DimensionUnitType.RelativeToChildren;
        _text.Width = 0;
        _text.HeightUnits = DimensionUnitType.RelativeToChildren;
        _text.Height = 0;
        Visual.Children.Add(back);
        Visual.Children.Add(_text);
    }

    public ContainerRuntime Visual { get; }

    public void Show(string? text, Color? color, int x, int y)
    {
        Visual.Visible = text is not null;
        if (text is null)
        {
            return;
        }

        _text.Text = text;
        _text.Color = color ?? new Color(255, 255, 255, 255);

        // Stay on screen: flip to the other side of the pointer near the right and bottom edges.
        var width = Visual.AbsoluteWidth;
        var height = Visual.AbsoluteHeight;
        Visual.X = x + 14 + width > GraphicalUiElement.CanvasWidth ? x - width - 6 : x + 14;
        Visual.Y = Math.Max(0, y + 14 + height > GraphicalUiElement.CanvasHeight ? y - height - 6 : y + 14);
    }
}
