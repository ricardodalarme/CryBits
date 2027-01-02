using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using CryBits.Cli.Mcp;
using CryBits.Cli.Mcp.Play;

namespace CryBits.Cli.Tests.Mcp.Play;

/// <summary>Development play controls and player-to-player trade through the play tools.</summary>
public sealed class PlayToolsDevelopmentTests
{
    [Fact]
    public async Task Pausing_stepping_and_setting_the_seed_work_on_a_development_server()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var session = new PlaySession(new Repository(FindRoot()));
        var tools = new PlayTools(session);
        try
        {
            var started = await tools.StartGame(players: 1, seed: 7, paused: true, cancellationToken: ct);
            Assert.Contains("seed 7", started, StringComparison.Ordinal);
            Assert.Contains("paused", started, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(7UL, session.Seed);

            var first = await tools.StepTicks(5, ct);
            var afterFirst = TickOf(first);
            await Task.Delay(150, ct);
            var second = await tools.StepTicks(7, ct);
            var afterSecond = TickOf(second);

            Assert.Equal(afterFirst + 7, afterSecond);

            var resumed = await tools.Resume(ct);
            Assert.Contains("resumed", resumed, StringComparison.OrdinalIgnoreCase);
            var paused = await tools.Pause(ct);
            Assert.Contains("paused", paused, StringComparison.OrdinalIgnoreCase);

            var seeded = await tools.SetSeed(11, ct);
            Assert.Contains("Seed set to 11", seeded, StringComparison.Ordinal);
            Assert.Contains("Alice", seeded, StringComparison.Ordinal);
            Assert.Equal(11UL, session.Seed);

            var steppedAfterRestart = await tools.StepTicks(2, ct);
            Assert.Contains("stepped 2 tick(s)", steppedAfterRestart, StringComparison.Ordinal);
        }
        finally
        {
            await tools.StopGame();
        }
    }

    [Fact]
    public async Task Two_agent_players_trade_items_through_the_play_tools()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var session = new PlaySession(new Repository(FindRoot()));
        var tools = new PlayTools(session);
        try
        {
            await tools.StartGame(players: 2, cancellationToken: ct);
            var aliceBefore = await tools.Observe("Alice");
            var brunaBefore = await tools.Observe("Bruna");
            var alicePotions = CountItem(aliceBefore, "Health potion");
            var aliceSwords = CountItem(aliceBefore, "Short sword");
            var brunaPotions = CountItem(brunaBefore, "Health potion");
            var brunaSwords = CountItem(brunaBefore, "Short sword");
            Assert.True(alicePotions > 0 && aliceSwords > 0);
            Assert.True(brunaPotions > 0 && brunaSwords > 0);

            var invited = await tools.TradeInvite("Alice", "Bruna", ct);
            Assert.Contains("trade: invite pending", invited, StringComparison.Ordinal);
            await WaitForAsync(tools, "Bruna", "trade: invite pending", ct);
            var accepted = await tools.TradeAccept("Bruna", ct);
            Assert.Contains("trade: open", accepted, StringComparison.Ordinal);
            await WaitForAsync(tools, "Alice", "trade: open", ct);

            var aliceOffer = await tools.TradeOffer("Alice", "Health potion", 1, ct);
            Assert.Contains("Health potion x1", aliceOffer, StringComparison.Ordinal);
            var brunaOffer = await tools.TradeOffer("Bruna", "Short sword", 1, ct);
            Assert.Contains("Short sword x1", brunaOffer, StringComparison.Ordinal);

            var aliceConfirmed = await tools.TradeConfirm("Alice", ct);
            Assert.Contains("confirmed", aliceConfirmed, StringComparison.OrdinalIgnoreCase);
            var brunaConfirmed = await tools.TradeConfirm("Bruna", ct);
            Assert.DoesNotContain("trade failed", brunaConfirmed, StringComparison.OrdinalIgnoreCase);
            // The reply to a confirm can arrive before the server has closed the trade, and the
            // completion notice is reported only once, so keep every reply until both show.
            var brunaSaw = brunaConfirmed;
            var closing = Stopwatch.StartNew();
            while (
                !brunaSaw.Contains("trade: (none)", StringComparison.Ordinal)
                || !brunaSaw.Contains("Trade complete", StringComparison.Ordinal)
            )
            {
                Assert.True(
                    closing.Elapsed < TimeSpan.FromSeconds(15),
                    $"trade did not complete for Bruna:\n{brunaSaw}"
                );
                await Task.Delay(50, ct);
                brunaSaw += await tools.Observe("Bruna");
            }

            await WaitForAsync(tools, "Alice", "trade: (none)", ct);

            var aliceAfter = await WaitForInventoryAsync(tools, "Alice", alicePotions - 1, aliceSwords + 1, ct);
            Assert.Equal(alicePotions - 1, CountItem(aliceAfter, "Health potion"));
            Assert.Equal(aliceSwords + 1, CountItem(aliceAfter, "Short sword"));
            var brunaAfter = await WaitForInventoryAsync(tools, "Bruna", brunaPotions + 1, brunaSwords - 1, ct);
            Assert.Equal(brunaPotions + 1, CountItem(brunaAfter, "Health potion"));
            Assert.Equal(brunaSwords - 1, CountItem(brunaAfter, "Short sword"));
        }
        finally
        {
            await tools.StopGame();
        }
    }

    private static long TickOf(string text)
    {
        var match = Regex.Match(text, @"now at tick (\d+)");
        Assert.True(match.Success, $"No tick in '{text}'.");
        return long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
    }

    private static async Task WaitForAsync(
        PlayTools tools,
        string player,
        string text,
        CancellationToken cancellationToken
    )
    {
        var started = Stopwatch.StartNew();
        while (true)
        {
            var observed = await tools.Observe(player);
            if (observed.Contains(text, StringComparison.Ordinal))
            {
                return;
            }

            if (started.Elapsed > TimeSpan.FromSeconds(15))
            {
                Assert.Fail($"'{text}' did not appear for {player}:\n{observed}");
            }

            await Task.Delay(50, cancellationToken);
        }
    }

    private static async Task<string> WaitForInventoryAsync(
        PlayTools tools,
        string player,
        int potions,
        int swords,
        CancellationToken cancellationToken
    )
    {
        var started = Stopwatch.StartNew();
        while (true)
        {
            var observed = await tools.Observe(player);
            if (CountItem(observed, "Health potion") == potions && CountItem(observed, "Short sword") == swords)
            {
                return observed;
            }

            if (started.Elapsed > TimeSpan.FromSeconds(10))
            {
                Assert.Fail($"Inventory of {player} did not reach {potions} potions and {swords} swords:\n{observed}");
            }

            await Task.Delay(50, cancellationToken);
        }
    }

    private static int CountItem(string observe, string name)
    {
        var inventory = observe
            .Split('\n')
            .FirstOrDefault(static line => line.StartsWith("inventory: ", StringComparison.Ordinal))
            ?? string.Empty;
        var total = 0;
        foreach (Match match in Regex.Matches(inventory, Regex.Escape(name) + @" x(\d+)"))
        {
            total += int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        return total;
    }

    private static string FindRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "CryBits.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException("CryBits.slnx was not found above the test output.");
    }
}
