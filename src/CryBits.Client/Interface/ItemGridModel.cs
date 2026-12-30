namespace CryBits.Client.Interface;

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
