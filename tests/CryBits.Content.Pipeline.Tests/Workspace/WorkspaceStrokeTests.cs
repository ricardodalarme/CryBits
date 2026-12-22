using CryBits.Content.Tests;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Tests.Workspace;

/// <summary>Verifies explicit stroke coalescing across three or more tiles.</summary>
public sealed class WorkspaceStrokeTests
{
    /// <summary>A five-tile stroke is one undo entry.</summary>
    [Fact]
    public void Five_tile_stroke_is_one_undo_entry()
    {
        var workspace = WorkspaceTestData.Open();

        workspace.Apply(Tile(0));
        for (var index = 1; index < 5; index++)
        {
            workspace.Apply(Tile(index), coalesceWithPrevious: true);
        }

        Assert.True(workspace.HasChanges);
        workspace.Undo();

        Assert.False(workspace.HasChanges);
        Assert.False(workspace.CanUndo);
    }

    /// <summary>A stroke that returns every tile to its base value leaves no dirty state.</summary>
    [Fact]
    public void Stroke_returning_to_base_leaves_no_dirty_state()
    {
        var workspace = WorkspaceTestData.Open();
        var coord = new ChunkCoord(1, 0);

        workspace.Apply(Tile(0, coord));
        workspace.Apply(Tile(1, coord), coalesceWithPrevious: true);
        workspace.Apply(Tile(0, coord, Value: default(MapTile)), coalesceWithPrevious: true);

        Assert.True(workspace.HasChanges);

        workspace.Apply(Tile(1, coord, Value: default(MapTile)), coalesceWithPrevious: true);

        Assert.False(workspace.HasChanges);
        Assert.False(workspace.CanUndo);
    }

    /// <summary>Coalescing never restores a redo branch.</summary>
    [Fact]
    public void Coalescing_does_not_restore_redo()
    {
        var workspace = WorkspaceTestData.Open();

        workspace.Apply(new SetRuleEdit(WorkspaceTestData.Rules(1500)));
        workspace.Undo();
        Assert.True(workspace.CanRedo);

        workspace.Apply(Tile(0));
        workspace.Apply(Tile(1), coalesceWithPrevious: true);

        Assert.False(workspace.CanRedo);
        Assert.True(workspace.CanUndo);
    }

    /// <summary>Strokes on different chunks, layers, or non-adjacent indices stay separate.</summary>
    [Fact]
    public void Non_adjacent_chunk_and_layer_strokes_do_not_coalesce()
    {
        var workspace = WorkspaceTestData.Open();
        var first = WorkspaceTestData.ChunkCoord;
        var second = new ChunkCoord(1, 0);

        workspace.Apply(Tile(0, first));
        workspace.Apply(Tile(1, first), coalesceWithPrevious: true);
        workspace.Apply(Tile(0, second), coalesceWithPrevious: true);

        workspace.Undo();
        Assert.True(workspace.HasChanges);
        workspace.Undo();
        Assert.False(workspace.HasChanges);

        workspace = WorkspaceTestData.Open();
        workspace.Apply(Tile(0, first, MapTileLayer.Ground));
        workspace.Apply(Tile(1, first, MapTileLayer.Fringe), coalesceWithPrevious: true);

        workspace.Undo();
        Assert.True(workspace.HasChanges);
        workspace.Undo();
        Assert.False(workspace.HasChanges);

        workspace = WorkspaceTestData.Open();
        workspace.Apply(Tile(0, first));
        workspace.Apply(Tile(10, first), coalesceWithPrevious: true);

        workspace.Undo();
        Assert.True(workspace.HasChanges);
        workspace.Undo();
        Assert.False(workspace.HasChanges);
    }

    private static SetTileEdit Tile(
        int localIndex,
        ChunkCoord? coord = null,
        MapTileLayer layer = MapTileLayer.Ground,
        MapTile? Value = null) =>
        new(
            WorkspaceTestData.FirstMapId,
            coord ?? WorkspaceTestData.ChunkCoord,
            layer,
            localIndex,
            Value ?? WorkspaceTestData.Tile((byte)(localIndex + 1)));
}
