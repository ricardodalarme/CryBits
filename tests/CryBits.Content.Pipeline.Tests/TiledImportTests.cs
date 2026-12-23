using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Import;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using System.IO.Compression;
using System.Text;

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

    /// <summary>Malformed or non-object JSON is rejected with a format failure.</summary>
    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("null")]
    public void Import_rejects_malformed_or_non_object_json_with_a_format_exception(string json)
    {
        Assert.Throws<FormatException>(() => TiledMapImporter.Import(json, Context()));
    }

    /// <summary>Non-object entries inside the map arrays are reported instead of throwing.</summary>
    [Fact]
    public void Import_reports_non_object_entries_instead_of_throwing()
    {
        var json = """
        {
          "width": 2, "height": 2,
          "tilesets": [ 7 ],
          "layers": [
            3,
            { "name": "Objects", "type": "objectgroup", "objects": [ 4 ] }
          ]
        }
        """;

        TiledImportResult result = TiledMapImporter.Import(json, Context());

        Assert.Contains(result.Report.Skipped, static issue =>
            issue.Kind == "tileset" && issue.Reason.Contains("not an object", StringComparison.Ordinal));
        Assert.Contains(result.Report.Skipped, static issue =>
            issue.Kind == "layer" && issue.Reason.Contains("not an object", StringComparison.Ordinal));
        Assert.Contains(result.Report.Skipped, static issue =>
            issue.Kind == "object" && issue.Reason.Contains("not an object", StringComparison.Ordinal));
    }

    /// <summary>Oversized, non-positive, or overflowing map dimensions are rejected before allocating.</summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(-1, 1)]
    [InlineData(1025, 1)]
    [InlineData(1, 1025)]
    [InlineData(2147483647, 2147483647)]
    public void Import_rejects_unusable_or_oversized_dimensions(int width, int height)
    {
        var json = $$"""{"width": {{width}}, "height": {{height}}}""";

        Assert.Throws<FormatException>(() => TiledMapImporter.Import(json, Context()));
    }

    /// <summary>Malformed base64, unsupported compression, and wrong decoded lengths are reported per layer.</summary>
    [Fact]
    public void Import_skips_bad_base64_and_compression_layers()
    {
        var json = $$"""
        {
          "width": 1, "height": 1, "tilewidth": 16, "tileheight": 16,
          "tilesets": [],
          "layers": [
            { "name": "BadBase64", "type": "tilelayer", "width": 1, "height": 1, "encoding": "base64", "data": "!!!!" },
            { "name": "BadCompression", "type": "tilelayer", "width": 1, "height": 1, "encoding": "base64", "compression": "zstd", "data": "{{Convert.ToBase64String([1, 2, 3, 4])}}" },
            { "name": "BadZlib", "type": "tilelayer", "width": 1, "height": 1, "encoding": "base64", "compression": "zlib", "data": "{{Convert.ToBase64String(Encoding.UTF8.GetBytes("not-zlib"))}}" },
            { "name": "WrongLength", "type": "tilelayer", "width": 1, "height": 1, "encoding": "base64", "data": "{{Convert.ToBase64String([1, 2, 3])}}" }
          ]
        }
        """;

        TiledImportResult result = TiledMapImporter.Import(json, Context());

        Assert.Contains(result.Report.Skipped, static issue =>
            issue.Kind == "layer" && issue.Reason.Contains("base64", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Report.Skipped, static issue =>
            issue.Kind == "layer" && issue.Reason.Contains("compression", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Report.Skipped, static issue =>
            issue.Kind == "layer" && issue.Reason.Contains("decoded tile data", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A compressed stream that expands past the expected tile bytes is rejected, not inflated.</summary>
    [Fact]
    public void Import_rejects_a_zip_bomb_that_exceeds_the_expected_tile_bytes()
    {
        byte[] compressed;
        using (var output = new MemoryStream())
        {
            using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                gzip.Write(new byte[1024 * 1024]);
            }

            compressed = output.ToArray();
        }

        var json = $$"""
        {
          "width": 1, "height": 1, "tilewidth": 16, "tileheight": 16,
          "layers": [
            {
              "name": "Ground", "type": "tilelayer", "width": 1, "height": 1,
              "encoding": "base64", "compression": "gzip",
              "data": "{{Convert.ToBase64String(compressed)}}"
            }
          ]
        }
        """;

        TiledImportResult result = TiledMapImporter.Import(json, Context());

        Assert.Contains(result.Report.Skipped, static issue =>
            issue.Kind == "layer" &&
            issue.Reason.Contains("compression", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Out-of-range gids, huge coordinates, and negative or overflowing spawn ids are reported.</summary>
    [Fact]
    public void Import_reports_out_of_range_gids_and_object_values()
    {
        var json = """
        {
          "width": 2, "height": 2, "tilewidth": 16, "tileheight": 16,
          "tilesets": [
            {
              "firstgid": 1, "name": "water", "image": "water.png",
              "imagewidth": 64, "imageheight": 64, "tilewidth": 16, "tileheight": 16,
              "tilecount": 16, "columns": 4
            }
          ],
          "layers": [
            { "name": "Ground", "type": "tilelayer", "width": 2, "height": 2, "data": [1, -1, 4294967296, 1] },
            {
              "name": "Objects", "type": "objectgroup",
              "objects": [
                { "name": "huge", "type": "spawn", "x": 1e300, "y": 0 },
                { "name": "negative", "type": "spawn", "x": -32, "y": 0 },
                { "name": "max id", "type": "spawn", "x": 0, "y": 0, "properties": [ { "name": "id", "value": 2147483647 } ] },
                { "name": "overflow", "type": "spawn", "x": 16, "y": 0 },
                { "name": "negative id", "type": "spawn", "x": 0, "y": 16, "properties": [ { "name": "id", "value": -1 } ] }
              ]
            }
          ]
        }
        """;

        TiledImportResult result = TiledMapImporter.Import(json, Context());

        Assert.Contains(result.Report.Skipped, static issue =>
            issue.Kind == "layer" && issue.Reason.Contains("out-of-range gid", StringComparison.Ordinal));
        Assert.Contains(result.Report.Skipped, static issue =>
            issue.Kind == "object" && issue.Item == "huge" &&
            issue.Reason.Contains("no usable tile position", StringComparison.Ordinal));
        Assert.Contains(result.Report.Skipped, static issue =>
            issue.Kind == "object" && issue.Item == "negative" &&
            issue.Reason.Contains("outside the map bounds", StringComparison.Ordinal));
        Assert.Contains(result.Report.Skipped, static issue =>
            issue.Kind == "object" && issue.Item == "overflow" &&
            issue.Reason.Contains("no free spawn id", StringComparison.Ordinal));
        Assert.Contains(result.Report.Skipped, static issue =>
            issue.Kind == "object" && issue.Item == "negative id" &&
            issue.Reason.Contains("must not be negative", StringComparison.Ordinal));
        Assert.Equal(2147483647, Assert.Single(result.Map.Definition.Spawns).Id);
    }

    /// <summary>A relative JSON tileset loads from the map directory, while XML and malformed files are skipped.</summary>
    [Fact]
    public void ImportFile_loads_a_relative_json_tileset_and_skips_xml_and_malformed_files()
    {
        var directory = Directory.CreateTempSubdirectory("crybits-tiled-").FullName;
        try
        {
            File.WriteAllText(
                Path.Combine(directory, "water.json"),
                """
                {
                  "name": "water", "image": "water.png",
                  "imagewidth": 64, "imageheight": 64,
                  "tilewidth": 16, "tileheight": 16, "tilecount": 16, "columns": 4
                }
                """);
            File.WriteAllText(
                Path.Combine(directory, "legacy.tsx"),
                """<?xml version="1.0"?><tileset name="legacy" tilewidth="16" tileheight="16" tilecount="1" columns="1"><image source="water.png" width="16" height="16"/></tileset>""");
            File.WriteAllText(Path.Combine(directory, "broken.json"), "{");
            var mapPath = Path.Combine(directory, "map.json");
            File.WriteAllText(
                mapPath,
                """
                {
                  "width": 2, "height": 2, "tilewidth": 16, "tileheight": 16,
                  "tilesets": [
                    { "firstgid": 1, "source": "water.json" },
                    { "firstgid": 17, "source": "legacy.tsx" },
                    { "firstgid": 33, "source": "broken.json" }
                  ],
                  "layers": [
                    { "name": "Ground", "type": "tilelayer", "width": 2, "height": 2, "data": [1, 2, 3, 4] }
                  ]
                }
                """);
            var context = new TiledImportContext
            {
                MapId = ImportedMapId,
                Name = new LocalizationKey("map.tiled.example.name"),
                ResolveImage = static path => path == "water.png" ? WaterAsset : null,
            };

            TiledImportResult result = TiledMapImporter.ImportFile(mapPath, context);

            Assert.Equal([AssetId.Empty, WaterAsset], result.Map.Definition.AssetPalette.ToArray());
            Assert.Equal((ushort)1, result.Map.GetChunk(new ChunkCoord(0, 0)).Ground.GetTile(1, 0).AssetIndex);
            Assert.Contains(result.Report.Skipped, static issue =>
                issue.Kind == "tileset" && issue.Item == "legacy.tsx" &&
                issue.Reason.Contains("XML", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(result.Report.Skipped, static issue =>
                issue.Kind == "tileset" && issue.Item == "broken.json" &&
                issue.Reason.Contains("not valid JSON", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>A hostile external tileset path is rejected before the loader is invoked.</summary>
    [Fact]
    public void Import_skips_a_hostile_external_tileset_path_without_calling_the_loader()
    {
        var loaded = false;
        var context = new TiledImportContext
        {
            MapId = ImportedMapId,
            Name = new LocalizationKey("map.tiled.example.name"),
            ResolveImage = static _ => null,
            LoadTileset = _ =>
            {
                loaded = true;
                return "{}";
            },
        };
        var json = """
        {
          "width": 1, "height": 1,
          "tilesets": [ { "firstgid": 1, "source": "../secret.json" } ],
          "layers": []
        }
        """;

        TiledImportResult result = TiledMapImporter.Import(json, context);

        Assert.False(loaded);
        Assert.Contains(result.Report.Skipped, static issue =>
            issue.Kind == "tileset" &&
            issue.Reason.Contains("map directory", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The map-directory loader refuses traversal and absolute paths.</summary>
    [Fact]
    public void Map_directory_loader_rejects_paths_outside_the_map_directory()
    {
        var directory = Directory.CreateTempSubdirectory("crybits-tiled-").FullName;
        try
        {
            var mapPath = Path.Combine(directory, "map.json");
            var loader = TiledImportContext.CreateMapDirectoryLoader(mapPath);
            File.WriteAllText(Path.Combine(directory, "inside.json"), "{}");

            Assert.Null(loader("../outside.json"));
            Assert.Null(loader("/etc/passwd"));
            Assert.Null(loader("C:\\outside.json"));
            Assert.Equal("{}", loader("inside.json"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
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
