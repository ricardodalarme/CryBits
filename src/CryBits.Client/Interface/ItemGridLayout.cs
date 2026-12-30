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
