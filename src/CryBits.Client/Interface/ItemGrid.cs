using CryBits.Content.Definitions;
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

namespace CryBits.Client.Interface;

/// <summary>How one item grid draws and measures its cells; a game can change it in its Gum screen.</summary>
/// <param name="CellWidth">The cell width in interface units.</param>
/// <param name="CellHeight">The cell height in interface units.</param>
/// <param name="Gap">The gap between cells in interface units.</param>
/// <param name="CellComponent">The Gum component a cell is built from.</param>
internal sealed record ItemGridStyle(
    int CellWidth = 42,
    int CellHeight = 42,
    int Gap = 4,
    string CellComponent = ItemGridStyle.DefaultComponent)
{
    /// <summary>The cell component the default interface uses for a plain square.</summary>
    public const string DefaultComponent = "Controls/ButtonStandard";

    /// <summary>The plain style, so an old screen file without grid variables keeps working.</summary>
    public static ItemGridStyle Default { get; } = new();
}

/// <summary>What hovering a square shows.</summary>
/// <param name="Text">The tooltip text.</param>
/// <param name="Rarity">The colour of the tooltip title and the cell accent.</param>
/// <param name="Accent">The content-defined rarity colour, or <see langword="null"/> to use the built-in colour.</param>
internal readonly record struct ItemGridTooltip(string Text, ItemRarity Rarity, LookTint? Accent = null);

/// <summary>
/// A reusable item grid: icons, stack counts, rarity, tooltip, selection and drag state.
/// </summary>
/// <remarks>
/// The widget renders the cells the screen's list binding returns. Sizing, the gap and the cell
/// component come from the Gum container, so a game maker can place the grid, size it, and restyle
/// its cells without changing client code. Pointer dragging and the preview are orchestrated by
/// <see cref="GumInterface"/>, which shares one drag across all visible grids.
/// </remarks>
internal sealed class ItemGrid
{
    private readonly GraphicalUiElement _container;
    private readonly string _name;
    private readonly ItemGridStyle _style;
    private readonly Func<GraphicalUiElement> _createCell;
    private readonly Func<AssetId, Texture2D?> _icons;
    private readonly Action _clicked;
    private readonly Action<ItemGridDrop>? _drop;
    private readonly Func<bool>? _waiting;
    private readonly ItemGridModel _model;
    private readonly List<Square> _squares = [];
    private IReadOnlyList<ListEntry> _entries = [];

    public ItemGrid(
        GraphicalUiElement container,
        string name,
        ItemGridStyle style,
        Func<GraphicalUiElement> createCell,
        Func<AssetId, Texture2D?> icons,
        Action clicked,
        Action<ItemGridDrop>? drop,
        Func<bool>? waiting)
    {
        ArgumentNullException.ThrowIfNull(container);
        ArgumentException.ThrowIfNullOrEmpty(name);

        _container = container;
        _name = name;
        _style = style;
        _createCell = createCell;
        _icons = icons;
        _clicked = clicked;
        _drop = drop;
        _waiting = waiting;
        _model = new ItemGridModel(CreateLayout());
    }

    /// <summary>The list name this grid is bound to.</summary>
    public string Name => _name;

    /// <summary>The cell width of this grid's style.</summary>
    public int CellWidth => _style.CellWidth;

    /// <summary>The cell height of this grid's style.</summary>
    public int CellHeight => _style.CellHeight;

    /// <summary>The selection, hover and drag state.</summary>
    public ItemGridModel Model => _model;

    /// <summary>Whether the grid is visible on the current screen.</summary>
    public bool IsVisible => _container.AbsoluteVisible;

    /// <summary>The entries of the last refresh.</summary>
    public IReadOnlyList<ListEntry> Entries => _entries;

    /// <summary>Fills the grid with rows and updates their visuals.</summary>
    /// <param name="entries">The rows to show.</param>
    public void Show(IReadOnlyList<ListEntry> entries)
    {
        _entries = entries;
        ItemGridPlacement.PrepareContainer(_container);
        _model.Layout = CreateLayout();
        _model.Update(entries.Count);
        _model.SetBusy(_waiting?.Invoke() ?? false);

        while (_squares.Count < entries.Count)
        {
            _squares.Add(CreateSquare());
        }

        for (var index = 0; index < _squares.Count; index++)
        {
            UpdateSquare(_squares[index], index, index < entries.Count ? entries[index] : null);
        }
    }

    /// <summary>What the square drawn by an element holds, or <see langword="null"/> when it is no square.</summary>
    /// <param name="visual">The element.</param>
    public string? Describe(GraphicalUiElement visual)
    {
        Square? square = _squares.Find(s => ReferenceEquals(s.Button.Visual, visual));
        if (square is null)
        {
            return null;
        }

        return square.Entry?.Slot is { IsEmpty: false } slot
            ? $"{slot.Tooltip.Split('\n')[0]} {slot.Badge}".Trim()
            : square.Entry?.Slot is null ? square.Entry?.Text ?? string.Empty : "(empty)";
    }

    /// <summary>The tooltip of the square under an element, or <see langword="null"/>.</summary>
    /// <param name="over">The element under the pointer.</param>
    public ItemGridTooltip? TooltipAt(GraphicalUiElement? over)
    {
        for (var at = over; at is not null; at = at.Parent as GraphicalUiElement)
        {
            if (_squares.Find(s => ReferenceEquals(s.Button.Visual, at)) is
                { Entry.Slot.Tooltip: { Length: > 0 } tip, Entry.Slot.Rarity: var rarity, Entry.Slot.Accent: var accent })
            {
                return new ItemGridTooltip(tip, rarity, accent);
            }
        }

        return null;
    }

    /// <summary>Finds the cell under a point in interface coordinates.</summary>
    /// <param name="x">The interface X.</param>
    /// <param name="y">The interface Y.</param>
    /// <param name="index">The cell index, or -1.</param>
    /// <returns><see langword="true"/> when a cell was hit.</returns>
    public bool TryHit(float x, float y, out int index)
    {
        index = IsVisible
            ? _model.HitTest((int)MathF.Floor(x - _container.AbsoluteLeft), (int)MathF.Floor(y - _container.AbsoluteTop))
            : -1;
        return index >= 0;
    }

    /// <summary>The centre of one cell in interface coordinates.</summary>
    /// <param name="index">The cell index.</param>
    /// <param name="x">The centre X.</param>
    /// <param name="y">The centre Y.</param>
    /// <returns><see langword="true"/> when the cell exists.</returns>
    public bool TryCellCenter(int index, out float x, out float y)
    {
        x = 0;
        y = 0;
        if (index < 0 || index >= _entries.Count)
        {
            return false;
        }

        ItemGridCell cell = _model.Layout.Cell(index);
        x = _container.AbsoluteLeft + cell.X + (cell.Width / 2f);
        y = _container.AbsoluteTop + cell.Y + (cell.Height / 2f);
        return true;
    }

    /// <summary>The presentation of one cell, or <see langword="null"/>.</summary>
    /// <param name="index">The cell index.</param>
    public ItemSlot? SlotAt(int index) =>
        index >= 0 && index < _entries.Count ? _entries[index].Slot : null;

    /// <summary>The row of one cell, or <see langword="null"/>.</summary>
    /// <param name="index">The cell index.</param>
    public ListEntry? EntryAt(int index) =>
        index >= 0 && index < _entries.Count ? _entries[index] : null;

    /// <summary>Selects a cell.</summary>
    /// <param name="index">The cell index, or -1 to clear the selection.</param>
    public void Select(int index)
    {
        _model.Select(index);
        RefreshSelection();
    }

    /// <summary>Activates the cell at an index, as a click does.</summary>
    /// <param name="index">The cell index.</param>
    /// <returns><see langword="true"/> when the cell was activated.</returns>
    public bool Activate(int index)
    {
        if (_model.IsBusy || EntryAt(index) is not { } entry)
        {
            return false;
        }

        _clicked();
        entry.Activate();
        return true;
    }

    /// <summary>Moves the selection in a direction for keyboard or gamepad navigation.</summary>
    /// <param name="direction">The direction to move.</param>
    /// <returns><see langword="true"/> when the selection moved.</returns>
    public bool MoveSelection(ItemGridDirection direction)
    {
        if (_model.IsBusy)
        {
            return false;
        }

        bool moved = _model.MoveSelection(direction);
        RefreshSelection();
        return moved;
    }

    /// <summary>Runs the equip action of the cell at an index.</summary>
    /// <param name="index">The cell index.</param>
    /// <returns><see langword="true"/> when the cell had an equip action.</returns>
    public bool Equip(int index)
    {
        if (_model.IsBusy || EntryAt(index) is not { Equip: { } equip })
        {
            return false;
        }

        _clicked();
        equip();
        return true;
    }

    /// <summary>Starts dragging a non-empty cell.</summary>
    /// <param name="index">The cell index.</param>
    /// <returns><see langword="true"/> when a drag started.</returns>
    public bool BeginDrag(int index)
    {
        if (_model.IsBusy || SlotAt(index) is not { IsEmpty: false })
        {
            return false;
        }

        if (!_model.BeginDrag(index))
        {
            return false;
        }

        RefreshSelection();
        return true;
    }

    /// <summary>Ends the active drag.</summary>
    public void EndDrag()
    {
        _model.EndDrag();
        RefreshSelection();
    }

    /// <summary>Cancels the active drag and hover.</summary>
    public void CancelDrag()
    {
        _model.Cancel();
        RefreshSelection();
    }

    /// <summary>Runs the drop binding with this grid as the source.</summary>
    /// <param name="drop">The drop to apply.</param>
    public void Drop(ItemGridDrop drop)
    {
        if (_model.IsBusy)
        {
            return;
        }

        _drop?.Invoke(drop);
        _clicked();
        RefreshSelection();
    }

    private ItemGridLayout CreateLayout()
    {
        int width = _container.WidthUnits == DimensionUnitType.Absolute && _container.Width > 0
            ? (int)_container.Width
            : (int)_container.AbsoluteWidth;
        return new ItemGridLayout(width, _style.CellWidth, _style.CellHeight, _style.Gap);
    }

    private Square CreateSquare()
    {
        GraphicalUiElement visual = _createCell();
        var button = (Button)((InteractiveGue)visual).FormsControlAsObject!;
        button.Text = string.Empty;
        ItemGridPlacement.Place(visual, new ItemGridCell(0, 0, _style.CellWidth, _style.CellHeight));

        int iconSize = IconSize(_style.CellWidth, _style.CellHeight);
        var icon = new SpriteRuntime
        {
            Width = iconSize,
            WidthUnits = DimensionUnitType.Absolute,
            Height = iconSize,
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
        badge.X = -3;
        badge.Y = -2;

        var rarity = new RectangleRuntime
        {
            Width = Math.Max(6, _style.CellWidth - 10),
            WidthUnits = DimensionUnitType.Absolute,
            Height = 2,
            HeightUnits = DimensionUnitType.Absolute,
            X = 5,
            Y = _style.CellHeight - 4,
            XUnits = Gum.Converters.GeneralUnitType.PixelsFromSmall,
            YUnits = Gum.Converters.GeneralUnitType.PixelsFromSmall,
            IsFilled = true,
            Visible = false,
        };
        var selection = new RectangleRuntime
        {
            Width = Math.Max(1, _style.CellWidth - 2),
            WidthUnits = DimensionUnitType.Absolute,
            Height = Math.Max(1, _style.CellHeight - 2),
            HeightUnits = DimensionUnitType.Absolute,
            X = 1,
            Y = 1,
            XUnits = Gum.Converters.GeneralUnitType.PixelsFromSmall,
            YUnits = Gum.Converters.GeneralUnitType.PixelsFromSmall,
            IsFilled = false,
            StrokeWidth = 2,
            StrokeColor = new Color(255, 230, 120, 255),
            Visible = false,
        };

        // Every square has an edge, so empty slots read as slots.
        var frame = new RectangleRuntime
        {
            Width = _style.CellWidth,
            WidthUnits = DimensionUnitType.Absolute,
            Height = _style.CellHeight,
            HeightUnits = DimensionUnitType.Absolute,
            IsFilled = false,
            StrokeWidth = 1,
            StrokeColor = new Color(104, 114, 150, 255),
        };

        visual.Children.Add(frame);
        visual.Children.Add(icon);
        visual.Children.Add(badge);
        visual.Children.Add(rarity);
        visual.Children.Add(selection);
        _container.Children.Add(visual);

        return new Square(button, icon, badge, rarity, selection);
    }

    private void UpdateSquare(Square square, int index, ListEntry? entry)
    {
        square.Entry = entry;
        square.Button.IsVisible = entry is not null;
        square.Button.IsEnabled = !_model.IsBusy;
        if (entry is null)
        {
            return;
        }

        ItemGridCell cell = _model.Layout.Cell(index);
        ItemGridPlacement.Place(square.Button.Visual, cell);

        ItemSlot slot = entry.Slot ?? new ItemSlot(null, IsEmpty: true);
        Texture2D? icon = slot.Icon is { } id ? _icons(id) : null;
        square.Icon.Texture = icon;
        square.Icon.Visible = icon is not null && !slot.IsEmpty;
        square.Badge.Text = slot.Badge;
        square.Badge.Visible = slot.Badge.Length > 0;
        square.Rarity.Visible = slot.Accent is not null || slot.Rarity != ItemRarity.Common;
        if (square.Rarity.Visible)
        {
            square.Rarity.FillColor = AccentColor(slot);
        }

        square.Selection.Visible = _model.SelectedIndex == index;
    }

    /// <summary>The icon side: a whole multiple of the 16 pixel art, so pictures stay sharp.</summary>
    /// <param name="cellWidth">The cell width.</param>
    /// <param name="cellHeight">The cell height.</param>
    internal static int IconSize(int cellWidth, int cellHeight) =>
        Math.Max(16, (Math.Min(cellWidth, cellHeight) - 4) / 16 * 16);

    private void RefreshSelection()
    {
        for (var index = 0; index < _squares.Count; index++)
        {
            _squares[index].Selection.Visible = index < _entries.Count && _model.SelectedIndex == index;
        }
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

    /// <summary>The colour of a slot's accent, preferring the content-defined rarity colour.</summary>
    /// <param name="slot">The slot.</param>
    internal static Color AccentColor(ItemSlot slot) =>
        slot.Accent is { } tint
            ? new Color(tint.R, tint.G, tint.B, tint.A)
            : RarityColor(slot.Rarity);

    /// <summary>The colour of a rarity, shared by the tooltip title and the cell accent.</summary>
    /// <param name="rarity">The rarity.</param>
    internal static Color RarityColor(ItemRarity rarity) => rarity switch
    {
        ItemRarity.Uncommon => new Color(102, 153, 255, 255),
        ItemRarity.Rare => new Color(153, 0, 204, 255),
        ItemRarity.Epic => new Color(255, 255, 77, 255),
        ItemRarity.Legendary => new Color(255, 140, 0, 255),
        _ => new Color(204, 255, 153, 255),
    };

    private sealed record Square(
        Button Button,
        SpriteRuntime Icon,
        TextRuntime Badge,
        RectangleRuntime Rarity,
        RectangleRuntime Selection)
    {
        public ListEntry? Entry { get; set; }
    }
}
