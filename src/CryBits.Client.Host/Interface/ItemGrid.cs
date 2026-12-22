using CryBits.Core.Ids;
using Gum;
using Gum.DataTypes;
using Gum.Forms.Controls;
using Gum.GueDeriving;
using Gum.Managers;
using Gum.Wireframe;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using RenderingLibrary.Graphics;

namespace CryBits.Client.Host.Interface;

/// <summary>Fills a container with item squares and shows the tooltip of the one under the pointer.</summary>
internal sealed class ItemGrid
{
    /// <summary>The side of one square, in interface units.</summary>
    public const int Cell = 42;

    private readonly GraphicalUiElement _container;
    private readonly Func<GraphicalUiElement> _createButton;
    private readonly Func<AssetId, Texture2D?> _icons;
    private readonly Action _clicked;
    private readonly List<Square> _squares = [];

    public ItemGrid(GraphicalUiElement container, Func<GraphicalUiElement> createButton, Func<AssetId, Texture2D?> icons,
        Action clicked)
    {
        _clicked = clicked;
        _container = container;
        _createButton = createButton;
        _icons = icons;
    }

    public void Show(IReadOnlyList<ListEntry> entries)
    {
        if (_squares.Count < entries.Count)
        {
            _container.ChildrenLayout = ChildrenLayout.LeftToRightStack;
            _container.WrapsChildren = true;
        }

        while (_squares.Count < entries.Count)
        {
            _squares.Add(Create());
        }

        for (var index = 0; index < _squares.Count; index++)
        {
            Square square = _squares[index];
            square.Entry = index < entries.Count ? entries[index] : null;
            square.Button.IsVisible = square.Entry is not null;
            if (square.Entry?.Slot is not { } slot)
            {
                continue;
            }

            Texture2D? icon = slot.Icon is { } id ? _icons(id) : null;
            square.Icon.Texture = icon;
            square.Icon.Visible = icon is not null;
            square.Badge.Text = slot.Badge;
        }
    }

    /// <summary>The tooltip of the square under an element, or <see langword="null"/>.</summary>
    public string? TooltipAt(GraphicalUiElement? over)
    {
        for (var at = over; at is not null; at = at.Parent as GraphicalUiElement)
        {
            if (_squares.Find(s => ReferenceEquals(s.Button.Visual, at)) is { Entry.Slot.Tooltip: { Length: > 0 } tip })
            {
                return tip;
            }
        }

        return null;
    }

    private Square Create()
    {
        GraphicalUiElement visual = _createButton();
        var button = (Button)((InteractiveGue)visual).FormsControlAsObject!;
        button.Text = string.Empty;
        visual.Width = Cell;
        visual.WidthUnits = DimensionUnitType.Absolute;
        visual.Height = Cell;
        visual.HeightUnits = DimensionUnitType.Absolute;

        var icon = new SpriteRuntime
        {
            Width = 32,
            WidthUnits = DimensionUnitType.Absolute,
            Height = 32,
            HeightUnits = DimensionUnitType.Absolute,
        };
        Anchor(icon, HorizontalAlignment.Center, VerticalAlignment.Center);
        var badge = new TextRuntime
        {
            Font = Tooltip.Font,
            FontSize = 10,
            WidthUnits = DimensionUnitType.RelativeToChildren,
            Width = 0,
            HeightUnits = DimensionUnitType.RelativeToChildren,
            Height = 0,
        };
        Anchor(badge, HorizontalAlignment.Right, VerticalAlignment.Bottom);
        visual.Children.Add(icon);
        visual.Children.Add(badge);
        _container.Children.Add(visual);

        var square = new Square(button, icon, badge);
        button.Click += (_, _) =>
        {
            _clicked();
            square.Entry?.Activate();
        };
        return square;
    }

    private static void Anchor(GraphicalUiElement child, HorizontalAlignment x, VerticalAlignment y)
    {
        child.XOrigin = x;
        child.YOrigin = y;
        child.XUnits = x == HorizontalAlignment.Center
            ? Gum.Converters.GeneralUnitType.PixelsFromMiddle
            : Gum.Converters.GeneralUnitType.PixelsFromLarge;
        child.YUnits = y == VerticalAlignment.Center
            ? Gum.Converters.GeneralUnitType.PixelsFromMiddle
            : Gum.Converters.GeneralUnitType.PixelsFromLarge;
    }

    private sealed record Square(Button Button, SpriteRuntime Icon, TextRuntime Badge)
    {
        public ListEntry? Entry { get; set; }
    }
}
