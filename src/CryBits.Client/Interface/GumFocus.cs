using Gum;

namespace CryBits.Client.Interface;

/// <summary>Which item grid has the keyboard focus, and what the keys and gamepad do in it.</summary>
internal sealed class GumFocus(GumInterface view)
{
    internal ItemGrid? ActiveGrid { get; private set; }

    /// <summary>The selected cell of the active grid, or -1 when nothing is selected.</summary>
    internal int SelectedCell => ActiveGrid is { Model.HasSelection: true } grid ? grid.Model.SelectedIndex : -1;

    /// <summary>The list name of the active grid, or empty when none is active.</summary>
    internal string ActiveGridName => ActiveGrid?.Name ?? string.Empty;

    internal void Reset() => ActiveGrid = null;

    internal bool NextGrid()
    {
        var visible = VisibleGrids();
        if (visible.Count == 0)
        {
            return false;
        }

        var current = ActiveGrid is null ? -1 : visible.IndexOf(ActiveGrid);
        SetActiveGrid(visible[(current + 1) % visible.Count]);
        if (ActiveGrid is { Model.HasSelection: false } active)
        {
            active.Select(0);
        }

        return true;
    }

    internal bool NavigateGrid(ItemGridDirection direction)
    {
        if (EnsureActiveGrid() is not { } grid)
        {
            return false;
        }

        var moved = grid.MoveSelection(direction);
        if (moved)
        {
            view.DragDrop.PlaceKeyboardPreview();
        }

        return moved;
    }

    internal bool ActivateSelected()
    {
        if (EnsureActiveGrid() is not { Model: { HasSelection: true } model } grid)
        {
            return false;
        }

        grid.Activate(model.SelectedIndex);
        return true;
    }

    internal bool EquipSelected()
    {
        if (EnsureActiveGrid() is { Model: { HasSelection: true } model } grid)
        {
            return grid.Equip(model.SelectedIndex);
        }

        // With no square chosen by keys, the one under the pointer.
        var cursor = GumService.Default.Cursor;
        return view.Binder.GridAt(
                cursor.XRespectingGumZoomAndBounds(),
                cursor.YRespectingGumZoomAndBounds(),
                out var under,
                out var hit
            ) && under!.Equip(hit);
    }

    /// <summary>The square of a list under the pointer, or else the one chosen by keys, or -1.</summary>
    /// <param name="list">The list name of the grid.</param>
    public int ChosenCell(string list)
    {
        var cursor = GumService.Default.Cursor;
        if (
            view.Binder.GridAt(
                cursor.XRespectingGumZoomAndBounds(),
                cursor.YRespectingGumZoomAndBounds(),
                out var under,
                out var hit
            )
            && under!.Name == list
        )
        {
            return hit;
        }

        return ActiveGridName == list ? SelectedCell : -1;
    }

    internal ItemGrid? EnsureActiveGrid()
    {
        if (ActiveGrid is { IsVisible: true } active)
        {
            return active;
        }

        SetActiveGrid(VisibleGrids().FirstOrDefault());
        return ActiveGrid;
    }

    internal void SetActiveGrid(ItemGrid? grid)
    {
        if (ReferenceEquals(ActiveGrid, grid))
        {
            return;
        }

        ActiveGrid = grid;
        foreach (var other in view.Binder.Grids)
        {
            if (!ReferenceEquals(other, grid))
            {
                other.Select(-1);
            }
        }
    }

    private List<ItemGrid> VisibleGrids() =>
        [.. view.Binder.Grids.Where(grid => grid.IsVisible && grid.Entries.Any(entry => entry.Slot is not null))];
}
