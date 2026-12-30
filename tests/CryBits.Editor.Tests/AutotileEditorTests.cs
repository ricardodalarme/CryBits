using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Panels.Tilesets;
using CryBits.Editor.Rendering;

namespace CryBits.Editor.Tests;

/// <summary>Creating, filling, renaming and removing autotiles.</summary>
public sealed class AutotileEditorTests
{
    [Fact]
    public void An_autotile_is_added_filled_renamed_and_deleted_with_undo()
    {
        var store = new FakeContentStore { BaseSnapshot = EditorTestData.DefinitionBase() };
        using var session = new ProjectSession(store.BaseSnapshot, store);
        using var module = new TilesetEditorViewModel(EditorAssetImageSource.Empty);
        module.AttachSession(session);
        module.Grid.TileWidth = 32;
        module.Grid.TileHeight = 32;
        module.Grid.GenerateGrid();
        module.Grid.ApplyGrid();
        TilesetDefinition Tileset() =>
            session.TryGetDraftSnapshot(out var draft)
                ? draft.Definitions.Tilesets.Get(EditorTestData.TilesetId)
                : throw new InvalidOperationException();

        module.Autotile.NewLayout = 1;
        module.Autotile.AddCommand.Execute(null);

        var added = Assert.Single(Tileset().Autotiles);
        Assert.Equal((AutotileLayout.Blob47, 47), (added.Layout, added.Tiles.Length));
        Assert.Equal(47, module.Autotile.Slots.Count);
        module.Autotile.Assign(5);
        module.Autotile.Assign(6);
        Assert.Equal([5, 6], Tileset().Autotiles[0].Tiles.Take(2));
        Assert.Equal(2, module.Autotile.SelectedSlot);
        module.Autotile.Name = "Water";
        module.Autotile.RenameCommand.Execute(null);
        Assert.Equal("Water", Tileset().Autotiles[0].Name);
        module.Autotile.DeleteCommand.Execute(null);
        Assert.Empty(Tileset().Autotiles);
        session.Undo();
        Assert.Equal("Water", Assert.Single(Tileset().Autotiles).Name);
        Assert.Empty(module.EditorDiagnostics);

        module.ToggleBlocked(3);
        Assert.True(Tileset().Tiles.Single(static tile => tile.Index == 3).Blocked);
        session.Undo();
        Assert.False(Tileset().Tiles.Single(static tile => tile.Index == 3).Blocked);
    }
}
