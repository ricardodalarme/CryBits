using System.Text.Json.Nodes;
using CryBits.Content.Pipeline;
using ModelContextProtocol.Client;
using static CryBits.Cli.Tests.ContentTestClient;

namespace CryBits.Cli.Tests.Mcp.Content;

/// <summary>Drives the content Make tools over MCP against real game folder copies.</summary>
public sealed class ContentToolsTests
{
    [Fact]
    public async Task A_missing_or_wrong_argument_is_named()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await ConnectAsync(ct);

        var missing = await CallErrorAsync(client, "create_project", [], ct);
        var wrong = await CallErrorAsync(
            client,
            "create_project",
            new() { ["path"] = new Dictionary<string, object?>() },
            ct
        );

        Assert.Contains("path", missing, StringComparison.Ordinal);
        Assert.Contains("Its arguments are: ", wrong, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_agent_creates_a_map_with_three_goblins_and_check_passes()
    {
        var ct = TestContext.Current.CancellationToken;
        var game = StarterCopy.Create();
        try
        {
            await using var client = await ConnectAsync(ct);
            await CallAsync(client, "open_project", new() { ["path"] = game }, ct);

            var assets = JsonNode
                .Parse(await CallAsync(client, "list_assets", new() { ["project"] = game }, ct))!
                .AsArray();
            var sprite = assets
                .Select(static node => node!.AsObject())
                .First(static node =>
                    node["path"]!.GetValue<string>().StartsWith("sprites/", StringComparison.Ordinal)
                )["id"]!.GetValue<string>();

            Assert.StartsWith(
                "localization/en/npc.goblin.name: saved",
                await CallAsync(
                    client,
                    "set_localization",
                    new()
                    {
                        ["project"] = game,
                        ["locale"] = "en",
                        ["key"] = "npc.goblin.name",
                        ["text"] = "Goblin",
                    },
                    ct
                ),
                StringComparison.Ordinal
            );

            var npcId = "11111111-2222-4333-8444-555555555555";
            var goblin = /*lang=json,strict*/
                """
                {
                  "id": "11111111-2222-4333-8444-555555555555",
                  "name": "npc.goblin.name",
                  "sprite": "%SPRITE%",
                  "behavior": "aggressive",
                  "stats": { "strength": 3, "endurance": 1, "intelligence": 0, "agility": 1, "will": 0 },
                  "vitals": { "hp": 20, "mp": 0, "maxHp": 20, "maxMp": 0 },
                  "aggroRangeTiles": 2,
                  "movementSpeed": 32,
                  "experienceReward": 10,
                  "drops": [],
                  "respawnSeconds": 10
                }
                """.Replace("%SPRITE%", sprite, StringComparison.Ordinal);
            var createdNpc = await CallAsync(
                client,
                "create_definition",
                new()
                {
                    ["project"] = game,
                    ["kind"] = "npc",
                    ["definition"] = goblin,
                },
                ct
            );
            Assert.StartsWith($"created npc/{npcId}", createdNpc, StringComparison.Ordinal);
            Assert.Contains("saved", createdNpc, StringComparison.Ordinal);

            var createdMap = await CallAsync(
                client,
                "create_map",
                new()
                {
                    ["project"] = game,
                    ["name"] = "Goblin cave",
                    ["width"] = 20,
                    ["height"] = 14,
                },
                ct
            );
            Assert.Contains("created map/", createdMap, StringComparison.Ordinal);
            var mapId = FirstLineId(createdMap, "created map/");

            foreach ((var x, var y) in new[] { (5, 5), (8, 6), (11, 7) })
            {
                var placed = await CallAsync(
                    client,
                    "place_npc",
                    new()
                    {
                        ["project"] = game,
                        ["map"] = mapId,
                        ["npc"] = npcId,
                        ["x"] = x,
                        ["y"] = y,
                    },
                    ct
                );
                Assert.Contains("saved", placed, StringComparison.Ordinal);
            }

            var check = await CallAsync(client, "check", new() { ["project"] = game }, ct);
            Assert.StartsWith("ok: no problems", check, StringComparison.Ordinal);

            var shown = await CallAsync(client, "show_map", new() { ["project"] = game, ["map"] = mapId }, ct);
            Assert.Contains("Goblin cave", shown, StringComparison.Ordinal);
            Assert.Equal(
                3,
                shown
                    .Split('\n')
                    .Where(static line => line.Contains('|', StringComparison.Ordinal))
                    .Sum(static line => line.Count(static character => character == 'N'))
            );
            Assert.Contains("Goblin", shown, StringComparison.Ordinal);
            Assert.Equal(3, CountOccurrences(shown, $"[{npcId}]"));

            var mapJson = JsonNode
                .Parse(await CallAsync(client, "read_map", new() { ["project"] = game, ["map"] = mapId }, ct))!
                .AsObject();
            Assert.Equal(3, mapJson["npcs"]!.AsArray().Count);
        }
        finally
        {
            Delete(game);
        }
    }

    [Fact]
    public async Task Definition_crud_find_uses_undo_and_validation_errors_are_readable()
    {
        var ct = TestContext.Current.CancellationToken;
        var game = StarterCopy.Create();
        try
        {
            await using var client = await ConnectAsync(ct);
            await CallAsync(client, "open_project", new() { ["path"] = game }, ct);

            var assets = JsonNode
                .Parse(await CallAsync(client, "list_assets", new() { ["project"] = game }, ct))!
                .AsArray();
            var icon = assets
                .Select(static node => node!.AsObject())
                .First(static node => node["path"]!.GetValue<string>() == "icons/gold.png")["id"]!.GetValue<string>();
            await CallAsync(
                client,
                "set_localization",
                new()
                {
                    ["project"] = game,
                    ["locale"] = "en",
                    ["key"] = "item.copper_coin.name",
                    ["text"] = "Copper coin",
                },
                ct
            );

            var itemId = "22222222-3333-4444-8555-666666666666";
            var itemFields = $$"""
                {
                  "id": "{{itemId}}",
                  "name": "item.copper_coin.name",
                  "icon": "{{icon}}",
                  "kind": "currency",
                  "stackable": true,
                  "maxStack": 50,
                  "price": 10,
                  "potionExperience": 0,
                  "modifiers": [],
                  "effects": []
                }
                """;
            var created = await CallAsync(
                client,
                "create_definition",
                new()
                {
                    ["project"] = game,
                    ["kind"] = "item",
                    ["definition"] = itemFields,
                },
                ct
            );
            Assert.Contains("saved", created, StringComparison.Ordinal);

            var read = JsonNode
                .Parse(
                    await CallAsync(
                        client,
                        "read_definition",
                        new()
                        {
                            ["project"] = game,
                            ["kind"] = "item",
                            ["id"] = itemId,
                        },
                        ct
                    )
                )!
                .AsObject();
            Assert.Equal(10, read["price"]!.GetValue<int>());
            Assert.Equal("item.copper_coin.name", read["name"]!.GetValue<string>());

            var changed = await CallAsync(
                client,
                "change_definition",
                new()
                {
                    ["project"] = game,
                    ["kind"] = "item",
                    ["id"] = itemId,
                    ["changes"] = /*lang=json,strict*/
                        """{ "price": 35 }""",
                },
                ct
            );
            Assert.Contains("item/" + itemId + ": saved", changed, StringComparison.Ordinal);
            Assert.Contains("\"price\": 35", changed, StringComparison.Ordinal);

            var undone = await CallAsync(client, "undo", new() { ["project"] = game, ["steps"] = 1 }, ct);
            Assert.Contains("saved", undone, StringComparison.Ordinal);
            var afterUndo = JsonNode
                .Parse(
                    await CallAsync(
                        client,
                        "read_definition",
                        new()
                        {
                            ["project"] = game,
                            ["kind"] = "item",
                            ["id"] = itemId,
                        },
                        ct
                    )
                )!
                .AsObject();
            Assert.Equal(10, afterUndo["price"]!.GetValue<int>());

            // An invalid price is staged with readable validation errors, not saved, and undo restores.
            var invalid = await CallAsync(
                client,
                "change_definition",
                new()
                {
                    ["project"] = game,
                    ["kind"] = "item",
                    ["id"] = itemId,
                    ["changes"] = /*lang=json,strict*/
                        """{ "price": -5 }""",
                },
                ct
            );
            Assert.Contains("staged, not saved", invalid, StringComparison.Ordinal);
            Assert.Contains("content.identity.invalid-limit", invalid, StringComparison.Ordinal);
            Assert.Contains("price", invalid, StringComparison.Ordinal);
            var badCheck = await CallAsync(client, "check", new() { ["project"] = game }, ct);
            Assert.DoesNotContain("ok:", badCheck, StringComparison.Ordinal);
            Assert.Contains("content.identity.invalid-limit", badCheck, StringComparison.Ordinal);
            await CallAsync(client, "undo", new() { ["project"] = game, ["steps"] = 1 }, ct);
            Assert.StartsWith(
                "ok:",
                await CallAsync(client, "check", new() { ["project"] = game }, ct),
                StringComparison.Ordinal
            );

            // A shop references the item; find_uses reports it and delete works after removing the shop.
            await CallAsync(
                client,
                "set_localization",
                new()
                {
                    ["project"] = game,
                    ["locale"] = "en",
                    ["key"] = "shop.copper.name",
                    ["text"] = "Copper stall",
                },
                ct
            );
            var shopId = "33333333-4444-4555-8666-777777777777";
            var shopFields = $$"""
                {
                  "id": "{{shopId}}",
                  "name": "shop.copper.name",
                  "items": [ { "item": "{{itemId}}", "buyPrice": 12, "sellPrice": 6 } ]
                }
                """;
            var createdShop = await CallAsync(
                client,
                "create_definition",
                new()
                {
                    ["project"] = game,
                    ["kind"] = "shop",
                    ["definition"] = shopFields,
                },
                ct
            );
            Assert.Contains("saved", createdShop, StringComparison.Ordinal);

            var uses = JsonNode
                .Parse(
                    await CallAsync(
                        client,
                        "find_uses",
                        new()
                        {
                            ["project"] = game,
                            ["kind"] = "item",
                            ["target"] = itemId,
                        },
                        ct
                    )
                )!
                .AsArray();
            Assert.Contains(uses.Select(static node => node!["source"]!.GetValue<string>()), source =>
                source == $"shop/{shopId}.items[0].item"
            );

            Assert.Contains(
                "saved",
                await CallAsync(
                    client,
                    "delete_definition",
                    new()
                    {
                        ["project"] = game,
                        ["kind"] = "shop",
                        ["id"] = shopId,
                    },
                    ct
                ),
                StringComparison.Ordinal
            );
            Assert.Contains(
                "saved",
                await CallAsync(
                    client,
                    "delete_definition",
                    new()
                    {
                        ["project"] = game,
                        ["kind"] = "item",
                        ["id"] = itemId,
                    },
                    ct
                ),
                StringComparison.Ordinal
            );
            var missing = await CallErrorAsync(
                client,
                "read_definition",
                new()
                {
                    ["project"] = game,
                    ["kind"] = "item",
                    ["id"] = itemId,
                },
                ct
            );
            Assert.Contains("content.definition.not-found", missing, StringComparison.Ordinal);
            Assert.StartsWith(
                "ok:",
                await CallAsync(client, "check", new() { ["project"] = game }, ct),
                StringComparison.Ordinal
            );
        }
        finally
        {
            Delete(game);
        }
    }

    [Fact]
    public async Task Paths_outside_the_project_cannot_be_read_or_changed()
    {
        var ct = TestContext.Current.CancellationToken;
        var game = StarterCopy.Create();
        var outsideFolder = Directory.CreateTempSubdirectory("crybits-outside-").FullName;
        var outside = Path.Combine(outsideFolder, "secret.json");
        const string Secret = /*lang=json,strict*/
            """{"secret":"do not read or change"}""";
        File.WriteAllText(outside, Secret);
        try
        {
            await using var client = await ConnectAsync(ct);
            await CallAsync(client, "open_project", new() { ["path"] = game }, ct);

            var traversal = Assert.Throws<ContentToolException>(() =>
                ContentPaths.ResolveInsideProject(game, "../secret.json")
            );
            Assert.Equal("content.path.outside-project", traversal.Code);
            var absolute = Assert.Throws<ContentToolException>(() => ContentPaths.ResolveInsideProject(game, outside));
            Assert.Equal("content.path.outside-project", absolute.Code);

            var link = Path.Combine(game, "maps", "escape.json");
            File.CreateSymbolicLink(link, outside);
            var symlink = Assert.Throws<ContentToolException>(() =>
                ContentPaths.ResolveInsideProject(game, "maps/escape.json")
            );
            Assert.Contains("symbolic link", symlink.Message, StringComparison.Ordinal);

            var locale = await CallErrorAsync(
                client,
                "set_localization",
                new()
                {
                    ["project"] = game,
                    ["locale"] = "../../escape",
                    ["key"] = "item.escape.name",
                    ["text"] = "Escape",
                },
                ct
            );
            Assert.Contains("content.locale.invalid", locale, StringComparison.Ordinal);

            Assert.Equal(Secret, File.ReadAllText(outside));
            Assert.Empty(Directory.GetFiles(game, "*.tmp", SearchOption.AllDirectories));
        }
        finally
        {
            Delete(game);
            Delete(outsideFolder);
        }
    }

    [Fact]
    public async Task Two_projects_work_concurrently_and_tools_list_includes_content_and_play_tools()
    {
        var ct = TestContext.Current.CancellationToken;
        var first = StarterCopy.Create();
        var second = StarterCopy.Create();
        try
        {
            await using var leftClient = await ConnectAsync(ct);
            await using var rightClient = await ConnectAsync(ct);
            var tools = await leftClient.ListToolsAsync(cancellationToken: ct);
            var names = tools.Select(static tool => tool.Name).ToHashSet(StringComparer.Ordinal);
            foreach (
                var expected in new[]
                {
                    "create_project",
                    "open_project",
                    "list_definitions",
                    "create_definition",
                    "change_definition",
                    "delete_definition",
                    "find_uses",
                    "check",
                    "undo",
                    "describe_fields",
                    "create_map",
                    "paint_area",
                    "place_npc",
                    "show_map",
                    "start_game",
                    "observe",
                }
            )
            {
                Assert.Contains(expected, names);
            }

            var left = Task.Run(
                async () =>
                {
                    await CallAsync(leftClient, "open_project", new() { ["path"] = first }, ct);
                    var created = await CallAsync(
                        leftClient,
                        "create_map",
                        new()
                        {
                            ["project"] = first,
                            ["name"] = "Left meadow",
                            ["width"] = 12,
                            ["height"] = 10,
                        },
                        ct
                    );
                    return FirstLineId(created, "created map/");
                },
                ct
            );
            var right = Task.Run(
                async () =>
                {
                    await CallAsync(rightClient, "open_project", new() { ["path"] = second }, ct);
                    var created = await CallAsync(
                        rightClient,
                        "create_map",
                        new()
                        {
                            ["project"] = second,
                            ["name"] = "Right meadow",
                            ["width"] = 14,
                            ["height"] = 9,
                        },
                        ct
                    );
                    return FirstLineId(created, "created map/");
                },
                ct
            );

            await Task.WhenAll(left, right);
            Assert.NotEqual(left.Result, right.Result);

            var firstMaps = JsonNode
                .Parse(await CallAsync(leftClient, "list_maps", new() { ["project"] = first }, ct))!
                .AsArray();
            var secondMaps = JsonNode
                .Parse(await CallAsync(rightClient, "list_maps", new() { ["project"] = second }, ct))!
                .AsArray();
            Assert.Contains(firstMaps.Select(static node => node!["id"]!.GetValue<string>()), id => id == left.Result);
            Assert.Contains(secondMaps.Select(static node => node!["id"]!.GetValue<string>()), id =>
                id == right.Result
            );
            Assert.DoesNotContain(firstMaps.Select(static node => node!["id"]!.GetValue<string>()), id =>
                id == right.Result
            );
        }
        finally
        {
            Delete(first);
            Delete(second);
        }
    }

    [Fact]
    public async Task Dotnet_run_mcp_lists_the_content_tools()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = FindRoot();
        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Command = "dotnet",
                Arguments = ["run", "--project", "src/CryBits.Cli", "-c", "Debug", "--no-build", "--", "mcp"],
                WorkingDirectory = root,
            }
        );
        await using var client = await McpClient.CreateAsync(transport, cancellationToken: ct);
        var tools = await client.ListToolsAsync(cancellationToken: ct);
        var names = tools.Select(static tool => tool.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("create_map", names);
        Assert.Contains("check", names);
        Assert.Contains("paint_area", names);
        Assert.Contains("start_game", names);
    }

    [Fact]
    public async Task Map_layers_are_added_changed_and_removed()
    {
        var ct = TestContext.Current.CancellationToken;
        var game = StarterCopy.Create();
        try
        {
            await using var client = await ConnectAsync(ct);
            await CallAsync(client, "open_project", new() { ["path"] = game }, ct);
            var mapId = FirstLineId(
                await CallAsync(client, "create_map", new() { ["project"] = game, ["name"] = "Garden" }, ct),
                "created map/"
            );
            async Task<string> Layers() =>
                (await CallAsync(client, "show_map", new() { ["project"] = game, ["map"] = mapId }, ct))
                    .Split('\n')
                    .Single(static line => line.StartsWith("layers", StringComparison.Ordinal))
                    .TrimEnd();

            await CallAsync(
                client,
                "add_map_layer",
                new()
                {
                    ["project"] = game,
                    ["map"] = mapId,
                    ["name"] = "Roof",
                    ["kind"] = "fringe",
                },
                ct
            );
            await CallAsync(
                client,
                "change_map_layer",
                new()
                {
                    ["project"] = game,
                    ["map"] = mapId,
                    ["layer"] = "Roof",
                    ["name"] = "Shade",
                    ["move"] = "down",
                },
                ct
            );
            Assert.Equal("layers, bottom to top: Ground (ground), Shade (fringe), Fringe (fringe)", await Layers());

            await CallAsync(
                client,
                "remove_map_layer",
                new()
                {
                    ["project"] = game,
                    ["map"] = mapId,
                    ["layer"] = "Shade",
                },
                ct
            );
            Assert.Equal("layers, bottom to top: Ground (ground), Fringe (fringe)", await Layers());
        }
        finally
        {
            TestFolders.Delete(game);
        }
    }

    [Fact]
    public async Task Map_painting_autotiles_and_show_map_work()
    {
        var ct = TestContext.Current.CancellationToken;
        var game = StarterCopy.Create();
        try
        {
            await using var client = await ConnectAsync(ct);
            await CallAsync(client, "open_project", new() { ["path"] = game }, ct);
            var mapId = FirstLineId(
                await CallAsync(
                    client,
                    "create_map",
                    new()
                    {
                        ["project"] = game,
                        ["name"] = "Water garden",
                        ["width"] = 14,
                        ["height"] = 10,
                    },
                    ct
                ),
                "created map/"
            );

            const string NatureTileset = "b66db0c5-7af4-59e9-9423-6ebab29262dd";
            const string WaterTileset = "11a2c02b-b666-5225-bbfe-54e96aaf386b";
            var plain = await CallAsync(
                client,
                "paint_area",
                new()
                {
                    ["project"] = game,
                    ["map"] = mapId,
                    ["x"] = 0,
                    ["y"] = 0,
                    ["width"] = 14,
                    ["height"] = 10,
                    ["tileset"] = NatureTileset,
                    ["layer"] = "Ground",
                    ["tile"] = 0,
                },
                ct
            );
            Assert.Contains("saved", plain, StringComparison.Ordinal);

            var autotile = await CallAsync(
                client,
                "paint_area",
                new()
                {
                    ["project"] = game,
                    ["map"] = mapId,
                    ["x"] = 2,
                    ["y"] = 2,
                    ["width"] = 2,
                    ["height"] = 2,
                    ["tileset"] = WaterTileset,
                    ["layer"] = "Ground",
                    ["autotile"] = "water",
                },
                ct
            );
            Assert.Contains("saved", autotile, StringComparison.Ordinal);
            Assert.StartsWith(
                "ok:",
                await CallAsync(client, "check", new() { ["project"] = game }, ct),
                StringComparison.Ordinal
            );

            var map = JsonNode
                .Parse(await CallAsync(client, "read_map", new() { ["project"] = game, ["map"] = mapId }, ct))!
                .AsObject();
            var palette = map["assetPalette"]!.AsArray();
            Assert.Equal(3, palette.Count);
            Assert.Equal(Guid.Empty.ToString("D"), palette[0]!.GetValue<string>());
            Assert.NotEmpty(map["chunks"]!.AsArray());

            var chunk = map["chunks"]!.AsArray()[0]!.AsObject();
            var sourceX = chunk["tiles"]!["1"]!["sourceX"]!
                .AsArray()
                .Select(static node => node!.GetValue<int>())
                .ToArray();
            var sourceY = chunk["tiles"]!["1"]!["sourceY"]!
                .AsArray()
                .Select(static node => node!.GetValue<int>())
                .ToArray();
            var autotilePairs = new[] { (2, 2), (3, 2), (2, 3), (3, 3) }
                .Select(pair => (X: sourceX[pair.Item2 * 32 + pair.Item1], Y: sourceY[pair.Item2 * 32 + pair.Item1]))
                .ToArray();
            Assert.Equal(4, autotilePairs.Distinct().Count());

            Assert.Contains(
                "saved",
                await CallAsync(
                    client,
                    "place_spawn",
                    new()
                    {
                        ["project"] = game,
                        ["map"] = mapId,
                        ["x"] = 1,
                        ["y"] = 1,
                        ["kind"] = "player",
                        ["facing"] = "down",
                    },
                    ct
                ),
                StringComparison.Ordinal
            );
            Assert.Contains(
                "saved",
                await CallAsync(
                    client,
                    "place_warp",
                    new()
                    {
                        ["project"] = game,
                        ["map"] = mapId,
                        ["x"] = 4,
                        ["y"] = 4,
                        ["targetMap"] = "db9435c7-ef10-5a47-90c7-5de774dbf274",
                        ["targetX"] = 19,
                        ["targetY"] = 16,
                        ["facing"] = "up",
                    },
                    ct
                ),
                StringComparison.Ordinal
            );
            Assert.StartsWith(
                "ok:",
                await CallAsync(client, "check", new() { ["project"] = game }, ct),
                StringComparison.Ordinal
            );
            var withThings = JsonNode
                .Parse(await CallAsync(client, "read_map", new() { ["project"] = game, ["map"] = mapId }, ct))!
                .AsObject();
            Assert.Single(withThings["spawns"]!.AsArray());
            Assert.Single(withThings["warps"]!.AsArray());

            var shown = await CallAsync(
                client,
                "show_map",
                new()
                {
                    ["project"] = game,
                    ["map"] = mapId,
                    ["x"] = 1,
                    ["y"] = 1,
                    ["width"] = 4,
                    ["height"] = 4,
                },
                ct
            );
            Assert.Contains("showing 4x4 at 1,1", shown, StringComparison.Ordinal);
            Assert.Contains("|P...|", shown, StringComparison.Ordinal);
            Assert.Contains("|....|", shown, StringComparison.Ordinal);
        }
        finally
        {
            Delete(game);
        }
    }

    [Fact]
    public async Task Paint_area_works_on_the_sample_village_and_the_check_stays_clean()
    {
        var ct = TestContext.Current.CancellationToken;
        var game = StarterCopy.Create();
        try
        {
            await using var client = await ConnectAsync(ct);
            await CallAsync(client, "open_project", new() { ["path"] = game }, ct);
            const string Village = "db9435c7-ef10-5a47-90c7-5de774dbf274";
            const string NatureTileset = "b66db0c5-7af4-59e9-9423-6ebab29262dd";

            var painted = await CallAsync(
                client,
                "paint_area",
                new()
                {
                    ["project"] = game,
                    ["map"] = Village,
                    ["x"] = 1,
                    ["y"] = 1,
                    ["width"] = 3,
                    ["height"] = 3,
                    ["tileset"] = NatureTileset,
                    ["layer"] = "Ground",
                    ["tile"] = 0,
                },
                ct
            );
            Assert.Contains("saved", painted, StringComparison.Ordinal);

            Assert.StartsWith(
                "ok:",
                await CallAsync(client, "check", new() { ["project"] = game }, ct),
                StringComparison.Ordinal
            );
            var map = JsonNode
                .Parse(await CallAsync(client, "read_map", new() { ["project"] = game, ["map"] = Village }, ct))!
                .AsObject();
            var palette = map["assetPalette"]!.AsArray();
            Assert.Equal(6, palette.Count);
            Assert.Equal(Guid.Empty.ToString("D"), palette[0]!.GetValue<string>());
        }
        finally
        {
            Delete(game);
        }
    }

    [Fact]
    public async Task Create_map_and_paint_area_keep_palette_slot_zero_blank_and_unpainted_cells_empty()
    {
        var ct = TestContext.Current.CancellationToken;
        var game = StarterCopy.Create();
        try
        {
            await using var client = await ConnectAsync(ct);
            await CallAsync(client, "open_project", new() { ["path"] = game }, ct);
            var mapId = FirstLineId(
                await CallAsync(
                    client,
                    "create_map",
                    new()
                    {
                        ["project"] = game,
                        ["name"] = "Blank slot map",
                        ["width"] = 4,
                        ["height"] = 4,
                    },
                    ct
                ),
                "created map/"
            );

            var empty = JsonNode
                .Parse(await CallAsync(client, "read_map", new() { ["project"] = game, ["map"] = mapId }, ct))!
                .AsObject();
            var initialPalette = empty["assetPalette"]!.AsArray();
            Assert.Single(initialPalette);
            Assert.Equal(Guid.Empty.ToString("D"), initialPalette[0]!.GetValue<string>());

            const string NatureTileset = "b66db0c5-7af4-59e9-9423-6ebab29262dd";
            var painted = await CallAsync(
                client,
                "paint_area",
                new()
                {
                    ["project"] = game,
                    ["map"] = mapId,
                    ["x"] = 0,
                    ["y"] = 0,
                    ["width"] = 1,
                    ["height"] = 1,
                    ["tileset"] = NatureTileset,
                    ["layer"] = "Ground",
                    ["tile"] = 0,
                },
                ct
            );
            Assert.Contains("saved", painted, StringComparison.Ordinal);

            var map = JsonNode
                .Parse(await CallAsync(client, "read_map", new() { ["project"] = game, ["map"] = mapId }, ct))!
                .AsObject();
            var palette = map["assetPalette"]!.AsArray();
            Assert.Equal(2, palette.Count);
            Assert.Equal(Guid.Empty.ToString("D"), palette[0]!.GetValue<string>());
            Assert.NotEqual(Guid.Empty.ToString("D"), palette[1]!.GetValue<string>());
            var chunk = Assert.Single(map["chunks"]!.AsArray())!.AsObject();
            var assetIndex = chunk["tiles"]!["1"]!["assetIndex"]!.AsArray();
            Assert.Equal(1, assetIndex[0]!.GetValue<int>());
            Assert.Equal(0, assetIndex[1]!.GetValue<int>());
            Assert.Equal(0, chunk["tiles"]!["1"]!["sourceX"]!.AsArray()[1]!.GetValue<int>());
        }
        finally
        {
            Delete(game);
        }
    }

    [Fact]
    public async Task Create_map_with_tileset_reserves_blank_palette_slot_zero()
    {
        var ct = TestContext.Current.CancellationToken;
        var game = StarterCopy.Create();
        try
        {
            await using var client = await ConnectAsync(ct);
            await CallAsync(client, "open_project", new() { ["path"] = game }, ct);
            const string NatureTileset = "b66db0c5-7af4-59e9-9423-6ebab29262dd";
            var created = await CallAsync(
                client,
                "create_map",
                new()
                {
                    ["project"] = game,
                    ["name"] = "Seeded meadow",
                    ["width"] = 3,
                    ["height"] = 3,
                    ["tileset"] = NatureTileset,
                },
                ct
            );
            var mapId = FirstLineId(created, "created map/");

            var map = JsonNode
                .Parse(await CallAsync(client, "read_map", new() { ["project"] = game, ["map"] = mapId }, ct))!
                .AsObject();
            var palette = map["assetPalette"]!.AsArray();
            Assert.Equal(2, palette.Count);
            Assert.Equal(Guid.Empty.ToString("D"), palette[0]!.GetValue<string>());
            Assert.NotEqual(Guid.Empty.ToString("D"), palette[1]!.GetValue<string>());
        }
        finally
        {
            Delete(game);
        }
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        for (var index = 0; (index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0; index += value.Length)
        {
            count++;
        }

        return count;
    }
}
