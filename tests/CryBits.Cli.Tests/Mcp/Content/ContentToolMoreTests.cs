using System.Text;
using System.Text.Json.Nodes;
using CryBits.Cli.Mcp.Content;
using CryBits.Content.Pipeline;
using CryBits.Content.Pipeline.Folders;
using ModelContextProtocol;

namespace CryBits.Cli.Tests.Mcp.Content;

/// <summary>Further content tool coverage: templates, rules, manifest parsing and project session locks.</summary>
public sealed class ContentToolMoreTests
{
    [Fact]
    public async Task Create_project_writes_empty_and_starter_projects_and_refuses_nonempty()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("crybits-mcp-create-").FullName;
        try
        {
            await using var client = await ContentTestClient.ConnectAsync(ct);
            var empty = Path.Combine(root, "empty-game");
            var createdEmpty = await ContentTestClient.CallAsync(
                client,
                "create_project",
                new() { ["path"] = empty, ["template"] = "empty" },
                ct
            );
            Assert.Contains("created project", createdEmpty, StringComparison.Ordinal);
            Assert.StartsWith(
                "ok:",
                await ContentTestClient.CallAsync(client, "check", new() { ["project"] = empty }, ct),
                StringComparison.Ordinal
            );
            Assert.True(File.Exists(Path.Combine(empty, "rules.json")));

            var createdStarter = await ContentTestClient.CallAsync(
                client,
                "create_project",
                new() { ["path"] = Path.Combine(root, "starter-game"), ["template"] = "starter" },
                ct
            );
            Assert.Contains("created project", createdStarter, StringComparison.Ordinal);
            Assert.StartsWith(
                "ok:",
                await ContentTestClient.CallAsync(
                    client,
                    "check",
                    new() { ["project"] = Path.Combine(root, "starter-game") },
                    ct
                ),
                StringComparison.Ordinal
            );

            var repeated = await ContentTestClient.CallErrorAsync(
                client,
                "create_project",
                new() { ["path"] = empty, ["template"] = "empty" },
                ct
            );
            Assert.Contains("project", repeated, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            ContentTestClient.Delete(root);
        }
    }

    [Fact]
    public async Task Rules_localization_tools_and_describe_fields_work()
    {
        var ct = TestContext.Current.CancellationToken;
        var game = ContentTestClient.StarterCopy.Create();
        try
        {
            await using var client = await ContentTestClient.ConnectAsync(ct);
            await ContentTestClient.CallAsync(client, "open_project", new() { ["path"] = game }, ct);

            var rules = JsonNode
                .Parse(await ContentTestClient.CallAsync(client, "read_rules", new() { ["project"] = game }, ct))!
                .AsObject();
            Assert.Equal(10, rules["combat"]!["baseDamage"]!.GetValue<int>());
            Assert.Equal("en", rules["fallbackLocale"]!.GetValue<string>());

            var changed = await ContentTestClient.CallAsync(
                client,
                "change_rules",
                new()
                {
                    ["project"] = game,
                    ["changes"] = /*lang=json,strict*/
                        """{ "combat": { "baseDamage": 12 } }""",
                },
                ct
            );
            Assert.Contains("rules: saved", changed, StringComparison.Ordinal);
            Assert.Contains("\"baseDamage\": 12", changed, StringComparison.Ordinal);
            var after = JsonNode
                .Parse(await ContentTestClient.CallAsync(client, "read_rules", new() { ["project"] = game }, ct))!
                .AsObject();
            Assert.Equal(12, after["combat"]!["baseDamage"]!.GetValue<int>());
            await ContentTestClient.CallAsync(client, "undo", new() { ["project"] = game }, ct);
            var undone = JsonNode
                .Parse(await ContentTestClient.CallAsync(client, "read_rules", new() { ["project"] = game }, ct))!
                .AsObject();
            Assert.Equal(10, undone["combat"]!["baseDamage"]!.GetValue<int>());
            await ContentTestClient.CallAsync(
                client,
                "change_rules",
                new()
                {
                    ["project"] = game,
                    ["changes"] = /*lang=json,strict*/
                        """{ "combat": { "baseDamage": 13 } }""",
                },
                ct
            );
            var reverted = await ContentTestClient.CallAsync(client, "revert_all", new() { ["project"] = game }, ct);
            Assert.Contains("saved", reverted, StringComparison.Ordinal);
            var reset = JsonNode
                .Parse(await ContentTestClient.CallAsync(client, "read_rules", new() { ["project"] = game }, ct))!
                .AsObject();
            Assert.Equal(10, reset["combat"]!["baseDamage"]!.GetValue<int>());

            Assert.Equal(
                "Health potion",
                await ContentTestClient.CallAsync(
                    client,
                    "read_localization",
                    new()
                    {
                        ["project"] = game,
                        ["locale"] = "en",
                        ["key"] = "item.health_potion.name",
                    },
                    ct
                )
            );
            var deleted = await ContentTestClient.CallAsync(
                client,
                "delete_localization",
                new()
                {
                    ["project"] = game,
                    ["locale"] = "en",
                    ["key"] = "item.health_potion.description",
                },
                ct
            );
            Assert.Contains("saved", deleted, StringComparison.Ordinal);
            var bad = await ContentTestClient.CallAsync(client, "check", new() { ["project"] = game }, ct);
            Assert.Contains("content.localization.missing-key", bad, StringComparison.Ordinal);
            await ContentTestClient.CallAsync(client, "undo", new() { ["project"] = game }, ct);
            Assert.StartsWith(
                "ok:",
                await ContentTestClient.CallAsync(client, "check", new() { ["project"] = game }, ct),
                StringComparison.Ordinal
            );

            var itemFields = await ContentTestClient.CallAsync(
                client,
                "describe_fields",
                new() { ["kind"] = "item" },
                ct
            );
            Assert.Contains("price", itemFields, StringComparison.Ordinal);
            Assert.Contains("required", itemFields, StringComparison.Ordinal);
            Assert.Contains("one of:", itemFields, StringComparison.Ordinal);
            var mapFields = await ContentTestClient.CallAsync(
                client,
                "describe_fields",
                new() { ["kind"] = "map" },
                ct
            );
            Assert.Contains("bounds", mapFields, StringComparison.Ordinal);
        }
        finally
        {
            ContentTestClient.Delete(game);
        }
    }

    [Fact]
    public async Task Content_session_runs_different_projects_at_once_and_serializes_the_same_project()
    {
        var ct = TestContext.Current.CancellationToken;
        var first = ContentTestClient.StarterCopy.Create();
        var second = Directory.CreateTempSubdirectory("crybits-session-second-").FullName;
        try
        {
            ProjectFolder.CreateEmpty(second);
            var session = new ContentSession();
            using var barrier = new Barrier(2);
            bool BothAtBarrier() => barrier.SignalAndWait(TimeSpan.FromSeconds(5));

            var left = Task.Run(
                () =>
                    session.WithProjectAsync(
                        first,
                        project =>
                        {
                            Assert.True(BothAtBarrier());
                            return project.Root;
                        },
                        ct
                    ),
                ct
            );
            var right = Task.Run(
                () =>
                    session.WithProjectAsync(
                        second,
                        project =>
                        {
                            Assert.True(BothAtBarrier());
                            return project.Root;
                        },
                        ct
                    ),
                ct
            );
            await Task.WhenAll(left, right);
            Assert.NotEqual(left.Result, right.Result);

            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var blocked = Task.Run(
                () =>
                    session.WithProjectAsync(
                        first,
                        _ =>
                        {
                            entered.Set();
                            Assert.True(release.Wait(TimeSpan.FromSeconds(5), ct));
                            return 1;
                        },
                        ct
                    ),
                ct
            );
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5), ct));
            var secondEntered = false;
            var waiting = Task.Run(
                () =>
                    session.WithProjectAsync(
                        first,
                        _ =>
                        {
                            secondEntered = true;
                            return 2;
                        },
                        ct
                    ),
                ct
            );
            await Task.Delay(150, ct);
            Assert.False(secondEntered);
            release.Set();
            await Task.WhenAll(blocked, waiting);
            Assert.True(secondEntered);
        }
        finally
        {
            ContentTestClient.Delete(first);
            ContentTestClient.Delete(second);
        }
    }

    [Fact]
    public async Task Describe_fields_refuses_a_project_path_that_is_not_open()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("crybits-not-open-").FullName;
        try
        {
            var modules = Directory.CreateDirectory(Path.Combine(root, "modules")).FullName;
            File.WriteAllText(Path.Combine(root, "rules.json"), "{}");
            File.Copy(typeof(ContentToolMoreTests).Assembly.Location, Path.Combine(modules, "probe.dll"));

            await using var client = await ContentTestClient.ConnectAsync(ct);
            var error = await ContentTestClient.CallErrorAsync(
                client,
                "describe_fields",
                new() { ["kind"] = "probe", ["project"] = root },
                ct
            );
            Assert.Contains("content.project.not-open", error, StringComparison.Ordinal);
        }
        finally
        {
            ContentTestClient.Delete(root);
        }
    }

    [Fact]
    public async Task External_change_reopens_the_project_after_a_conflict()
    {
        var ct = TestContext.Current.CancellationToken;
        var game = ContentTestClient.StarterCopy.Create();
        try
        {
            await using var client = await ContentTestClient.ConnectAsync(ct);
            await ContentTestClient.CallAsync(client, "open_project", new() { ["path"] = game }, ct);
            var file = Path.Combine(game, "definitions", "items", "consumables.json");
            File.AppendAllText(file, "\n");
            const string ItemId = "3f3fbc82-1cc1-57c1-8981-958a3893510d";

            var conflict = await ContentTestClient.CallErrorAsync(
                client,
                "change_definition",
                new()
                {
                    ["project"] = game,
                    ["kind"] = "item",
                    ["id"] = ItemId,
                    ["changes"] = /*lang=json,strict*/
                        """{ "price": 40 }""",
                },
                ct
            );
            Assert.Contains("project.changed", conflict, StringComparison.Ordinal);

            var saved = await ContentTestClient.CallAsync(
                client,
                "change_definition",
                new()
                {
                    ["project"] = game,
                    ["kind"] = "item",
                    ["id"] = ItemId,
                    ["changes"] = /*lang=json,strict*/
                        """{ "price": 41 }""",
                },
                ct
            );
            Assert.Contains("saved", saved, StringComparison.Ordinal);
            var read = JsonNode
                .Parse(
                    await ContentTestClient.CallAsync(
                        client,
                        "read_definition",
                        new()
                        {
                            ["project"] = game,
                            ["kind"] = "item",
                            ["id"] = ItemId,
                        },
                        ct
                    )
                )!
                .AsObject();
            Assert.Equal(41, read["price"]!.GetValue<int>());
        }
        finally
        {
            ContentTestClient.Delete(game);
        }
    }

    [Fact]
    public async Task List_assets_parses_a_lenient_manifest_and_rejects_non_string_fields()
    {
        var ct = TestContext.Current.CancellationToken;
        var game = ContentTestClient.StarterCopy.Create();
        try
        {
            await using var client = await ContentTestClient.ConnectAsync(ct);
            await ContentTestClient.CallAsync(client, "open_project", new() { ["path"] = game }, ct);
            var manifest = Path.Combine(game, "assets.json");
            var original = File.ReadAllText(manifest);
            File.WriteAllText(
                manifest,
                "\uFEFF// comment\n" + original,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
            );

            var assets = JsonNode
                .Parse(await ContentTestClient.CallAsync(client, "list_assets", new() { ["project"] = game }, ct))!
                .AsArray();
            Assert.NotEmpty(assets);

            File.WriteAllText(
                manifest, /*lang=json,strict*/
                """{"assets":[{"id":123,"path":"x.png"}]}"""
            );
            var error = await ContentTestClient.CallErrorAsync(client, "list_assets", new() { ["project"] = game }, ct);
            Assert.Contains("content.asset.manifest-invalid", error, StringComparison.Ordinal);
        }
        finally
        {
            ContentTestClient.Delete(game);
        }
    }

    [Fact]
    public async Task Nested_unknown_fields_are_rejected_for_definitions_and_rules()
    {
        var ct = TestContext.Current.CancellationToken;
        var game = ContentTestClient.StarterCopy.Create();
        try
        {
            await using var client = await ContentTestClient.ConnectAsync(ct);
            await ContentTestClient.CallAsync(client, "open_project", new() { ["path"] = game }, ct);

            var rules = await ContentTestClient.CallErrorAsync(
                client,
                "change_rules",
                new()
                {
                    ["project"] = game,
                    ["changes"] = /*lang=json,strict*/
                        """{ "combat": { "baseDamage": 12, "bogus": 1 } }""",
                },
                ct
            );
            Assert.Contains("content.field.unknown", rules, StringComparison.Ordinal);
            Assert.Contains("combat.bogus", rules, StringComparison.Ordinal);

            const string ClassId = "1a9a5c01-68bf-4a6c-9a05-60e9654a7ef8";
            var change = await ContentTestClient.CallErrorAsync(
                client,
                "change_definition",
                new()
                {
                    ["project"] = game,
                    ["kind"] = "class",
                    ["id"] = ClassId,
                    ["changes"] = /*lang=json,strict*/
                        """{ "baseStats": { "strength": 8, "luck": 9 } }""",
                },
                ct
            );
            Assert.Contains("content.field.unknown", change, StringComparison.Ordinal);
            Assert.Contains("baseStats.luck", change, StringComparison.Ordinal);

            var create = await ContentTestClient.CallErrorAsync(
                client,
                "create_definition",
                new()
                {
                    ["project"] = game,
                    ["kind"] = "shop",
                    [
                        "definition"
                    ] = /*lang=json,strict*/
                    """
                    {
                      "id": "88888888-4444-4444-8444-444444444444",
                      "name": "shop.nested.name",
                      "items": [ { "item": "7c1a2d9e-3b84-4c55-8f16-9a0d4e2b6c02", "buyPrice": 1, "sellPrice": 1, "bogus": 2 } ]
                    }
                    """,
                },
                ct
            );
            Assert.Contains("content.field.unknown", create, StringComparison.Ordinal);
            Assert.Contains("items[0].bogus", create, StringComparison.Ordinal);
        }
        finally
        {
            ContentTestClient.Delete(game);
        }
    }

    [Fact]
    public async Task Symlinked_project_path_shares_the_open_session()
    {
        var ct = TestContext.Current.CancellationToken;
        var game = ContentTestClient.StarterCopy.Create();
        var link = Path.Combine(Path.GetTempPath(), "crybits-link-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateSymbolicLink(link, game);
            var session = new ContentSession();
            var opened = await session.WithProjectAsync(game, project => project.Root, ct);
            var aliased = await session.WithOpenProjectAsync(link, project => project.Root, ct);
            Assert.Equal(opened, aliased);
            Assert.Equal(ContentPaths.ResolveRealPath(game), aliased);
        }
        finally
        {
            try
            {
                Directory.Delete(link);
            }
            catch (IOException) { }

            ContentTestClient.Delete(game);
        }
    }

    [Fact]
    public async Task Describe_fields_refuses_module_symlinks_outside_the_project_without_loading_them()
    {
        var ct = TestContext.Current.CancellationToken;
        var game = ContentTestClient.StarterCopy.Create();
        var outside = Directory.CreateTempSubdirectory("crybits-outside-modules-").FullName;
        try
        {
            var probe = ContentTestClient.BuiltAssembly("Mining.Client", "Mining.Client.dll");
            var outsideAssembly = Path.Combine(outside, "Mining.Client.dll");
            File.Copy(probe, outsideAssembly);
            AssertNoModuleLoadedFrom(outside);

            var session = new ContentSession();
            await session.WithProjectAsync(game, project => project.Root, ct);
            var tools = new ContentTools(session);
            var modules = Path.Combine(game, "modules");
            Directory.CreateSymbolicLink(modules, outside);
            var directoryFailure = await Assert.ThrowsAsync<McpException>(() =>
                tools.DescribeFields("mygame.ore", game, ct)
            );
            Assert.Contains("content.path.outside-project", directoryFailure.Message, StringComparison.Ordinal);
            AssertNoModuleLoadedFrom(outside);

            Directory.Delete(modules);
            Directory.CreateDirectory(modules);
            File.CreateSymbolicLink(Path.Combine(modules, "evil.dll"), outsideAssembly);
            var fileFailure = await Assert.ThrowsAsync<McpException>(() =>
                tools.DescribeFields("mygame.ore", game, ct)
            );
            Assert.Contains("content.path.outside-project", fileFailure.Message, StringComparison.Ordinal);
            AssertNoModuleLoadedFrom(outside);

            // `..` after a linked folder leaves the project although the target text does not.
            File.Delete(Path.Combine(modules, "evil.dll"));
            var elsewhere = Directory.CreateDirectory(Path.Combine(outside, "dir")).FullName;
            Directory.CreateSymbolicLink(Path.Combine(modules, "sub"), Path.GetRelativePath(modules, elsewhere));
            File.CreateSymbolicLink(Path.Combine(modules, "x.dll"), "sub/../Mining.Client.dll");
            var chainFailure = await Assert.ThrowsAsync<McpException>(() =>
                tools.DescribeFields("mygame.ore", game, ct)
            );
            Assert.Contains("content.path.outside-project", chainFailure.Message, StringComparison.Ordinal);
            AssertNoModuleLoadedFrom(outside);
        }
        finally
        {
            ContentTestClient.Delete(game);
            ContentTestClient.Delete(outside);
        }
    }

    [Fact]
    public async Task Describe_fields_reads_module_definitions_without_leaking_between_projects()
    {
        var ct = TestContext.Current.CancellationToken;
        var first = ContentTestClient.StarterCopy.Create();
        var second = ContentTestClient.StarterCopy.Create();
        try
        {
            var modules = Directory.CreateDirectory(Path.Combine(first, "modules")).FullName;
            File.Copy(
                ContentTestClient.BuiltAssembly("Mining.Shared", "Mining.Shared.dll"),
                Path.Combine(modules, "Mining.Shared.dll")
            );
            await using var client = await ContentTestClient.ConnectAsync(ct);
            await ContentTestClient.CallAsync(client, "open_project", new() { ["path"] = first }, ct);
            await ContentTestClient.CallAsync(client, "open_project", new() { ["path"] = second }, ct);

            var described = await ContentTestClient.CallAsync(
                client,
                "describe_fields",
                new() { ["kind"] = "mygame.ore", ["project"] = first },
                ct
            );
            Assert.Contains("experience", described, StringComparison.Ordinal);
            Assert.Contains("requiredLevel", described, StringComparison.Ordinal);

            var otherProject = await ContentTestClient.CallErrorAsync(
                client,
                "describe_fields",
                new() { ["kind"] = "mygame.ore", ["project"] = second },
                ct
            );
            Assert.Contains("content.type.unknown", otherProject, StringComparison.Ordinal);

            var noProject = await ContentTestClient.CallErrorAsync(
                client,
                "describe_fields",
                new() { ["kind"] = "mygame.ore" },
                ct
            );
            Assert.Contains("content.type.unknown", noProject, StringComparison.Ordinal);
        }
        finally
        {
            ContentTestClient.Delete(first);
            ContentTestClient.Delete(second);
        }
    }

    /// <summary>Asserts no loaded assembly came from the outside folder the test created.</summary>
    /// <param name="outside">The outside folder that must never be loaded from.</param>
    private static void AssertNoModuleLoadedFrom(string outside)
    {
        var prefix = Path.GetFullPath(outside) + Path.DirectorySeparatorChar;
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), assembly =>
            assembly.GetName().Name == "Mining.Client"
            && !string.IsNullOrEmpty(assembly.Location)
            && Path.GetFullPath(assembly.Location).StartsWith(prefix, StringComparison.Ordinal)
        );
    }
}
