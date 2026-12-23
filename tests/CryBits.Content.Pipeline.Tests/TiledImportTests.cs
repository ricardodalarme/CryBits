using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Import;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Tests;

/// <summary>Imports the public Tiled example fixture and checks its layers, collision, objects, and report.</summary>
public sealed class TiledImportTests
{
    private static readonly AssetId WaterAsset = new(Guid.Parse("99999999-0000-0000-0000-000000000001"));
    private static readonly MapId ImportedMapId = new(Guid.Parse("77777777-0000-0000-0000-0000000000f1"));
    private static readonly MapId WarpTargetMapId = new(Guid.Parse("a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d"));

    /// <summary>The fixture imports its layers, collision, spawn, warp, and skipped items.</summary>
    [Fact]
    public void Import_reads_the_tiled_example()
    {
        var context = Context();

        TiledImportResult result = TiledMapImporter.ImportFile(FixturePath(), context);
        MapContent map = result.Map;
        MapDefinition definition = map.Definition;

        Assert.Equal(ImportedMapId, definition.Id);
        Assert.Equal(new LocalizationKey("map.tiled.example.name"), definition.Name);
        Assert.Equal(new TileRect(0, 0, 6, 4), definition.Bounds);
        Assert.Equal([AssetId.Empty, WaterAsset], definition.AssetPalette.ToArray());

        MapChunk chunk = map.GetChunk(new ChunkCoord(0, 0));
        AssertTile(chunk.Ground, 0, 0, 1, 0, 0, TileFlags.None);
        AssertTile(chunk.Ground, 1, 0, 1, 16, 0, TileFlags.None);
        AssertTile(chunk.Ground, 2, 0, 1, 32, 0, TileFlags.None);
        AssertTile(chunk.Ground, 3, 0, 1, 48, 0, TileFlags.None);
        AssertTile(chunk.Ground, 4, 0, 1, 0, 16, TileFlags.None);
        MapTile empty = chunk.Ground.GetTile(5, 0);
        Assert.Equal((ushort)0, empty.AssetIndex);
        Assert.Equal((0, 0), (empty.SourceX, empty.SourceY));

        Assert.True(chunk.Collision.IsBlocked(0, 0));
        Assert.True(chunk.Collision.IsBlocked(1, 0));
        Assert.False(chunk.Collision.IsBlocked(2, 0));

        AssertTile(chunk.Fringe, 0, 0, 1, 0, 0, TileFlags.FlipX);
        AssertTile(chunk.Fringe, 1, 0, 1, 16, 0, TileFlags.FlipY);
        AssertTile(chunk.Fringe, 2, 0, 1, 32, 0, TileFlags.FlipX | TileFlags.FlipY);
        AssertTile(chunk.Fringe, 1, 1, 1, 0, 0, TileFlags.None);

        var spawn = Assert.Single(definition.Spawns);
        Assert.Equal(new SpawnPoint(5, new TilePosition(1, 2), Direction.Right, SpawnKind.Player), spawn);
        var warp = Assert.Single(definition.Warps);
        Assert.Equal(new TilePosition(5, 3), warp.From);
        Assert.Equal(new MapId(WarpTargetMapId.Value), warp.Target.Map);
        Assert.Equal(new TilePosition(2, 3), warp.Target.Position);
        Assert.Equal(Direction.Up, warp.Target.Facing);

        Assert.True(chunk.TryGetAttribute(TileGeometry.LocalIndex(1, 2), out TileAttribute? spawnAttribute));
        Assert.Equal(spawn, spawnAttribute!.Spawn);
        Assert.True(chunk.TryGetAttribute(TileGeometry.LocalIndex(5, 3), out TileAttribute? warpAttribute));
        Assert.Equal(warp.Target, warpAttribute!.Warp);

        TiledImportReport report = result.Report;
        Assert.True(report.HasSkipped);
        Assert.Equal(4, report.SkippedCount);
        Assert.Contains(report.Skipped, static issue =>
            issue.Kind == "object" &&
            issue.Item == "crate" &&
            issue.Reason.Contains("prop", StringComparison.Ordinal));
        Assert.Contains(report.Skipped, static issue =>
            issue.Kind == "object" &&
            issue.Item == "decorative tile" &&
            issue.Reason.Contains("tile objects", StringComparison.Ordinal));
        Assert.Contains(report.Skipped, static issue =>
            issue.Kind == "layer" &&
            issue.Item == "Overlay" &&
            issue.Reason.Contains("only ground and fringe", StringComparison.Ordinal));
        Assert.Contains(report.Skipped, static issue =>
            issue.Kind == "layer" &&
            issue.Item == "Decor" &&
            issue.Reason.Contains("imagelayer", StringComparison.Ordinal));

        Assert.Contains("Imported:", report.Summary, StringComparison.Ordinal);
        Assert.Contains("Skipped (4):", report.Summary, StringComparison.Ordinal);
        Assert.Contains("crate", report.Summary, StringComparison.Ordinal);
        Assert.Contains("object layer 'Objects': 1 spawn(s), 1 warp(s), 2 skipped", report.Summary, StringComparison.Ordinal);
    }

    /// <summary>A missing image asset is reported and its cells are left empty instead of throwing.</summary>
    [Fact]
    public void Import_reports_a_tileset_without_a_matching_asset()
    {
        var context = new TiledImportContext
        {
            MapId = ImportedMapId,
            Name = new LocalizationKey("map.tiled.example.name"),
            ResolveImage = static _ => null,
        };
        var json = """
        {
          "width": 2, "height": 2, "tilewidth": 16, "tileheight": 16,
          "tilesets": [ { "firstgid": 1, "name": "water", "image": "water.png", "tilewidth": 16, "tileheight": 16, "tilecount": 4, "columns": 2 } ],
          "layers": [ { "name": "Ground", "type": "tilelayer", "width": 2, "height": 2, "data": [1, 2, 3, 4] } ]
        }
        """;

        TiledImportResult result = TiledMapImporter.Import(json, context);

        Assert.Equal([AssetId.Empty], result.Map.Definition.AssetPalette.ToArray());
        Assert.Contains(result.Report.Skipped, static issue =>
            issue.Kind == "tileset" &&
            issue.Reason.Contains("water.png", StringComparison.Ordinal));
        Assert.Contains(result.Report.Skipped, static issue =>
            issue.Kind == "layer" &&
            issue.Reason.Contains("skipped tileset", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Report.Notes, static note => note.Contains("error", StringComparison.OrdinalIgnoreCase));
    }

    private static TiledImportContext Context() =>
        new()
        {
            MapId = ImportedMapId,
            Name = new LocalizationKey("map.tiled.example.name"),
            ResolveImage = static path => path == "water.png" ? WaterAsset : null,
        };

    private static void AssertTile(
        TileLayer layer,
        int x,
        int y,
        ushort assetIndex,
        ushort sourceX,
        ushort sourceY,
        TileFlags flags)
    {
        MapTile tile = layer.GetTile(x, y);
        Assert.Equal(assetIndex, tile.AssetIndex);
        Assert.Equal((sourceX, sourceY), (tile.SourceX, tile.SourceY));
        Assert.Equal(flags, tile.Flags);
    }

    private static string FixturePath()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(
                folder.FullName,
                "tests",
                "CryBits.Content.Pipeline.Tests",
                "Fixtures",
                "tiled-example.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("tests/CryBits.Content.Pipeline.Tests/Fixtures/tiled-example.json was not found.");
    }
}
