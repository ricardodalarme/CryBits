using System.Text.Json.Nodes;
using CryBits.Content.Definitions;
using CryBits.Content.Reading;
using CryBits.Content.Validation;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>Authoring, compiling, and reading back layered looks and equipment appearance.</summary>
public sealed class LookCompilationTests
{
    private static readonly Guid LookId = Guid.Parse("c1000000-0000-4000-8000-000000000001");
    private static readonly Guid LayerAssetId = Guid.Parse("66666666-0000-0000-0000-0000000000c1");

    /// <summary>Looks and equipment appearance compile into the bundle and decode back.</summary>
    [Fact]
    public void Compile_preserves_looks_and_item_appearance()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            var assets = JsonNode.Parse(files.Authoring["assets.json"])!.AsObject();
            assets["assets"]!
                .AsArray()
                .Add(
                    new JsonObject
                    {
                        ["id"] = LayerAssetId.ToString("D"),
                        ["kind"] = "spriteSheet",
                        ["path"] = "textures/sprite.png",
                        ["pivotX"] = 8,
                        ["pivotY"] = 10,
                        ["frames"] = new JsonArray
                        {
                            new JsonObject
                            {
                                ["x"] = 0,
                                ["y"] = 0,
                                ["width"] = 32,
                                ["height"] = 32,
                                ["durationTicks"] = 4,
                            },
                            new JsonObject
                            {
                                ["x"] = 32,
                                ["y"] = 0,
                                ["width"] = 32,
                                ["height"] = 32,
                                ["durationTicks"] = 6,
                            },
                        },
                        ["sheet"] = new JsonObject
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
                        },
                    }
                );
            files.Authoring["assets.json"] = assets.ToJsonString();

            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            definitions["classes"]![0]!.AsObject()["looks"] = JsonNode.Parse(
                $$"""
                [
                  {
                    "id": "{{LookId}}",
                    "name": "class.warrior.name",
                    "layers": [
                      { "role": "body", "sheet": "{{LayerAssetId}}", "order": 0 },
                      {
                        "role": "hair",
                        "sheet": "{{LayerAssetId}}",
                        "order": 10,
                        "tint": "#FF8C5A",
                        "directionOrder": [-1, 10, 10, 10]
                      }
                    ]
                  }
                ]
                """
            )!;
            definitions["items"]![0]!.AsObject()["appearance"] = JsonNode.Parse(
                $$"""
                {
                  "hideRoles": ["hair"],
                  "addLayers": [
                    {
                      "role": "weapon",
                      "sheet": "{{LayerAssetId}}",
                      "order": 20,
                      "directionOrder": [-1, 20, 20, 20]
                    }
                  ]
                }
                """
            )!;
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();
        });

        var (bytes, result) = workspace.CompileToBytes();

        Assert.True(result.Success);
        var decoded = ContentBundleSnapshotReader.Read(bytes, result.SchemaHash);
        Assert.True(decoded.Success, decoded.Error?.Message);
        var definitionsRead = decoded.Snapshot!.Definitions;

        var classDefinition = Assert.Single(definitionsRead.Classes.Items);
        var look = Assert.Single(classDefinition.Looks);
        Assert.Equal(LookId, look.Id.Value);
        Assert.Equal(2, look.Layers.Length);
        Assert.Equal(LookLayerRole.Body, look.Layers[0].Role);
        Assert.Equal(new AssetId(LayerAssetId), look.Layers[0].Sheet);
        Assert.Null(look.Layers[0].Tint);
        Assert.Equal(LookLayerRole.Hair, look.Layers[1].Role);
        Assert.Equal(new LookTint(255, 140, 90, 255), look.Layers[1].Tint);
        Assert.Equal([-1, 10, 10, 10], [.. look.Layers[1].DirectionOrder]);
        Assert.Equal(-1, look.Layers[1].OrderFor(Core.Math.Direction.Up));
        Assert.Equal(10, look.Layers[1].OrderFor(Core.Math.Direction.Down));

        var item = Assert.Single(definitionsRead.Items.Items);
        Assert.NotNull(item.Appearance);
        Assert.Equal([LookLayerRole.Hair], item.Appearance!.HideRoles.ToArray());
        var weapon = Assert.Single(item.Appearance.AddLayers);
        Assert.Equal(LookLayerRole.Weapon, weapon.Role);
        Assert.Equal(20, weapon.Order);
    }

    /// <summary>A look layer that names a missing sheet is reported against the class.</summary>
    [Fact]
    public void Compile_reports_a_missing_look_layer_sheet()
    {
        var missing = Guid.Parse("ffffffff-0000-4000-8000-000000000099");
        using var workspace = CompilerTestWorkspace.Create(files =>
        {
            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            definitions["classes"]![0]!.AsObject()["looks"] = JsonNode.Parse(
                $$"""
                [
                  {
                    "id": "{{LookId}}",
                    "name": "class.warrior.name",
                    "layers": [
                      { "role": "body", "sheet": "{{missing}}" }
                    ]
                  }
                ]
                """
            )!;
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();
        });

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic =>
            diagnostic.Code == "content.reference.missing-asset"
            && diagnostic.Message.Contains(missing.ToString("D"), StringComparison.Ordinal)
        );
    }

    /// <summary>A look layer must use a sprite sheet asset, not a plain texture.</summary>
    [Fact]
    public void Compile_rejects_a_look_layer_that_is_not_a_sprite_sheet()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            definitions["classes"]![0]!.AsObject()["looks"] = JsonNode.Parse(
                $$"""
                [
                  {
                    "id": "{{LookId}}",
                    "name": "class.warrior.name",
                    "layers": [
                      { "role": "body", "sheet": "{{CompilerTestWorkspace.IconAssetId}}" }
                    ]
                  }
                ]
                """
            )!;
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();
        });

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == ValidationCodes.InvalidLook
            && diagnostic.Message.Contains("sprite sheet", StringComparison.Ordinal)
        );
    }

    /// <summary>A class look with no layers is reported.</summary>
    [Fact]
    public void Compile_rejects_a_look_without_layers()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            definitions["classes"]![0]!.AsObject()["looks"] = JsonNode.Parse(
                $$"""
                [
                  {
                    "id": "{{LookId}}",
                    "name": "class.warrior.name",
                    "layers": []
                  }
                ]
                """
            )!;
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();
        });

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == ValidationCodes.InvalidLook
            && diagnostic.Message.Contains("no layers", StringComparison.Ordinal)
        );
    }
}
