using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Folders;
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
}
