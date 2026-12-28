namespace CryBits.Client.Interface;

/// <summary>A direction a player can move the selected cell of an item grid.</summary>
public enum ItemGridDirection : byte
{
    /// <summary>Move one row up.</summary>
    Up,

    /// <summary>Move one row down.</summary>
    Down,

    /// <summary>Move one cell left, wrapping to the previous row at the start of a row.</summary>
    Left,

    /// <summary>Move one cell right, wrapping to the next row at the end of a row.</summary>
    Right,
}

/// <summary>The position and size of one cell in interface units.</summary>
/// <param name="X">The left edge relative to the grid container.</param>
/// <param name="Y">The top edge relative to the grid container.</param>
/// <param name="Width">The cell width.</param>
/// <param name="Height">The cell height.</param>
public readonly record struct ItemGridCell(int X, int Y, int Width, int Height);

/// <summary>
/// The geometry of an item grid: how many columns fit in a width, where each cell is, which cell is
/// under a point, and where directional navigation lands.
/// </summary>
/// <remarks>
/// This is pure layout logic with no Gum or MonoGame types, so a game can compute the same geometry
/// that the widget draws, and tests can pin boundaries without a window.
/// </remarks>
public sealed class ItemGridLayout
{
    /// <summary>Creates a grid layout for a container width.</summary>
    /// <param name="width">The container width in interface units; zero or less keeps one column.</param>
    /// <param name="cellWidth">The width of one cell; must be positive.</param>
    /// <param name="cellHeight">The height of one cell; must be positive.</param>
    /// <param name="gap">The space between cells; must not be negative.</param>
    /// <exception cref="ArgumentOutOfRangeException">A cell size is not positive, or the gap is negative.</exception>
    public ItemGridLayout(int width, int cellWidth, int cellHeight, int gap = 4)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cellWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cellHeight);
        ArgumentOutOfRangeException.ThrowIfNegative(gap);

        Width = Math.Max(0, width);
        CellWidth = cellWidth;
        CellHeight = cellHeight;
        Gap = gap;
    }

    /// <summary>The container width the columns are computed from.</summary>
    public int Width { get; }

    /// <summary>The width of one cell.</summary>
    public int CellWidth { get; }

    /// <summary>The height of one cell.</summary>
    public int CellHeight { get; }

    /// <summary>The space between adjacent cells.</summary>
    public int Gap { get; }

    /// <summary>How many cells fit in one row, at least one.</summary>
    public int Columns => Width > 0 ? Math.Max(1, (Width + Gap) / (CellWidth + Gap)) : 1;

    /// <summary>The number of rows needed for <paramref name="count"/> cells.</summary>
    /// <param name="count">The number of cells; zero or less needs no rows.</param>
    /// <returns>The row count.</returns>
    public int Rows(int count) => count <= 0 ? 0 : ((count - 1) / Columns) + 1;

    /// <summary>Gets the bounds of one cell relative to the container.</summary>
    /// <param name="index">The zero-based cell index.</param>
    /// <returns>The cell bounds.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is negative.</exception>
    public ItemGridCell Cell(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        var columns = Columns;
        return new ItemGridCell(
            index % columns * (CellWidth + Gap),
            index / columns * (CellHeight + Gap),
            CellWidth,
            CellHeight
        );
    }

    /// <summary>Finds the cell under a point relative to the container.</summary>
    /// <param name="x">The point X relative to the container.</param>
    /// <param name="y">The point Y relative to the container.</param>
    /// <param name="count">The number of cells that exist.</param>
    /// <returns>The cell index, or -1 for the gap, a negative point, or a position past the last cell.</returns>
    public int HitTest(int x, int y, int count)
    {
        if (count <= 0 || x < 0 || y < 0)
        {
            return -1;
        }

        var pitchX = CellWidth + Gap;
        var pitchY = CellHeight + Gap;
        if (x % pitchX >= CellWidth || y % pitchY >= CellHeight)
        {
            return -1;
        }

        var columns = Columns;
        var column = x / pitchX;
        if (column >= columns)
        {
            return -1;
        }

        var row = y / pitchY;
        var index = (row * columns) + column;
        return index < count ? index : -1;
    }

    /// <summary>Moves a selected index in a direction, wrapping across rows left and right.</summary>
    /// <param name="index">The current index, or -1 when nothing is selected.</param>
    /// <param name="count">The number of cells that exist.</param>
    /// <param name="direction">The direction to move.</param>
    /// <returns>The next index, or -1 when there are no cells.</returns>
    public int Navigate(int index, int count, ItemGridDirection direction)
    {
        if (count <= 0)
        {
            return -1;
        }

        if (index < 0 || index >= count)
        {
            return 0;
        }

        var columns = Columns;
        var rows = Rows(count);
        var row = index / columns;
        var column = index % columns;

        switch (direction)
        {
            case ItemGridDirection.Up:
                if (row > 0)
                {
                    row--;
                }

                break;

            case ItemGridDirection.Down:
                if (row + 1 < rows)
                {
                    row++;
                    var lastRowColumns = count - (row * columns);
                    column = Math.Min(column, lastRowColumns - 1);
                }

                break;

            case ItemGridDirection.Left:
                if (column > 0)
                {
                    column--;
                }
                else if (row > 0)
                {
                    row--;
                    column = columns - 1;
                }

                break;

            case ItemGridDirection.Right:
                if (index + 1 < count)
                {
                    if (column + 1 < columns)
                    {
                        column++;
                    }
                    else
                    {
                        row++;
                        column = 0;
                    }
                }

                break;
        }

        return Math.Clamp((row * columns) + column, 0, count - 1);
    }
}

/// <summary>
/// The selection, hover and drag state of one item grid widget.
/// </summary>
/// <remarks>
/// The model owns no Gum visuals. The widget mirrors this state into visuals and asks the model to
/// hit-test, navigate and begin or end a drag, so the same navigation and boundaries are testable
/// without a graphics device.
/// </remarks>
public sealed class ItemGridModel
{
    /// <summary>Creates a model over a layout.</summary>
    /// <param name="layout">The grid geometry.</param>
    /// <exception cref="ArgumentNullException"><paramref name="layout"/> is <see langword="null"/>.</exception>
    public ItemGridModel(ItemGridLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        Layout = layout;
    }

    /// <summary>The current grid geometry.</summary>
    public ItemGridLayout Layout { get; set; }

    /// <summary>The number of cells that exist, including empty slots a player can drop into.</summary>
    public int Count { get; private set; }

    /// <summary>The selected cell, or -1 when none is selected.</summary>
    public int SelectedIndex { get; private set; } = -1;

    /// <summary>The cell under the pointer or keyboard cursor, or -1 when none.</summary>
    public int HoveredIndex { get; private set; } = -1;

    /// <summary>The cell a drag started from, or -1 when no drag is active.</summary>
    public int DragIndex { get; private set; } = -1;

    /// <summary>Whether the grid ignores input while the server answers a request.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Whether the selection points at an existing cell.</summary>
    public bool HasSelection => SelectedIndex >= 0 && SelectedIndex < Count;

    /// <summary>Whether a drag is active.</summary>
    public bool IsDragging => DragIndex >= 0;

    /// <summary>Updates the number of cells, clamping the selection, hover and drag indices.</summary>
    /// <param name="count">The number of cells; negative values are treated as zero.</param>
    public void Update(int count)
    {
        Count = Math.Max(0, count);
        SelectedIndex = ClampIndex(SelectedIndex);
        HoveredIndex = ClampIndex(HoveredIndex);
        DragIndex = ClampIndex(DragIndex);
    }

    /// <summary>Finds the cell under a point relative to the grid container.</summary>
    /// <param name="x">The point X relative to the container.</param>
    /// <param name="y">The point Y relative to the container.</param>
    /// <returns>The cell index, or -1 when no cell is under the point.</returns>
    public int HitTest(int x, int y) => Layout.HitTest(x, y, Count);

    /// <summary>Selects a cell when it exists.</summary>
    /// <param name="index">The cell index, or a negative value to clear the selection.</param>
    /// <returns><see langword="true"/> when the selection changed.</returns>
    public bool Select(int index)
    {
        var next = index < 0 ? -1 : ClampIndex(index);
        if (next == SelectedIndex)
        {
            return false;
        }

        SelectedIndex = next;
        return true;
    }

    /// <summary>Moves the selection one step in a direction, selecting the first cell when none is selected.</summary>
    /// <param name="direction">The direction to move.</param>
    /// <returns><see langword="true"/> when the selection moved.</returns>
    public bool MoveSelection(ItemGridDirection direction)
    {
        if (Count <= 0)
        {
            return false;
        }

        if (SelectedIndex < 0 || SelectedIndex >= Count)
        {
            return Select(0);
        }

        var next = Layout.Navigate(SelectedIndex, Count, direction);
        if (next < 0 || next == SelectedIndex)
        {
            return false;
        }

        SelectedIndex = next;
        return true;
    }

    /// <summary>Sets the hovered cell.</summary>
    /// <param name="index">The cell index, or a negative value to clear the hover.</param>
    public void Hover(int index)
    {
        HoveredIndex = index < 0 ? -1 : ClampIndex(index);
    }

    /// <summary>Starts dragging the cell at an index.</summary>
    /// <param name="index">The cell index.</param>
    /// <returns><see langword="true"/> when a drag started.</returns>
    public bool BeginDrag(int index)
    {
        if (IsBusy || index < 0 || index >= Count)
        {
            return false;
        }

        DragIndex = index;
        SelectedIndex = index;
        return true;
    }

    /// <summary>Ends the active drag, if any.</summary>
    public void EndDrag() => DragIndex = -1;

    /// <summary>Ends the active drag and clears the hover.</summary>
    public void Cancel()
    {
        DragIndex = -1;
        HoveredIndex = -1;
    }

    /// <summary>Sets whether the grid is waiting for the server; becoming busy ends a drag.</summary>
    /// <param name="busy">Whether input is blocked.</param>
    public void SetBusy(bool busy)
    {
        IsBusy = busy;
        if (busy)
        {
            DragIndex = -1;
        }
    }

    private int ClampIndex(int index) => Count <= 0 || index < 0 ? -1 : Math.Clamp(index, 0, Count - 1);
}
