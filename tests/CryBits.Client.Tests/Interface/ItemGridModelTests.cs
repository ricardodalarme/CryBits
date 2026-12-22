using CryBits.Client.Interface;

namespace CryBits.Client.Tests.Interface;

public sealed class ItemGridModelTests
{
    private static ItemGridLayout Layout(int width = 276, int cell = 42, int gap = 4) =>
        new(width, cell, cell, gap);

    [Fact]
    public void Six_six_four_cells_fit_in_the_inventory_width()
    {
        ItemGridLayout layout = Layout();

        Assert.Equal(6, layout.Columns);
        Assert.Equal(5, layout.Rows(30));
        Assert.Equal(new ItemGridCell(0, 0, 42, 42), layout.Cell(0));
        Assert.Equal(new ItemGridCell(230, 0, 42, 42), layout.Cell(5));
        Assert.Equal(new ItemGridCell(0, 46, 42, 42), layout.Cell(6));
        Assert.Equal(new ItemGridCell(230, 184, 42, 42), layout.Cell(29));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(41, 41, 0)]
    [InlineData(46, 0, 1)]
    [InlineData(230, 184, 29)]
    [InlineData(45, 0, -1)]
    [InlineData(0, 45, -1)]
    [InlineData(-1, 0, -1)]
    [InlineData(0, -1, -1)]
    [InlineData(276, 0, -1)]
    [InlineData(0, 230, -1)]
    public void Hit_testing_respects_cells_gaps_and_bounds(int x, int y, int expected)
    {
        ItemGridLayout layout = Layout();

        Assert.Equal(expected, layout.HitTest(x, y, 30));
    }

    [Fact]
    public void Hit_testing_ignores_cells_past_the_count()
    {
        ItemGridLayout layout = Layout();

        Assert.Equal(-1, layout.HitTest(0, 0, 0));
        Assert.Equal(5, layout.HitTest(230, 0, 6));
        Assert.Equal(-1, layout.HitTest(0, 46, 6));
    }

    [Fact]
    public void A_narrow_container_keeps_one_column_and_zero_width_still_hits_one_column()
    {
        ItemGridLayout narrow = Layout(width: 10);
        ItemGridLayout zero = Layout(width: 0);

        Assert.Equal(1, narrow.Columns);
        Assert.Equal(new ItemGridCell(0, 46, 42, 42), narrow.Cell(1));
        Assert.Equal(1, zero.Columns);
        Assert.Equal(0, zero.HitTest(0, 0, 1));
    }

    [Fact]
    public void Navigation_wraps_left_and_right_across_rows_and_clamps_up_and_down()
    {
        ItemGridLayout layout = Layout();

        Assert.Equal(1, layout.Navigate(0, 30, ItemGridDirection.Right));
        Assert.Equal(6, layout.Navigate(5, 30, ItemGridDirection.Right));
        Assert.Equal(5, layout.Navigate(6, 30, ItemGridDirection.Left));
        Assert.Equal(0, layout.Navigate(1, 30, ItemGridDirection.Left));
        Assert.Equal(12, layout.Navigate(6, 30, ItemGridDirection.Down));
        Assert.Equal(0, layout.Navigate(6, 30, ItemGridDirection.Up));
        Assert.Equal(29, layout.Navigate(23, 30, ItemGridDirection.Down));
        Assert.Equal(29, layout.Navigate(29, 30, ItemGridDirection.Right));
    }

    [Fact]
    public void Navigation_on_a_partial_last_row_stays_on_an_existing_cell()
    {
        ItemGridLayout layout = Layout();

        Assert.Equal(7, layout.Navigate(5, 8, ItemGridDirection.Down));
        Assert.Equal(7, layout.Navigate(7, 8, ItemGridDirection.Down));
        Assert.Equal(7, layout.Navigate(7, 8, ItemGridDirection.Right));
        Assert.Equal(1, layout.Navigate(7, 8, ItemGridDirection.Up));
        Assert.Equal(2, layout.Rows(8));
    }

    [Fact]
    public void Navigation_without_cells_stays_empty_and_a_fresh_model_selects_zero()
    {
        ItemGridLayout layout = Layout();
        var empty = new ItemGridModel(layout);
        var model = new ItemGridModel(layout);
        model.Update(4);

        Assert.Equal(-1, layout.Navigate(-1, 0, ItemGridDirection.Right));
        Assert.False(empty.MoveSelection(ItemGridDirection.Right));
        Assert.Equal(-1, empty.SelectedIndex);
        Assert.True(model.MoveSelection(ItemGridDirection.Right));
        Assert.Equal(0, model.SelectedIndex);
        Assert.True(model.MoveSelection(ItemGridDirection.Right));
        Assert.Equal(1, model.SelectedIndex);
    }

    [Fact]
    public void Dpad_style_navigation_walks_cells_and_stops_at_edges()
    {
        var model = new ItemGridModel(Layout());
        model.Update(8);

        Assert.True(model.MoveSelection(ItemGridDirection.Right));
        Assert.Equal(0, model.SelectedIndex);
        Assert.True(model.MoveSelection(ItemGridDirection.Right));
        Assert.Equal(1, model.SelectedIndex);
        Assert.True(model.MoveSelection(ItemGridDirection.Down));
        Assert.Equal(7, model.SelectedIndex);
        Assert.False(model.MoveSelection(ItemGridDirection.Right));
        Assert.True(model.MoveSelection(ItemGridDirection.Left));
        Assert.Equal(6, model.SelectedIndex);
        Assert.True(model.MoveSelection(ItemGridDirection.Up));
        Assert.Equal(0, model.SelectedIndex);
        Assert.True(model.MoveSelection(ItemGridDirection.Down));
        Assert.Equal(6, model.SelectedIndex);
    }

    [Fact]
    public void A_drag_selects_its_source_and_a_busy_grid_refuses_and_ends_drags()
    {
        var model = new ItemGridModel(Layout());
        model.Update(12);

        Assert.False(model.BeginDrag(-1));
        Assert.False(model.BeginDrag(12));
        Assert.True(model.BeginDrag(3));
        Assert.True(model.IsDragging);
        Assert.Equal(3, model.SelectedIndex);
        Assert.Equal(3, model.DragIndex);

        model.SetBusy(true);
        Assert.True(model.IsBusy);
        Assert.False(model.IsDragging);
        Assert.False(model.BeginDrag(4));
        model.SetBusy(false);
        Assert.True(model.BeginDrag(4));

        model.Cancel();
        Assert.False(model.IsDragging);
        Assert.Equal(4, model.SelectedIndex);
    }

    [Fact]
    public void Updating_the_count_clamps_the_selection_and_hover()
    {
        var model = new ItemGridModel(Layout());
        model.Update(10);
        model.Select(9);
        model.Hover(8);

        model.Update(3);

        Assert.Equal(2, model.SelectedIndex);
        Assert.Equal(2, model.HoveredIndex);
        model.Update(0);
        Assert.Equal(-1, model.SelectedIndex);
        Assert.Equal(0, model.Count);
    }
}
