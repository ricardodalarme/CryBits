using CryBits.Content.Pipeline.Session;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Math;
using CryBits.Content.Pipeline.Folders;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Tilesets;
using CryBits.Editor.Rendering;
using CryBits.Editor.Services;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Map;
using Xunit;

namespace CryBits.Editor.Tests;

/// <summary>The starter game ships a water autotile that paints and saves cleanly in the editor.</summary>
public sealed class StarterGameAutotileTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public void Starter_game_water_tileset_carries_a_sixteen_tile_autotile()
    {
        var folder = EditorProjects.Open(_game);

        var water = folder.Snapshot.Definitions.Tilesets.Items.Single(
            static tileset => tileset.Name.Value == "tileset.water.name");
        var autotile = Assert.Single(water.Autotiles);
        Assert.Equal("water", autotile.Name);
        Assert.Equal(AutotileLayout.Sixteen, autotile.Layout);
        Assert.Equal(16, autotile.Tiles.Length);
        Assert.True(water.Tiles.Any(static tile => tile.SourceX == 48 && tile.SourceY == 48));
    }

    [Fact]
    public void Painting_water_in_the_starter_game_resolves_edges_and_saves()
    {
        var folder = EditorProjects.Open(_game);
        var store = new FakeContentStore();
        using var session = new ProjectSession(folder.Snapshot, store);
        using var module = new MapEditorViewModel();
        module.AttachSession(session);
        module.Explorer.SelectedIndex = module.Explorer.Choices.ToList().IndexOf("Clearing village");
        Assert.True(module.Explorer.SelectedIndex >= 0);

        var waterIndex = -1;
        for (var i = 0; i < module.Brush.Entries.Count; i++)
        {
            if (module.Brush.Entries[i].Autotile is { Name: "water" })
            {
                waterIndex = i;
                break;
            }
        }

        Assert.True(waterIndex >= 0);
        module.Brush.SelectedIndex = waterIndex;
        foreach (TilePosition tile in new[]
        {
            new TilePosition(2, 2),
            new TilePosition(3, 2),
            new TilePosition(2, 3),
            new TilePosition(3, 3),
        })
        {
            Assert.True(module.Tiles.Paint(tile, continueStroke: false));
        }

        Assert.True(session.TryGetDraftSnapshot(out var draft));
        MapContent village = draft.Maps.Items.Single(static map => map.Definition.Name.Value == "map.village.name");
        Assert.Equal(5, village.Definition.AssetPalette.Length);
        Assert.True(village.Definition.AssetPalette[0].IsEmpty);
        Assert.Equal(
            folder.Snapshot.Definitions.Tilesets.Items.Single(static t => t.Name.Value == "tileset.water.name").Texture,
            village.Definition.AssetPalette[4]);
        MapChunk chunk = village.GetChunk(new ChunkCoord(0, 0));
        AssertTile(chunk, 2, 2, 32, 16);  // east + south -> slot 6
        AssertTile(chunk, 3, 2, 0, 48);   // west + south -> slot 12
        AssertTile(chunk, 2, 3, 48, 0);   // north + east -> slot 3
        AssertTile(chunk, 3, 3, 16, 32);  // north + west -> slot 9

        // The game scene reads the same resolved cells the editor drew.
        var game = new MapSceneBuilder(draft.Assets, draft.Rules.TileSize);
        MapChunkDrawList list = game.GetChunk(village, draft.Revision, new ChunkCoord(0, 0));
        var sources = list.Ground.Items
            .OfType<DrawSprite>()
            .Where(static sprite => sprite.Source is not null)
            .Select(static sprite => sprite.Source!.Value)
            .ToArray();
        Assert.Contains(new RectF(32, 16, 16, 16), sources);
        Assert.Contains(new RectF(0, 48, 16, 16), sources);
        Assert.Contains(new RectF(48, 0, 16, 16), sources);
        Assert.Contains(new RectF(16, 32, 16, 16), sources);

        // Saving writes the map and the tileset rule, and reopening keeps both.
        folder.Save(draft);
        var reopened = EditorProjects.Open(_game);
        var reopenedWater = reopened.Snapshot.Definitions.Tilesets.Items.Single(
            static tileset => tileset.Name.Value == "tileset.water.name");
        Assert.Equal(AutotileLayout.Sixteen, Assert.Single(reopenedWater.Autotiles).Layout);
        var reopenedVillage = reopened.Snapshot.Maps.Items.Single(
            static map => map.Definition.Name.Value == "map.village.name");
        AssertTile(reopenedVillage.GetChunk(new ChunkCoord(0, 0)), 2, 2, 32, 16);
    }

    [Fact]
    public void Tileset_editor_lists_the_water_autotile()
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new FakeContentStore());
        using var module = new TilesetEditorViewModel(EditorAssetImageSource.Empty);
        module.AttachSession(session);

        var entry = module.Tilesets.Single(static candidate => candidate.Label == "Water");
        module.SelectedTileset = entry;

        Assert.Contains("water · Sixteen · 16 tiles", module.Autotiles);
    }

    private static void AssertTile(MapChunk chunk, int x, int y, int sourceX, int sourceY)
    {
        MapTile tile = chunk.Ground[TileGeometry.LocalIndex(x, y)];
        Assert.Equal(TileFlags.Autotile, tile.Flags);
        Assert.Equal((sourceX, sourceY), (tile.SourceX, tile.SourceY));
    }
}
