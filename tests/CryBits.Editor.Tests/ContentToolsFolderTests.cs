using System.Text.Json.Nodes;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Tools;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Workspace;
using SkiaSharp;

namespace CryBits.Editor.Tests;

/// <summary>Tool writes use the folder format the editor opens, and tool undo reverts it.</summary>
public sealed class ContentToolsFolderTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "crybits-tool-editor-" + Guid.NewGuid().ToString("N")
    );

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            TestFolders.Delete(_root);
        }
    }

    [Fact]
    public void Editor_reads_tool_changes_and_tool_undo_reverts_them()
    {
        var game = Path.Combine(_root, "game");
        var project = ContentProject.Create(game, ContentProjectTemplate.Starter);
        var itemId = Guid.Parse("7c1a2d9e-3b84-4c55-8f16-9a0d4e2b6c02");

        var changed = project.ChangeDefinition(
            ContentType.Of<ItemDefinition>(),
            itemId,
            new JsonObject { ["price"] = 40 }
        );

        Assert.True(changed.Saved);
        Assert.False(changed.Validation.HasErrors);
        var opened = EditorProjects.Open(game);
        Assert.Equal(40, opened.Snapshot.Definitions.Items.Get(new ContentId<ItemDefinition>(itemId)).Price);

        var undone = project.Undo();

        Assert.True(undone.Saved);
        var reopened = EditorProjects.Open(game);
        Assert.Equal(25, reopened.Snapshot.Definitions.Items.Get(new ContentId<ItemDefinition>(itemId)).Price);
    }

    [Fact]
    public void Editor_opens_a_map_created_through_the_content_tools()
    {
        var game = Path.Combine(_root, "game");
        var project = ContentProject.Create(game, ContentProjectTemplate.Empty);

        var created = project.CreateMap("Tool meadow", 12, 9);

        Assert.True(created.Result.Saved);
        var opened = EditorProjects.Open(game);
        var map = Assert.Single(opened.Snapshot.Maps.Items);
        Assert.Equal(created.Id, map.Definition.Id);
        Assert.Equal(12, map.Definition.Bounds.Width);
        Assert.Equal(9, map.Definition.Bounds.Height);
        Assert.Equal(AssetId.Empty, map.Definition.AssetPalette[0]);
        Assert.Equal("Tool meadow", opened.Snapshot.Localization.Get(map.Definition.Name));
    }

    [Fact]
    public void Painting_an_editor_map_keeps_the_empty_slot_zero()
    {
        var game = Path.Combine(_root, "editor-map");
        var project = ContentProject.Create(game, ContentProjectTemplate.Starter);
        // The editor imports a tileset image before a map can use it.
        var folder = EditorProjects.Open(game);
        var before = folder.Snapshot.Assets.Items.Select(static asset => asset.Id).ToHashSet();
        var image = Path.Combine(_root, "tiles.png");
        File.WriteAllBytes(image, Picture());
        var texture = folder.Import(image, AssetUse.Tiles).Items.Single(asset => !before.Contains(asset.Id)).Id;
        project = ContentProject.Open(game);
        var tilesetId = Guid.Parse("aaaaaaaa-1111-4111-8111-111111111111");
        project.SetLocalization("en", "tileset.test.name", "Test tileset");
        project.SetLocalization("en", "map.editor.name", "Editor map");
        var added = project.AddDefinition(
            ContentType.Of<TilesetDefinition>(),
            new JsonObject
            {
                ["id"] = tilesetId.ToString("D"),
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

        var mapId = new MapId(Guid.Parse("bbbbbbbb-2222-4222-8222-222222222222"));
        var definition = new MapDefinition
        {
            Layers = MapLayer.Defaults,
            Id = mapId,
            Zone = new ZoneId(mapId.Value),
            Name = new LocalizationKey("map.editor.name"),
            Bounds = new TileRect(0, 0, 4, 4),
            Environment = MapEnvironment.Default,
            AssetPalette = [AssetId.Empty],
            Revision = 1,
        };
        var placed = project.ApplyEdits([new SetMapEdit(mapId, definition)]);
        Assert.True(placed.Saved, string.Join("; ", placed.Validation.Diagnostics));

        var painted = project.PaintArea(mapId, 0, 0, 1, 1, "Ground", tilesetId, tile: 0);

        Assert.True(painted.Saved, string.Join("; ", painted.Validation.Diagnostics));
        var opened = EditorProjects.Open(game);
        var map = opened.Snapshot.Maps.Get(mapId);
        Assert.Equal(AssetId.Empty, map.Definition.AssetPalette[0]);
        Assert.Equal(texture, map.Definition.AssetPalette[1]);
        var chunk = map.GetChunk(new ChunkCoord(0, 0));
        Assert.Equal((ushort)1, chunk.Layer(MapLayer.Defaults[0].Id).GetTile(0, 0).AssetIndex);
        Assert.Equal((ushort)0, chunk.Layer(MapLayer.Defaults[0].Id).GetTile(1, 0).AssetIndex);
    }

    private static byte[] Picture()
    {
        using var bitmap = new SKBitmap(16, 16);
        bitmap.Erase(SKColors.Teal);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
