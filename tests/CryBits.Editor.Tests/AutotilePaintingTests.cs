using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Rules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Maps;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Map;

namespace CryBits.Editor.Tests;

/// <summary>Painting autotiles resolves neighbour masks and re-evaluates the painted cell's neighbours.</summary>
public sealed class AutotilePaintingTests
{
    private static readonly ContentId<TilesetDefinition> WaterTilesetId = new(
        Guid.Parse("55555555-0000-0000-0000-0000000000a1")
    );

    private static readonly LocalizationKey TilesetNameKey = new("tileset.water.name");

    [Fact]
    public void Painting_an_isolated_cell_uses_the_isolated_variant()
    {
        using var session = Session(out _, AutotileLayout.Sixteen, 16);
        using var module = Module(session);

        Assert.True(module.Tiles.Paint(new TilePosition(2, 2), continueStroke: false));

        var tile = Ground(session, new TilePosition(2, 2));
        Assert.Equal(TileFlags.Autotile, tile.Flags);
        Assert.Equal((0, 0), (tile.SourceX, tile.SourceY));
    }

    [Fact]
    public void Painting_a_2x2_block_resolves_all_four_edges_and_corners()
    {
        using var session = Session(out _, AutotileLayout.Sixteen, 16);
        using var module = Module(session);

        Assert.True(module.Tiles.Paint(new TilePosition(2, 2), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(3, 2), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(2, 3), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(3, 3), continueStroke: false));

        AssertTile(session, 2, 2, 64, 32); // east + south -> slot 6
        AssertTile(session, 3, 2, 0, 96); // west + south -> slot 12
        AssertTile(session, 2, 3, 96, 0); // north + east -> slot 3
        AssertTile(session, 3, 3, 32, 64); // north + west -> slot 9
    }

    [Fact]
    public void Undo_restores_both_the_painted_cell_and_the_neighbours_it_changed()
    {
        using var session = Session(out _, AutotileLayout.Sixteen, 16);
        using var module = Module(session);
        var corner = new TilePosition(3, 3);

        Assert.True(module.Tiles.Paint(new TilePosition(2, 2), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(3, 2), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(2, 3), continueStroke: false));
        AssertTile(session, 2, 3, 32, 0); // north only -> slot 1
        Assert.True(module.Tiles.Paint(corner, continueStroke: false));
        AssertTile(session, 2, 3, 96, 0); // north + east -> slot 3

        session.Undo();

        AssertTile(session, 2, 3, 32, 0);
        Assert.Equal(default, Ground(session, corner));
    }

    [Fact]
    public void Erasing_a_water_cell_re_evaluates_its_neighbours()
    {
        using var session = Session(out _, AutotileLayout.Sixteen, 16);
        using var module = Module(session);
        Assert.True(module.Tiles.Paint(new TilePosition(2, 2), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(3, 2), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(2, 3), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(3, 3), continueStroke: false));

        Assert.True(module.Tiles.Erase(new TilePosition(3, 3), continueStroke: false));

        Assert.Equal(default, Ground(session, new TilePosition(3, 3)));
        AssertTile(session, 2, 3, 32, 0); // north only -> slot 1
        AssertTile(session, 3, 2, 0, 64); // west only -> slot 8
        AssertTile(session, 2, 2, 64, 32); // east + south -> slot 6
    }

    [Fact]
    public void Autotile_paint_stroke_is_one_undo_group()
    {
        using var session = Session(out _, AutotileLayout.Sixteen, 16);
        using var module = Module(session);

        Assert.True(module.Tiles.Paint(new TilePosition(2, 2), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(3, 2), continueStroke: true));
        Assert.True(module.Tiles.Paint(new TilePosition(2, 3), continueStroke: true));
        AssertTile(session, 2, 2, 64, 32); // east + south -> slot 6

        session.Undo();

        Assert.Equal(default, Ground(session, new TilePosition(2, 2)));
        Assert.Equal(default, Ground(session, new TilePosition(3, 2)));
        Assert.Equal(default, Ground(session, new TilePosition(2, 3)));
    }

    [Fact]
    public void Autotile_erase_stroke_is_one_undo_group()
    {
        using var session = Session(out _, AutotileLayout.Sixteen, 16);
        using var module = Module(session);
        Assert.True(module.Tiles.Paint(new TilePosition(2, 2), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(3, 2), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(2, 3), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(3, 3), continueStroke: false));

        Assert.True(module.Tiles.Erase(new TilePosition(3, 3), continueStroke: false));
        Assert.True(module.Tiles.Erase(new TilePosition(2, 3), continueStroke: true));
        Assert.Equal(default, Ground(session, new TilePosition(3, 3)));
        Assert.Equal(default, Ground(session, new TilePosition(2, 3)));

        session.Undo();

        AssertTile(session, 3, 3, 32, 64);
        AssertTile(session, 2, 3, 96, 0);
        AssertTile(session, 3, 2, 0, 96);
    }

    [Fact]
    public void Painting_a_plain_tile_over_water_re_evaluates_the_water_neighbours()
    {
        using var session = Session(out _, AutotileLayout.Sixteen, 16);
        using var module = Module(session);
        Assert.True(module.Tiles.Paint(new TilePosition(2, 2), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(3, 2), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(2, 3), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(3, 3), continueStroke: false));

        var plainIndex = -1;
        for (var i = 0; i < module.Brush.Entries.Count; i++)
        {
            if (module.Brush.Entries[i].Autotile is null)
            {
                plainIndex = i;
                break;
            }
        }

        Assert.True(plainIndex >= 0);
        module.Brush.SelectedIndex = plainIndex;
        Assert.True(module.Tiles.Paint(new TilePosition(3, 2), continueStroke: false));

        var plain = Ground(session, new TilePosition(3, 2));
        Assert.Equal(TileFlags.None, plain.Flags);
        AssertTile(session, 2, 2, 0, 32); // south only -> slot 4
        AssertTile(session, 3, 3, 0, 64); // west only -> slot 8
    }

    [Fact]
    public void Painting_a_second_autotile_over_water_re_evaluates_the_water_neighbours()
    {
        using var session = Session(out _, AutotileLayout.Sixteen, 16, includeSecondAutotile: true);
        using var module = Module(session);
        Assert.True(module.Tiles.Paint(new TilePosition(2, 2), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(3, 2), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(2, 3), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(3, 3), continueStroke: false));

        var grassIndex = -1;
        for (var i = 0; i < module.Brush.Entries.Count; i++)
        {
            if (module.Brush.Entries[i].Autotile is { Name: "grass" })
            {
                grassIndex = i;
                break;
            }
        }

        Assert.True(grassIndex >= 0);
        module.Brush.SelectedIndex = grassIndex;
        Assert.True(module.Tiles.Paint(new TilePosition(3, 2), continueStroke: false));

        AssertTile(session, 2, 2, 0, 32); // south only -> slot 4
        AssertTile(session, 3, 3, 0, 64); // west only -> slot 8
        var grass = Ground(session, new TilePosition(3, 2));
        Assert.Equal(TileFlags.Autotile, grass.Flags);
        Assert.Equal((0, 128), (grass.SourceX, grass.SourceY)); // grass slot 0, tile index 16
    }

    [Fact]
    public void Blob47_diagonal_alone_does_not_create_a_corner()
    {
        using var session = Session(out _, AutotileLayout.Blob47, 47);
        using var module = Module(session);

        Assert.True(module.Tiles.Paint(new TilePosition(2, 2), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(3, 3), continueStroke: false));

        AssertTile(session, 2, 2, 0, 0);
        AssertTile(session, 3, 3, 0, 0);
    }

    [Fact]
    public void Blob47_completing_a_2x2_block_resolves_inner_corners()
    {
        using var session = Session(out _, AutotileLayout.Blob47, 47);
        using var module = Module(session);

        Assert.True(module.Tiles.Paint(new TilePosition(2, 2), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(3, 3), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(3, 2), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(2, 3), continueStroke: false));

        AssertTile(session, 2, 2, 64, 32); // slot 10, mask 28
        AssertTile(session, 3, 2, 64, 96); // slot 26, mask 112
        AssertTile(session, 2, 3, 128, 0); // slot 4, mask 7
        AssertTile(session, 3, 3, 64, 128); // slot 34, mask 193
    }

    [Fact]
    public void Blob47_fully_surrounded_center_uses_the_fill_variant()
    {
        using var session = Session(out _, AutotileLayout.Blob47, 47);
        using var module = Module(session);

        for (var y = 1; y <= 3; y++)
        {
            for (var x = 1; x <= 3; x++)
            {
                Assert.True(module.Tiles.Paint(new TilePosition(x, y), continueStroke: false));
            }
        }

        AssertTile(session, 2, 2, 192, 160); // slot 46, mask 255
    }

    [Fact]
    public void Editor_canvas_and_game_scene_draw_the_same_resolved_variants()
    {
        using var session = Session(out _, AutotileLayout.Sixteen, 16);
        using var module = Module(session);
        var tiles = new[]
        {
            new TilePosition(2, 2),
            new TilePosition(3, 2),
            new TilePosition(2, 3),
            new TilePosition(3, 3),
        };
        foreach (var tile in tiles)
        {
            Assert.True(module.Tiles.Paint(tile, continueStroke: false));
        }

        Assert.True(session.TryGetDraftSnapshot(out var snapshot));
        var map = snapshot.Maps.Get(EditorTestData.MapId);
        var gameBuilder = new MapSceneBuilder(Assets(), 32);
        var chunk = gameBuilder.GetChunk(map, snapshot.Revision, MapTestData.FirstChunk);
        var gameSprites = chunk
            .Layers[0]
            .Tiles.Items.OfType<DrawSprite>()
            .Where(static sprite => sprite.Source is not null)
            .Select(static sprite => (sprite.Destination, Source: sprite.Source!.Value))
            .OrderBy(static pair => pair.Destination.Y)
            .ThenBy(static pair => pair.Destination.X)
            .ToArray();

        var editorFrame = module.Canvas.BuildFrame(640, 480);
        Assert.NotNull(editorFrame);
        var editorSprites = editorFrame!
            .DrawList.Items.OfType<DrawSprite>()
            .Where(static sprite => sprite.Source is not null)
            .Select(static sprite => (sprite.Destination, Source: sprite.Source!.Value))
            .OrderBy(static pair => pair.Destination.Y)
            .ThenBy(static pair => pair.Destination.X)
            .ToArray();

        Assert.NotEmpty(gameSprites);
        Assert.Equal(gameSprites, editorSprites);
        Assert.Contains(gameSprites, pair => pair.Source == new RectF(64, 32, 32, 32));
        Assert.Contains(gameSprites, pair => pair.Source == new RectF(0, 96, 32, 32));
    }

    private static void AssertTile(ProjectSession session, int x, int y, int sourceX, int sourceY)
    {
        var tile = Ground(session, new TilePosition(x, y));
        Assert.Equal(TileFlags.Autotile, tile.Flags);
        Assert.Equal((sourceX, sourceY), (tile.SourceX, tile.SourceY));
    }

    private static MapTile Ground(ProjectSession session, TilePosition position)
    {
        Assert.True(session.TryGetDraftSnapshot(out var snapshot));
        var map = snapshot.Maps.Get(EditorTestData.MapId);
        if (
            !map.TryGetChunk(TileGeometry.ChunkOf(position), out var chunk)
            || chunk.Layer(MapLayer.Defaults[0].Id).IsEmpty
        )
        {
            return default;
        }

        return chunk.Layer(MapLayer.Defaults[0].Id)[TileGeometry.LocalIndex(position)];
    }

    private static MapEditorViewModel Module(ProjectSession session)
    {
        var module = new MapEditorViewModel(session);
        var index = -1;
        for (var i = 0; i < module.Brush.Entries.Count; i++)
        {
            if (module.Brush.Entries[i].Autotile is not null)
            {
                index = i;
                break;
            }
        }

        Assert.True(index >= 0);
        module.Brush.SelectedIndex = index;
        return module;
    }

    private static ProjectSession Session(
        out FakeContentStore gateway,
        AutotileLayout layout,
        int tileCount,
        bool includeSecondAutotile = false
    )
    {
        gateway = new FakeContentStore();
        return new ProjectSession(Base(layout, tileCount, includeSecondAutotile), gateway);
    }

    private static ContentSnapshot Base(AutotileLayout layout, int tileCount, bool includeSecondAutotile = false)
    {
        var columns = layout == AutotileLayout.Blob47 ? 8 : 4;
        var totalTiles = includeSecondAutotile ? tileCount * 2 : tileCount;
        var tiles = ImmutableArray.CreateBuilder<TilesetTile>(totalTiles);
        for (var index = 0; index < totalTiles; index++)
        {
            tiles.Add(
                new TilesetTile(index, index % columns * 32, index / columns * 32, 32, 32, false, TileFlags.None)
            );
        }

        var autotiles = new List<AutotileDefinition>
        {
            new()
            {
                Name = "water",
                Layout = layout,
                Tiles = [.. Enumerable.Range(0, tileCount)],
            },
        };
        if (includeSecondAutotile)
        {
            autotiles.Add(
                new AutotileDefinition
                {
                    Name = "grass",
                    Layout = AutotileLayout.Sixteen,
                    Tiles = [.. Enumerable.Range(tileCount, tileCount)],
                }
            );
        }

        var tileset = new TilesetDefinition
        {
            Id = WaterTilesetId,
            Name = TilesetNameKey,
            Texture = EditorTestData.TextureId,
            TileWidth = 32,
            TileHeight = 32,
            Tiles = tiles.MoveToImmutable(),
            Autotiles = [.. autotiles],
        };
        var definition = new MapDefinition
        {
            Layers = MapLayer.Defaults,
            Id = EditorTestData.MapId,
            Zone = EditorTestData.ZoneId,
            Name = EditorTestData.MapNameKey,
            Bounds = new TileRect(0, 0, 16, 16),
            Environment = MapEnvironment.Default,
            AssetPalette = [AssetId.Empty, EditorTestData.TextureId],
            Revision = 1,
        };
        var definitions = new DefinitionSet(
            DefinitionCatalog<ClassDefinition>.Empty,
            DefinitionCatalog<ItemDefinition>.Empty,
            DefinitionCatalog<NpcDefinition>.Empty,
            DefinitionCatalog<ShopDefinition>.Empty,
            new DefinitionCatalog<TilesetDefinition>([tileset])
        );
        var localization = new LocalizationSet(
            ImmutableDictionary<string, LocalizationCatalog>.Empty.Add(
                "en",
                new LocalizationCatalog(
                    "en",
                    ImmutableDictionary<LocalizationKey, string>
                        .Empty.Add(EditorTestData.MapNameKey, "Test Map")
                        .Add(TilesetNameKey, "Water")
                )
            ),
            "en"
        );

        return new ContentSnapshot(
            EditorTestData.BaseRevision,
            ContentSchemaVersion.Current,
            definitions,
            new MapCatalog([new MapContent(definition, [])]),
            Assets(),
            GameRules.Default,
            localization
        );
    }

    private static AssetCatalog Assets() =>
        new([
            new AssetDescriptor(
                EditorTestData.TextureId,
                AssetKind.Texture,
                ContentHash.FromUtf8("water-tileset"),
                256,
                256,
                0,
                0,
                0
            ),
        ]);
}
