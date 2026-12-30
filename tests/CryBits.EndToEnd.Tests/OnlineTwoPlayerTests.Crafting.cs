using System.Text.Json.Nodes;
using CryBits.Client.Crafting;
using CryBits.Client.Inventory;
using CryBits.Client.Session;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Pipeline;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Professions;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Server.Zones;

namespace CryBits.EndToEnd.Tests;

public sealed partial class OnlineTwoPlayerTests
{
    /// <summary>Ten are asked for and the connection goes part way: what was paid matches what was made.</summary>
    [Fact]
    public async Task Losing_the_connection_while_crafting_leaves_materials_and_results_that_match()
    {
        var ct = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("crybits-craft-");
        var gold = new ContentId<ItemDefinition>(Guid.Parse("eb9883e0-b5f6-586e-b297-8ea1b7ebb2e3"));
        var antidote = new ContentId<ItemDefinition>(Guid.Parse("e2203100-0000-4000-8000-000000000003"));
        var recipe = new ContentId<RecipeDefinition>(Guid.Parse("c4a70000-0000-4000-8000-0000000001ff"));
        var alchemy = new ContentId<ProfessionDefinition>(Guid.Parse("c4a70000-0000-4000-8000-000000000401"));
        try
        {
            BuildStarterGameWithRecipe(
                folder.FullName,
                $$"""
                { "recipes": [ {
                  "id": "{{recipe.Value}}", "name": "recipe.antidote.name", "craftTicks": 10,
                  "profession": "{{alchemy.Value}}", "professionExperience": 1,
                  "ingredients": [ { "item": "{{gold.Value}}", "amount": 3 } ],
                  "results": [ { "item": "{{antidote.Value}}", "amount": 1 } ]
                } ] }
                """
            );
            int goldBefore;
            await using (var server = await Server.StartAsync(folder, ct))
            {
                await using (var client = server.Client())
                {
                    await JoinAsync(client, "crafting_player", "Alice", ct);
                    await WaitUntilAsync(() => Sees(client, client) && Count(client, gold) > 0, client.Pump, ct);
                    goldBefore = Count(client, gold);
                    Assert.True(goldBefore >= 30);
                    await client.Commands.SendModuleCommandAsync(new CraftRecipe(recipe, 10), ct);
                    await WaitUntilAsync(() => Count(client, antidote) >= 2, client.Pump, ct);
                    AssertOk(await client.DisconnectAsync(ct));
                }

                await using var again = server.Client();
                await LogInAndSelectAsync(again, "crafting_player", ct);
                await WaitUntilAsync(() => Sees(again, again) && Count(again, gold) > 0, again.Pump, ct);
                AssertPaidFor(again);
                AssertOk(await again.DisconnectAsync(ct));
            }

            await using var restarted = await Server.StartAsync(folder, ct);
            await using var last = restarted.Client();
            await LogInAndSelectAsync(last, "crafting_player", ct);
            await WaitUntilAsync(() => Sees(last, last) && Count(last, gold) > 0, last.Pump, ct);
            AssertPaidFor(last);

            void AssertPaidFor(ServerConnection client)
            {
                var made = Count(client, antidote);
                Assert.InRange(made, 2, 9);
                Assert.Equal(goldBefore - (3 * made), Count(client, gold));
                Assert.Equal(made, Self(client).Get<ProfessionBook>().Experience(alchemy));
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>Using a written recipe teaches it: the player is told, and their program knows the recipe.</summary>
    [Fact]
    public async Task Learning_a_recipe_is_told_to_the_player()
    {
        var ct = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("crybits-learn-");
        var elixir = new ContentId<ItemDefinition>(Guid.Parse("e2203100-0000-4000-8000-000000000001"));
        var recipe = new ContentId<RecipeDefinition>(Guid.Parse("c4a70000-0000-4000-8000-0000000001fe"));
        try
        {
            BuildStarterGameWithRecipe(
                folder.FullName,
                $$"""
                { "recipes": [ {
                  "id": "{{recipe.Value}}", "name": "recipe.antidote.name", "mustBeLearned": true,
                  "ingredients": [ { "item": "{{elixir.Value}}", "amount": 1 } ],
                  "results": [ { "item": "{{elixir.Value}}", "amount": 1 } ]
                } ] }
                """,
                source =>
                {
                    var path = Path.Combine(source, "definitions", "items", "consumables.json");
                    var items = JsonNode.Parse(File.ReadAllText(path))!;
                    var scroll = items["items"]!
                        .AsArray()
                        .Single(item => (string?)item!["id"] == elixir.Value.ToString())!;
                    scroll["effects"] = JsonNode.Parse(
                        $$"""[ { "type": "learn_recipe", "recipe": "{{recipe.Value}}" } ]"""
                    );
                    File.WriteAllText(path, items.ToJsonString());
                }
            );
            await using var server = await Server.StartAsync(folder, ct);
            await using var client = server.Client();
            await JoinAsync(client, "learning_player", "Alice", ct);
            await WaitUntilAsync(() => Sees(client, client) && Count(client, elixir) > 0, client.Pump, ct);
            var heard = client.Runtime.Events.Subscribe();
            var bag = Self(client).Inventory!;
            var slot = 0;
            while (bag[slot].Item != elixir)
            {
                slot++;
            }

            var told = false;
            await new InventorySender(client.Commands).UseItemAsync(slot, ct);
            await WaitUntilAsync(
                () =>
                {
                    while (heard.TryRead(out var raised))
                    {
                        told |= raised is RecipeLearnedRaised learned && learned.RecipeId == recipe;
                    }

                    return told && Self(client).Get<RecipeBook>().Knows(recipe);
                },
                client.Pump,
                ct
            );
            AssertOk(await client.DisconnectAsync(ct));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // The sample game with one more recipe file, built as the server reads it.
    private static void BuildStarterGameWithRecipe(string output, string recipes, Action<string>? change = null)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "CryBits.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var sample = Path.Combine(root.FullName, "samples", "StarterGame");
        var copy = Directory.CreateTempSubdirectory("crybits-source-");
        try
        {
            foreach (var file in Directory.EnumerateFiles(sample, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(copy.FullName, Path.GetRelativePath(sample, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }

            File.WriteAllText(Path.Combine(copy.FullName, "definitions", "recipes", "test.json"), recipes);
            change?.Invoke(copy.FullName);
            var result = ContentCompiler.Compile(
                new ContentCompileRequest(
                    copy.FullName,
                    Path.Combine(copy.FullName, "assets"),
                    ContentRevision.New(),
                    ContentSchemaVersion.Current,
                    Strict: true,
                    Path.Combine(output, GameContent.BundleName),
                    Effects: RpgShared.Model.Effects
                )
            );
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
        }
        finally
        {
            copy.Delete(recursive: true);
        }
    }
}
