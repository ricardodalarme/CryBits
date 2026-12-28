using System.Text.Json.Nodes;
using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Reading;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>Authoring, compiling, and reading back named sprite sheet animations.</summary>
public sealed class SpriteSheetCompilationTests
{
    /// <summary>A sprite sheet definition compiles into the bundle and decodes back.</summary>
    [Fact]
    public void Compile_preserves_sprite_sheet_animations()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            files.Assets["textures/sprite.png"] = WorkspaceFiles.Texture(96, 128, 180, 40, 40);
            var root = JsonNode.Parse(files.Authoring["assets.json"])!.AsObject();
            var asset = root["assets"]!
                .AsArray()
                .Single(node => node!["id"]!.GetValue<string>() == CompilerTestWorkspace.SpriteAssetId.ToString("D"))!
                .AsObject();
            asset["kind"] = "spriteSheet";
            asset["pivotX"] = 8;
            asset["pivotY"] = 10;
            asset["frames"] = BuildFrames(3, 4, 16, 16, 6);
            asset["sheet"] = new JsonObject
            {
                ["directions"] = 4,
                ["animations"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["name"] = "idle",
                        ["frames"] = new JsonArray(0, 3, 6, 9),
                        ["loop"] = true,
                        ["frameTicks"] = 8,
                    },
                    new JsonObject
                    {
                        ["name"] = "walk",
                        ["frames"] = new JsonArray(1, 2, 4, 5, 7, 8, 10, 11),
                        ["loop"] = true,
                    },
                },
            };
            files.Authoring["assets.json"] = root.ToJsonString();
        });

        var (bytes, result) = workspace.CompileToBytes();

        Assert.True(result.Success);
        var decoded = ContentBundleSnapshotReader.Read(bytes, result.SchemaHash);
        Assert.True(decoded.Success, decoded.Error?.Message);
        Assert.True(
            decoded.Snapshot!.Assets.TryGet(new AssetId(CompilerTestWorkspace.SpriteAssetId), out var descriptor)
        );
        Assert.NotNull(descriptor!.SpriteSheet);
        Assert.Equal(SpriteSheetDirections.Four, descriptor.SpriteSheet!.Directions);
        Assert.Equal(["idle", "walk"], [.. descriptor.SpriteSheet.Animations.Select(static clip => clip.Name)]);
        Assert.Equal([0, 3, 6, 9], [.. descriptor.SpriteSheet.Animations[0].FrameIndices]);
        Assert.Equal(8, descriptor.SpriteSheet.Animations[0].FrameTicks);
        Assert.Equal(2, descriptor.SpriteSheet.Animations[1].FramesPerDirection(SpriteSheetDirections.Four));

        var assets = CompilerTestWorkspace.ReadAssets(bytes, result.SchemaHash);
        Assert.NotNull(assets.Get(new AssetId(CompilerTestWorkspace.SpriteAssetId)).Descriptor.SpriteSheet);
    }

    /// <summary>An unsupported direction count is reported as an invalid value.</summary>
    [Fact]
    public void Compile_reports_an_invalid_sprite_sheet_direction_count()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            var manifest = files
                .Authoring["assets.json"]
                .Replace("\"kind\": \"animation\"", "\"kind\": \"spriteSheet\"", StringComparison.Ordinal);
            files.Authoring["assets.json"] = manifest.Replace(
                """
                "frames": [
                        { "x": 0, "y": 0, "width": 32, "height": 32, "durationTicks": 4 },
                        { "x": 32, "y": 0, "width": 32, "height": 32, "durationTicks": 6 }
                      ]
                """,
                """
                "frames": [
                        { "x": 0, "y": 0, "width": 32, "height": 32, "durationTicks": 4 },
                        { "x": 32, "y": 0, "width": 32, "height": 32, "durationTicks": 6 }
                      ],
                      "sheet": {
                        "directions": 3,
                        "animations": [
                          { "name": "idle", "frames": [0, 1], "loop": true }
                        ]
                      }
                """,
                StringComparison.Ordinal
            );
        });

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == CompileDiagnosticCodes.InvalidValue
            && diagnostic.Message.Contains("direction count 3", StringComparison.Ordinal)
        );
    }

    /// <summary>A frame index outside the sheet is reported as an invalid value.</summary>
    [Fact]
    public void Compile_reports_an_out_of_range_sprite_sheet_frame()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            var manifest = files
                .Authoring["assets.json"]
                .Replace("\"kind\": \"animation\"", "\"kind\": \"spriteSheet\"", StringComparison.Ordinal);
            files.Authoring["assets.json"] = manifest.Replace(
                """
                "frames": [
                        { "x": 0, "y": 0, "width": 32, "height": 32, "durationTicks": 4 },
                        { "x": 32, "y": 0, "width": 32, "height": 32, "durationTicks": 6 }
                      ]
                """,
                """
                "frames": [
                        { "x": 0, "y": 0, "width": 32, "height": 32, "durationTicks": 4 },
                        { "x": 32, "y": 0, "width": 32, "height": 32, "durationTicks": 6 }
                      ],
                      "sheet": {
                        "directions": 1,
                        "animations": [
                          { "name": "idle", "frames": [0, 4], "loop": true }
                        ]
                      }
                """,
                StringComparison.Ordinal
            );
        });

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == CompileDiagnosticCodes.InvalidValue
            && diagnostic.Message.Contains("frame 4", StringComparison.Ordinal)
        );
    }

    /// <summary>A sheet definition without an idle animation fails compilation.</summary>
    [Fact]
    public void Compile_requires_an_idle_sprite_sheet_animation()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            var root = JsonNode.Parse(files.Authoring["assets.json"])!.AsObject();
            var asset = root["assets"]!
                .AsArray()
                .Single(node => node!["id"]!.GetValue<string>() == CompilerTestWorkspace.SpriteAssetId.ToString("D"))!
                .AsObject();
            asset["kind"] = "spriteSheet";
            asset["sheet"] = new JsonObject
            {
                ["directions"] = 1,
                ["animations"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["name"] = "walk",
                        ["frames"] = new JsonArray(0, 1),
                        ["loop"] = true,
                    },
                },
            };
            files.Authoring["assets.json"] = root.ToJsonString();
        });

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == CompileDiagnosticCodes.InvalidValue
            && diagnostic.Message.Contains("idle", StringComparison.Ordinal)
        );
    }

    /// <summary>A sheet definition on a non-sheet asset kind fails compilation.</summary>
    [Fact]
    public void Compile_rejects_a_sheet_on_a_non_sheet_kind()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            var root = JsonNode.Parse(files.Authoring["assets.json"])!.AsObject();
            var asset = root["assets"]!
                .AsArray()
                .Single(node => node!["id"]!.GetValue<string>() == CompilerTestWorkspace.IconAssetId.ToString("D"))!
                .AsObject();
            asset["sheet"] = new JsonObject
            {
                ["directions"] = 1,
                ["animations"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["name"] = "idle",
                        ["frames"] = new JsonArray(0),
                        ["loop"] = true,
                    },
                },
            };
            files.Authoring["assets.json"] = root.ToJsonString();
        });

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == CompileDiagnosticCodes.InvalidValue
            && diagnostic.Message.Contains("cannot declare a sprite sheet definition", StringComparison.Ordinal)
        );
    }

    private static JsonArray BuildFrames(int columns, int rows, int width, int height, int durationTicks)
    {
        var frames = new JsonArray();
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                frames.Add(
                    new JsonObject
                    {
                        ["x"] = column * width,
                        ["y"] = row * height,
                        ["width"] = width,
                        ["height"] = height,
                        ["durationTicks"] = durationTicks,
                    }
                );
            }
        }

        return frames;
    }
}
