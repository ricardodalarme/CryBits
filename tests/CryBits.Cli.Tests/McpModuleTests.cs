using System.Text.Json.Nodes;
using CryBits.Cli.Mcp;
using CryBits.Cli.Mcp.Content;
using CryBits.Cli.Mcp.Play;
using CryBits.Client.Chat;
using CryBits.Client.Events;
using CryBits.Core.Ids;
using Mining.Shared;

namespace CryBits.Cli.Tests;

/// <summary>The content and play tools work on a game whose content uses its own modules' effects.</summary>
public sealed class McpModuleTests
{
    [Fact]
    public async Task A_project_with_a_module_effect_opens()
    {
        var ct = TestContext.Current.CancellationToken;
        var game = GameWithMiningModule();
        try
        {
            var session = new ContentSession();

            var valid = await session.WithProjectAsync(game, project => project.Validate(ct).IsValid, ct);

            Assert.True(valid);
        }
        finally
        {
            ContentTestClient.Delete(game);
        }
    }

    [Fact]
    public async Task A_play_server_and_its_players_load_the_game_modules()
    {
        var ct = TestContext.Current.CancellationToken;
        var game = GameWithMiningModule();
        try
        {
            using var server = await DevServer.StartAsync(new Repository(ContentTestClient.FindRoot()), game, ct);

            // The server refuses a player whose modules differ from its own.
            await using var player = await Player.JoinAsync("Alice", server, register: true, ct);

            Assert.True(server.IsRunning);
        }
        finally
        {
            ContentTestClient.Delete(game);
        }
    }

    [Fact]
    public async Task Mining_is_told_in_the_game_s_own_words()
    {
        var ct = TestContext.Current.CancellationToken;
        var game = GameWithMiningModule();
        try
        {
            using var server = await DevServer.StartAsync(new Repository(ContentTestClient.FindRoot()), game, ct);
            await using var player = await Player.JoinAsync("Alice", server, register: true, ct);

            string? mined = null;
            var until = DateTime.UtcNow.AddSeconds(20);
            while (mined is null && DateTime.UtcNow < until)
            {
                player.Pump(
                    static (_, happened) =>
                        happened switch
                        {
                            ChatRaised chat => chat.Message,
                            SystemMessageRaised system => system.Message,
                            _ => null,
                        }
                );
                if (player.World.Entities.FirstOrDefault(e => e.Npc == MiningContent.NodeDefinition) is { } node)
                {
                    await player.Session.Commands.SendModuleCommandAsync(
                        new Mine(new EntityHandle(node.WireId.Value, 1)),
                        ct
                    );
                }

                await Task.Delay(100, ct);
                mined = player.Messages.FirstOrDefault(line => line.StartsWith("Mined", StringComparison.Ordinal));
            }

            Assert.NotNull(mined);
            Assert.Contains("ore (+", mined, StringComparison.Ordinal);
        }
        finally
        {
            ContentTestClient.Delete(game);
        }
    }

    private static string GameWithMiningModule()
    {
        var game = ContentTestClient.StarterCopy.Create();
        var modules = Directory.CreateDirectory(Path.Combine(game, "modules")).FullName;
        foreach (var name in new[] { "Mining.Shared", "Mining.Server", "Mining.Client" })
        {
            File.Copy(ContentTestClient.BuiltAssembly(name, name + ".dll"), Path.Combine(modules, name + ".dll"));
        }

        var content = Path.Combine(
            ContentTestClient.FindRoot(),
            "samples",
            "StarterGame",
            "modules",
            "MiningModule",
            "content"
        );
        var ores = Directory.CreateDirectory(Path.Combine(game, "definitions", "mygame.ore")).FullName;
        foreach (var file in Directory.GetFiles(Path.Combine(content, "definitions", "mygame.ore")))
        {
            File.Copy(file, Path.Combine(ores, Path.GetFileName(file)));
        }

        File.Copy(
            Path.Combine(content, "definitions", "items", "mining.json"),
            Path.Combine(game, "definitions", "items", "mining.json")
        );
        var added = JsonNode.Parse(File.ReadAllText(Path.Combine(content, "localization", "en.json")))!["entries"]!;
        foreach (var file in Directory.GetFiles(Path.Combine(game, "localization"), "*.json"))
        {
            var table = JsonNode.Parse(File.ReadAllText(file))!;
            foreach (var (key, value) in added.AsObject())
            {
                table["entries"]![key] = value!.DeepClone();
            }

            File.WriteAllText(file, table.ToJsonString());
        }

        return game;
    }
}
