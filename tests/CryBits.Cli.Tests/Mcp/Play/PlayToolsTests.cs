using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace CryBits.Cli.Tests.Mcp.Play;

/// <summary>Drives the program the way an agent does: over MCP, against a real server.</summary>
public sealed class PlayToolsTests
{
    [Fact]
    public async Task Two_agent_players_see_and_hear_each_other()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "CryBits.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Command = "dotnet",
                Arguments = [Path.Combine(AppContext.BaseDirectory, "crybits.dll"), "mcp"],
                WorkingDirectory = root.FullName,
            }
        );
        await using var client = await McpClient.CreateAsync(transport, cancellationToken: ct);

        async Task<string> CallAsync(string tool, Dictionary<string, object?> arguments)
        {
            var result = await client.CallToolAsync(tool, arguments, cancellationToken: ct);
            var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static block => block.Text));
            Assert.False(result.IsError ?? false, text);
            return text;
        }

        await CallAsync("start_game", new() { ["players"] = 2 });
        var tooLong = await client.CallToolAsync(
            "say",
            new Dictionary<string, object?> { ["player"] = "Alice", ["text"] = new string('a', 300) },
            cancellationToken: ct
        );
        Assert.Contains(
            "too long",
            string.Join('\n', tooLong.Content.OfType<TextContentBlock>().Select(static block => block.Text)),
            StringComparison.Ordinal
        );
        await CallAsync("say", new() { ["player"] = "Alice", ["text"] = "hello there" });
        var heard = await CallAsync("wait_for", new() { ["player"] = "Bruna", ["text"] = "chat Alice: hello there" });
        Assert.StartsWith("happened", heard, StringComparison.Ordinal);

        var observed = await CallAsync("observe", new() { ["player"] = "Alice" });
        Assert.Contains("dialogue:", observed, StringComparison.Ordinal);
        Assert.Contains("quests:", observed, StringComparison.Ordinal);
        var quests = await CallAsync("quests", new() { ["player"] = "Alice" });
        Assert.Contains("No quests yet", quests, StringComparison.Ordinal);

        var talked = await CallAsync("talk", new() { ["player"] = "Alice", ["target"] = "Bruno" });
        Assert.Contains("Bruno the trader", talked, StringComparison.Ordinal);
        Assert.Contains("1. Trade", talked, StringComparison.Ordinal);
        var closed = await CallAsync("choose", new() { ["player"] = "Alice", ["choice"] = 3 });
        Assert.Contains("dialogue: (none)", closed, StringComparison.Ordinal);

        var moved = await CallAsync(
            "move",
            new()
            {
                ["player"] = "Alice",
                ["x"] = 24,
                ["y"] = 14,
            }
        );
        Assert.Contains("arrived", moved, StringComparison.Ordinal);
        await CallAsync("stop_game", []);
    }

    // In the tools' own process: module assemblies loaded here would clash with other tests' copies.
    [Fact]
    public async Task The_sample_starts_with_a_module_named_from_its_modules_folder()
    {
        var ct = TestContext.Current.CancellationToken;
        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Command = "dotnet",
                Arguments = [Path.Combine(AppContext.BaseDirectory, "crybits.dll"), "mcp"],
                WorkingDirectory = ContentTestClient.FindRoot(),
            }
        );
        await using var client = await McpClient.CreateAsync(transport, cancellationToken: ct);

        async Task<string> CallAsync(string tool, Dictionary<string, object?> arguments)
        {
            var result = await client.CallToolAsync(tool, arguments, cancellationToken: ct);
            var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static block => block.Text));
            Assert.False(result.IsError ?? false, text);
            return text;
        }

        await CallAsync("start_game", new() { ["players"] = 1, ["module"] = "MiningModule" });
        var observed = await CallAsync("observe", new() { ["player"] = "Alice" });

        Assert.Contains("Ore node", observed, StringComparison.Ordinal);
        await CallAsync("stop_game", []);
    }
}
