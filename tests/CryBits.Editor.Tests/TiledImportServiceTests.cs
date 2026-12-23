using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Folders;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Rendering;
using CryBits.Editor.Services;
using Xunit;

namespace CryBits.Editor.Tests;

/// <summary>An imported Tiled map is staged into the editor workspace with a readable report.</summary>
public sealed class TiledImportServiceTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public void Import_prepares_edits_for_a_tiled_map_that_uses_an_imported_texture()
    {
        var folder = ProjectFolder.Open(_game);
        var images = new EditorAssetImageSource();
        images.Open(_game);
        var mapId = new MapId(Guid.Parse("12345678-0000-4000-8000-000000000001"));
        var json = """
        {
          "width": 2, "height": 2, "tilewidth": 16, "tileheight": 16,
          "tilesets": [
            {
              "firstgid": 1, "name": "water", "image": "tiles-water.png",
              "imagewidth": 64, "imageheight": 64, "tilewidth": 16, "tileheight": 16,
              "tilecount": 16, "columns": 4
            }
          ],
          "layers": [
            { "name": "Ground", "type": "tilelayer", "width": 2, "height": 2, "data": [1, 2, 5, 6] },
            { "name": "Ground 2", "type": "tilelayer", "width": 2, "height": 2, "data": [0, 0, 0, 0] }
          ]
        }
        """;

        TiledMapImportOutcome outcome = TiledMapImportService.Prepare(
            folder.Snapshot,
            images,
            json,
            mapId,
            new LocalizationKey("map.imported.name"));

        Assert.True(outcome.Report.HasSkipped);
        Assert.Contains(outcome.Report.Skipped, static issue =>
            issue.Kind == "layer" && issue.Item == "Ground 2");
        var workspace = ContentWorkspace.Open(folder.Snapshot);
        workspace.AssignDraftRevision(ContentRevision.New());
        foreach (var edit in outcome.Edits)
        {
            workspace.Apply(edit);
        }

        var draft = workspace.BuildDraftSnapshot();
        Assert.True(draft.Maps.TryGet(mapId, out MapContent? map));
        var water = folder.Snapshot.Definitions.Tilesets.Items.Single(
            static tileset => tileset.Name.Value == "tileset.water.name");
        Assert.Equal([AssetId.Empty, water.Texture], map!.Definition.AssetPalette.ToArray());
        MapChunk chunk = map.GetChunk(new ChunkCoord(0, 0));
        Assert.Equal((ushort)1, chunk.Ground.GetTile(0, 0).AssetIndex);
        Assert.Equal((ushort)0, chunk.Ground.GetTile(0, 0).SourceX);
        Assert.Equal((ushort)1, chunk.Ground.GetTile(1, 0).AssetIndex);
        Assert.Equal((ushort)16, chunk.Ground.GetTile(1, 0).SourceX);
        Assert.Equal((ushort)0, chunk.Ground.GetTile(0, 1).SourceX);
        Assert.Equal((ushort)16, chunk.Ground.GetTile(0, 1).SourceY);
    }

    [Fact]
    public void Imported_map_saves_and_reopens_with_its_empty_palette_slot()
    {
        var folder = ProjectFolder.Open(_game);
        var images = new EditorAssetImageSource();
        images.Open(_game);
        var mapId = new MapId(Guid.Parse("12345678-0000-4000-8000-000000000002"));
        var json = """
        {
          "width": 2, "height": 2, "tilewidth": 16, "tileheight": 16,
          "tilesets": [
            {
              "firstgid": 1, "name": "water", "image": "tiles-water.png",
              "imagewidth": 64, "imageheight": 64, "tilewidth": 16, "tileheight": 16,
              "tilecount": 16, "columns": 4
            }
          ],
          "layers": [
            { "name": "Ground", "type": "tilelayer", "width": 2, "height": 2, "data": [1, 2, 5, 6] }
          ]
        }
        """;

        TiledMapImportOutcome outcome = TiledMapImportService.Prepare(
            folder.Snapshot,
            images,
            json,
            mapId,
            new LocalizationKey("map.village.name"));
        var workspace = ContentWorkspace.Open(folder.Snapshot);
        workspace.AssignDraftRevision(ContentRevision.New());
        foreach (var edit in outcome.Edits)
        {
            workspace.Apply(edit);
        }

        folder.Save(workspace.BuildDraftSnapshot());
        var reopened = ProjectFolder.Open(_game);

        Assert.True(reopened.Snapshot.Maps.TryGet(mapId, out MapContent? map));
        var water = reopened.Snapshot.Definitions.Tilesets.Items.Single(
            static tileset => tileset.Name.Value == "tileset.water.name");
        Assert.Equal([AssetId.Empty, water.Texture], map!.Definition.AssetPalette.ToArray());
        MapChunk chunk = map.GetChunk(new ChunkCoord(0, 0));
        Assert.Equal((ushort)1, chunk.Ground.GetTile(0, 0).AssetIndex);
        Assert.Equal((ushort)16, chunk.Ground.GetTile(1, 0).SourceX);
        Assert.Equal((ushort)16, chunk.Ground.GetTile(0, 1).SourceY);
    }

    [Fact]
    public void Editor_import_action_adds_the_map_and_exposes_the_report()
    {
        var folder = ProjectFolder.Open(_game);
        var images = new EditorAssetImageSource();
        images.Open(_game);
        using var session = new EditorWorkspaceSession(folder.Snapshot, new FakeContentStore());
        using var module = new MapEditorViewModel(images);
        module.AttachSession(session);
        var mapId = new MapId(Guid.Parse("12345678-0000-4000-8000-000000000003"));
        var json = """
        {
          "width": 2, "height": 2, "tilewidth": 16, "tileheight": 16,
          "tilesets": [
            {
              "firstgid": 1, "name": "water", "image": "tiles-water.png",
              "imagewidth": 64, "imageheight": 64, "tilewidth": 16, "tileheight": 16,
              "tilecount": 16, "columns": 4
            }
          ],
          "layers": [
            { "name": "Ground", "type": "tilelayer", "width": 2, "height": 2, "data": [1, 2, 5, 6] }
          ]
        }
        """;

        TiledMapImportOutcome? outcome = module.ImportTiledMap(json, "Imported Tiled", mapId);

        Assert.NotNull(outcome);
        Assert.True(module.HasImportReport);
        Assert.Contains("Imported:", module.LastImportReport, StringComparison.Ordinal);
        Assert.True(session.TryGetDraftSnapshot(out var draft));
        Assert.True(draft.Maps.TryGet(mapId, out MapContent? map));
        Assert.Equal((ushort)1, map!.GetChunk(new ChunkCoord(0, 0)).Ground.GetTile(0, 0).AssetIndex);
        Assert.Equal(mapId, module.Map?.Definition.Id);
    }

    [Fact]
    public void Import_prepares_chunk_edits_in_coordinate_order()
    {
        var folder = ProjectFolder.Open(_game);
        var images = new EditorAssetImageSource();
        images.Open(_game);
        var mapId = new MapId(Guid.Parse("12345678-0000-4000-8000-000000000004"));
        const int width = 40;
        const int height = 40;
        var data = string.Join(",", Enumerable.Repeat("1", width * height));
        var json = $$"""
        {
          "width": {{width}}, "height": {{height}}, "tilewidth": 16, "tileheight": 16,
          "tilesets": [
            {
              "firstgid": 1, "name": "water", "image": "tiles-water.png",
              "imagewidth": 64, "imageheight": 64, "tilewidth": 16, "tileheight": 16,
              "tilecount": 16, "columns": 4
            }
          ],
          "layers": [
            { "name": "Ground", "type": "tilelayer", "width": {{width}}, "height": {{height}}, "data": [{{data}}] }
          ]
        }
        """;

        TiledMapImportOutcome outcome = TiledMapImportService.Prepare(
            folder.Snapshot,
            images,
            json,
            mapId,
            new LocalizationKey("map.village.name"));

        ChunkCoord[] coords = [.. outcome.Edits
            .OfType<AddChunkEdit>()
            .Select(static edit => edit.Chunk.Coord)];
        Assert.Equal(
            [new ChunkCoord(0, 0), new ChunkCoord(0, 1), new ChunkCoord(1, 0), new ChunkCoord(1, 1)],
            coords);
    }
}
