using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Session;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Maps;

namespace CryBits.Editor.Tests;

/// <summary>What a game maker does in the Layers pane, and what undo gives back.</summary>
public sealed class MapLayerEditingTests
{
    private static readonly TilePosition Tile = new(2, 2);

    [Fact]
    public void The_list_shows_fringe_then_characters_then_ground()
    {
        using var session = Session();
        using var module = new MapEditorViewModel(session);

        Assert.Equal(["Fringe", "Characters", "Ground"], Names(module));
        Assert.Equal("Ground", Active(module));
        Assert.False(module.Layers.DeleteCommand.CanExecute(null));
        Assert.False(Row(module, "Ground").CanSwitchKind);
    }

    [Fact]
    public void Add_rename_move_and_switch_are_each_one_undo_step()
    {
        using var session = Session();
        using var module = new MapEditorViewModel(session);

        Assert.True(module.Layers.Add(MapLayerKind.Ground, "Paths"));
        Assert.Equal(["Fringe", "Characters", "Paths", "Ground"], Names(module));
        Assert.Equal("Paths", Active(module));

        Assert.True(module.Layers.Move(up: false));
        Assert.Equal(["Fringe", "Characters", "Ground", "Paths"], Names(module));
        Assert.False(module.Layers.MoveDownCommand.CanExecute(null));

        Edit(module, "Paths", "Roads", MapLayerKind.Fringe);
        Assert.Equal(["Fringe", "Roads", "Characters", "Ground"], Names(module));

        session.Undo();
        Assert.Equal(["Fringe", "Characters", "Ground", "Paths"], Names(module));
        session.Undo();
        session.Undo();
        Assert.Equal(["Fringe", "Characters", "Ground"], Names(module));
        Assert.Equal("Ground", Active(module));
    }

    [Fact]
    public void A_taken_name_is_refused_and_the_row_stays_open()
    {
        using var session = Session();
        using var module = new MapEditorViewModel(session);
        var row = Row(module, "Ground");
        module.Layers.Edit(row);
        row.DraftName = "fringe";

        Assert.False(module.Layers.Save(row));

        Assert.True(row.IsEditing);
        Assert.Equal("fringe", row.DraftName);
        Assert.Equal(["Fringe", "Characters", "Ground"], Names(module));
    }

    [Fact]
    public void Only_one_row_is_edited_and_cancelling_saves_nothing()
    {
        using var session = Session();
        using var module = new MapEditorViewModel(session);
        var ground = Row(module, "Ground");
        var fringe = Row(module, "Fringe");
        module.Layers.Edit(ground);
        ground.DraftName = "Floor";

        module.Layers.Edit(fringe);
        fringe.DraftName = "Roof";
        module.Layers.CancelEdit();

        Assert.False(ground.IsEditing);
        Assert.False(fringe.IsEditing);
        Assert.Equal(["Fringe", "Characters", "Ground"], Names(module));
    }

    [Fact]
    public void Deleting_a_layer_takes_its_tiles_and_one_undo_brings_both_back()
    {
        using var session = Session();
        using var module = new MapEditorViewModel(session);
        module.Brush.SelectedIndex = 1;
        Assert.True(module.Layers.Add(MapLayerKind.Ground, "Paths"));
        var paths = module.ActiveLayer;
        Assert.True(module.Tiles.Paint(Tile, continueStroke: false));
        Assert.NotEqual(new MapTile(), Cell(session, paths));

        Assert.True(module.Layers.Delete());

        Assert.Equal(["Fringe", "Characters", "Ground"], Names(module));
        Assert.Equal("Ground", Active(module));
        Assert.Equal(new MapTile(), Cell(session, paths));

        session.Undo();

        Assert.Equal(["Fringe", "Characters", "Paths", "Ground"], Names(module));
        Assert.NotEqual(new MapTile(), Cell(session, paths));
    }

    [Fact]
    public void A_hidden_layer_is_not_drawn()
    {
        using var session = Session();
        using var module = new MapEditorViewModel(session);
        var ground = module.Layers.Rows.OfType<MapLayerRow>().Single(static row => row.Name == "Ground");

        ground.IsShown = false;

        Assert.False(module.Layers.IsShown(ground.Id));
    }

    [Fact]
    public void Deleting_selects_the_layer_below()
    {
        using var session = Session();
        using var module = new MapEditorViewModel(session);
        module.Layers.Add(MapLayerKind.Ground, "Paths");
        module.Layers.Add(MapLayerKind.Ground, "Flowers");
        module.Layers.Add(MapLayerKind.Ground, "Rocks");
        module.Layers.Selected = Row(module, "Flowers");

        Assert.True(module.Layers.Delete());

        Assert.Equal("Paths", Active(module));
    }

    [Fact]
    public void A_new_layer_that_reuses_the_id_of_a_deleted_hidden_one_is_shown()
    {
        using var session = Session();
        using var module = new MapEditorViewModel(session);
        module.Layers.Add(MapLayerKind.Ground, "Paths");
        var hidden = module.ActiveLayer;
        Row(module, "Paths").IsShown = false;
        Assert.True(module.Layers.Delete());

        module.Layers.Add(MapLayerKind.Ground, "Roads");

        Assert.Equal(hidden, module.ActiveLayer);
        Assert.True(module.Layers.IsShown(hidden));
        Assert.True(Row(module, "Roads").IsShown);
    }

    private static void Edit(MapEditorViewModel module, string layer, string name, MapLayerKind kind)
    {
        var row = Row(module, layer);
        module.Layers.Edit(row);
        (row.DraftName, row.DraftKindIndex) = (name, (int)kind);
        Assert.True(module.Layers.Save(row), module.Status);
    }

    private static MapLayerRow Row(MapEditorViewModel module, string name) =>
        module.Layers.Rows.OfType<MapLayerRow>().Single(row => row.Name == name);

    private static ProjectSession Session() => new(MapTestData.PaintableBase(), new FakeContentStore());

    private static IEnumerable<string> Names(MapEditorViewModel module) =>
        module.Layers.Rows.Select(static row => row is MapLayerRow layer ? layer.Name : row.ToString()!);

    private static string Active(MapEditorViewModel module) => ((MapLayerRow)module.Layers.Selected!).Name;

    private static MapTile Cell(ProjectSession session, MapLayerId layer)
    {
        Assert.True(session.TryGetDraftSnapshot(out var snapshot));
        var map = snapshot.Maps.Get(EditorTestData.MapId);
        Assert.True(map.TryGetChunk(MapTestData.FirstChunk, out var chunk));
        return chunk.Layer(layer).IsEmpty ? new MapTile() : chunk.Layer(layer)[TileGeometry.LocalIndex(Tile)];
    }
}
