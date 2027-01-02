using System.Text.Json.Nodes;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Tests.Compiler;
using CryBits.Content.Pipeline.Tools;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Tests.Tools;

/// <summary>The layer tools of an agent, saved to the folder and read back.</summary>
public sealed class ContentLayerToolTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("crybits-layer-tools-").FullName;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Layers_are_added_changed_and_removed_by_name()
    {
        var game = Path.Combine(_root, "game");
        var tileset = AddTileset(game);
        var project = ContentProject.Open(game);
        var created = project.CreateMap("Town", 20, 15);
        Assert.True(created.Result.Saved);
        var map = created.Id;

        Assert.True(project.AddLayer(map, "Paths", MapLayerKind.Ground).Saved);
        Assert.True(project.PaintArea(map, 1, 1, 1, 1, "paths", tileset, tile: 0).Saved);
        Assert.True(project.ChangeLayer(map, "Paths", newName: "Roads", moveUp: false).Saved);

        var reopened = ContentProject.Open(game).Snapshot.Maps.Get(map);
        Assert.Equal(["Roads", "Ground", "Fringe"], reopened.Definition.DrawOrder().Select(static layer => layer.Name));
        var roads = reopened.Definition.DrawOrder().First().Id;
        Assert.Contains(reopened.Chunks.Values, chunk => chunk.Tiles.ContainsKey(roads));

        Assert.True(project.RemoveLayer(map, "Roads").Saved);

        var removed = ContentProject.Open(game).Snapshot.Maps.Get(map);
        Assert.Equal(["Ground", "Fringe"], removed.Definition.DrawOrder().Select(static layer => layer.Name));
        Assert.DoesNotContain(removed.Chunks.Values, chunk => chunk.Tiles.ContainsKey(roads));
    }

    [Fact]
    public void The_last_layer_of_a_kind_and_unknown_names_are_refused()
    {
        var project = ContentProject.Create(Path.Combine(_root, "refused"), ContentProjectTemplate.Starter);
        var map = project.CreateMap("Town", 20, 15).Id;

        var last = Assert.Throws<ContentToolException>(() => project.RemoveLayer(map, "Fringe"));
        var unknown = Assert.Throws<ContentToolException>(() => project.RemoveLayer(map, "Sky"));

        Assert.Equal("content.layer.invalid", last.Code);
        Assert.Equal("content.layer.not-found", unknown.Code);
    }

    [Fact]
    public void A_change_applies_whole_or_not_at_all()
    {
        var project = ContentProject.Create(Path.Combine(_root, "atomic"), ContentProjectTemplate.Starter);
        var map = project.CreateMap("Town", 20, 15).Id;
        Assert.True(project.AddLayer(map, "Roof", MapLayerKind.Fringe).Saved);

        // Already fringe: the kind is skipped and the move still happens.
        Assert.True(project.ChangeLayer(map, "Roof", kind: MapLayerKind.Fringe, moveUp: false).Saved);
        Assert.Equal(["Ground", "Roof", "Fringe"], Names(project, map));

        var refused = Assert.Throws<ContentToolException>(() =>
            project.ChangeLayer(map, "Fringe", newName: "Top", moveUp: true)
        );

        Assert.Contains("already is the top layer", refused.Message, StringComparison.Ordinal);
        Assert.Equal(["Ground", "Roof", "Fringe"], Names(project, map));
    }

    [Fact]
    public void A_layer_that_changes_kind_lands_next_to_the_characters()
    {
        var project = ContentProject.Create(Path.Combine(_root, "kind"), ContentProjectTemplate.Starter);
        var map = project.CreateMap("Town", 20, 15).Id;
        project.AddLayer(map, "Paths", MapLayerKind.Ground);
        project.AddLayer(map, "Roof", MapLayerKind.Fringe);

        project.ChangeLayer(map, "Ground", kind: MapLayerKind.Fringe);
        Assert.Equal(["Paths", "Ground", "Fringe", "Roof"], Names(project, map));

        project.ChangeLayer(map, "Roof", kind: MapLayerKind.Ground);
        Assert.Equal(["Paths", "Roof", "Ground", "Fringe"], Names(project, map));
    }

    private static IEnumerable<string> Names(ContentProject project, MapId map) =>
        project.Snapshot.Maps.Get(map).Definition.DrawOrder().Select(static layer => layer.Name);

    private Guid AddTileset(string game)
    {
        var project = ContentProject.Create(game, ContentProjectTemplate.Starter);
        var folder = ProjectFolder.Open(game);
        var before = folder.Snapshot.Assets.Items.Select(static asset => asset.Id).ToHashSet();
        var image = Path.Combine(_root, "tiles.png");
        File.WriteAllBytes(image, WorkspaceFiles.Texture(16, 16, 10, 20, 30));
        var texture = folder.Import(image, AssetUse.Tiles).Items.Single(asset => !before.Contains(asset.Id)).Id;
        project = ContentProject.Open(game);
        project.SetLocalization("en", "tileset.test.name", "Test tileset");
        var id = Guid.Parse("aaaaaaaa-1111-4111-8111-111111111111");
        var added = project.AddDefinition(
            ContentType.Of<TilesetDefinition>(),
            new JsonObject
            {
                ["id"] = id.ToString("D"),
                ["name"] = "tileset.test.name",
                ["texture"] = texture.Value.ToString("D"),
                ["tileWidth"] = 16,
                ["tileHeight"] = 16,
                ["tiles"] = new JsonArray(
                    new JsonObject
                    {
                        ["index"] = 0,
                        ["sourceX"] = 0,
                        ["sourceY"] = 0,
                        ["width"] = 16,
                        ["height"] = 16,
                        ["blocked"] = false,
                        ["flags"] = new JsonArray(),
                    }
                ),
                ["autotiles"] = new JsonArray(),
            }
        );
        Assert.True(added.Result.IsValid);
        return id;
    }
}
