using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using CryBits.Cli.Mcp;

namespace CryBits.Cli.Tests;

/// <summary>Plays the starter game through the play tools against a real server, without a window.</summary>
public sealed class PlayFlowTests
{
    // A notice sent before the player's program knows the character is lost, so this needs a real server.
    [Fact]
    public async Task A_login_event_is_heard_on_joining_and_again_on_coming_back()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var session = new PlaySession(new Repository(FindRoot()));
        var tools = new PlayTools(session);

        await tools.StartGame(players: 1, cancellationToken: ct);
        string joined = await tools.WaitFor("Alice", "Welcome, Alice", seconds: 10, cancellationToken: ct);
        Assert.StartsWith("happened", joined, StringComparison.Ordinal);

        await tools.Leave("Alice");
        await tools.Rejoin("Alice", ct);
        string back = await tools.WaitFor("Alice", "Welcome, Alice", seconds: 10, cancellationToken: ct);
        Assert.StartsWith("happened", back, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Talking_accepting_a_quest_buying_and_handing_in_work_through_the_tools()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var session = new PlaySession(new Repository(FindRoot()));
        var tools = new PlayTools(session);
        try
        {
            string started = await tools.StartGame(players: 1, cancellationToken: ct);
            Assert.Contains("Alice", started, StringComparison.Ordinal);

            // Equip the starting sword so the spider fights end in two swings instead of three.
            string equipped = await tools.Equip("Alice", "Short sword", ct);
            Assert.DoesNotContain("REJECTED", equipped, StringComparison.Ordinal);
            Assert.Contains("equipped: [0] Short sword", await tools.Observe("Alice"), StringComparison.Ordinal);

            // Buying without an open shop walks to the trader, talks, chooses Trade and then buys.
            string bought = await tools.Buy("Alice", "Health potion", 1, ct);
            Assert.Contains("bought 1 Health potion for 15", bought, StringComparison.Ordinal);
            string afterBuy = await tools.Observe("Alice");
            Assert.Contains("shop: Bruno's goods", afterBuy, StringComparison.Ordinal);
            Assert.Equal(4, CountItem(afterBuy, "Health potion"));

            // Moving away closes the shop; Tomas offers the spider quest when spoken to.
            string moved = await tools.Move("Alice", target: "Tomas", run: true, cancellationToken: ct);
            Assert.Contains("arrived", moved, StringComparison.Ordinal);
            string closedShop = await tools.WaitFor("Alice", "shop: Bruno's goods", gone: true, seconds: 5, cancellationToken: ct);
            Assert.StartsWith("happened", closedShop, StringComparison.Ordinal);

            string talk = await tools.Talk("Alice", "Tomas", ct);
            Assert.Contains("Tomas", talk, StringComparison.Ordinal);
            Assert.Contains("clear three", talk, StringComparison.Ordinal);
            Assert.Contains("1. I'll clear the spiders", talk, StringComparison.Ordinal);
            Assert.Contains("2. Not now", talk, StringComparison.Ordinal);

            string accepted = await tools.Choose("Alice", 1, cancellationToken: ct);
            Assert.Contains("Thank you", accepted, StringComparison.Ordinal);
            string questSeen = await WaitForObserveAsync(tools, "Alice", "Spider patrol", ct);
            Assert.Contains("[active]", questSeen, StringComparison.Ordinal);
            Assert.Contains("Forest spider 0/3", questSeen, StringComparison.Ordinal);

            string closed = await tools.Choose("Alice", 1, cancellationToken: ct);
            Assert.Contains("dialogue: (none)", closed, StringComparison.Ordinal);

            // Enter the wilds and kill three forest spiders.
            string wilds = await tools.Move("Alice", x: 39, y: 14, run: true, cancellationToken: ct);
            Assert.Contains("Old wilds", wilds, StringComparison.Ordinal);

            string ready = string.Empty;
            for (var attempt = 0; attempt < 8 && ready.Length == 0; attempt++)
            {
                string combat = await tools.Attack("Alice", "Forest spider", 30, ct);
                Assert.DoesNotContain("you died", combat, StringComparison.OrdinalIgnoreCase);
                string seen = await tools.Observe("Alice");
                if (seen.Contains("Forest spider 3/3", StringComparison.Ordinal))
                {
                    ready = seen;
                    break;
                }

                await HealAsync(tools, "Alice", seen, ct);
            }

            Assert.Contains("Forest spider 3/3", ready, StringComparison.Ordinal);
            Assert.Contains("ready to hand in", ready, StringComparison.Ordinal);

            // Return through the warp and hand the quest in.
            string back = await tools.Move("Alice", x: 0, y: 14, run: true, cancellationToken: ct);
            Assert.Contains("Clearing village", back, StringComparison.Ordinal);
            string toTomas = await tools.Move("Alice", target: "Tomas", run: true, cancellationToken: ct);
            Assert.Contains("arrived", toTomas, StringComparison.Ordinal);

            string readyTalk = await tools.Talk("Alice", "Tomas", ct);
            Assert.Contains("Show me the work is done", readyTalk, StringComparison.Ordinal);
            Assert.Contains("1. Here is my report", readyTalk, StringComparison.Ordinal);
            string finished = await tools.Choose("Alice", 1, cancellationToken: ct);
            Assert.Contains("Take this for your trouble", finished, StringComparison.Ordinal);
            string doneSeen = await WaitForObserveAsync(tools, "Alice", "Spider patrol [done]", ct);
            Assert.Contains("Spider patrol [done]", doneSeen, StringComparison.Ordinal);
            string bye = await tools.Choose("Alice", 1, cancellationToken: ct);
            Assert.Contains("dialogue: (none)", bye, StringComparison.Ordinal);

            // Talk to Bruno, open trade, then sell and buy while the shop is open.
            string toBruno = await tools.Move("Alice", target: "Bruno", run: true, cancellationToken: ct);
            Assert.Contains("arrived", toBruno, StringComparison.Ordinal);
            string shopTalk = await tools.Talk("Alice", "Bruno", ct);
            Assert.Contains("Bruno the trader", shopTalk, StringComparison.Ordinal);
            Assert.Contains("1. Trade", shopTalk, StringComparison.Ordinal);
            string trade = await tools.Choose("Alice", choice: 0, ordinal: false, cancellationToken: ct);
            Assert.Contains("shop: Bruno's goods", trade, StringComparison.Ordinal);

            int beforeSell = CountItem(await tools.Observe("Alice"), "Health potion");
            string sold = await tools.Sell("Alice", "Health potion", 1, ct);
            Assert.Contains("sold 1 Health potion for 7", sold, StringComparison.Ordinal);
            Assert.Equal(beforeSell - 1, CountItem(await tools.Observe("Alice"), "Health potion"));

            string finalBuy = await tools.Buy("Alice", "Health potion", 1, ct);
            Assert.Contains("bought 1 Health potion for 15", finalBuy, StringComparison.Ordinal);
            string finalSeen = await tools.Observe("Alice");
            Assert.Equal(beforeSell, CountItem(finalSeen, "Health potion"));
            Assert.Contains("Spider patrol [done]", finalSeen, StringComparison.Ordinal);
        }
        finally
        {
            await tools.StopGame();
        }
    }

    [Fact]
    public async Task Dropping_an_item_and_picking_it_up_conserve_it_between_two_players()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var session = new PlaySession(new Repository(FindRoot()));
        var tools = new PlayTools(session);
        try
        {
            string started = await tools.StartGame(players: 2, cancellationToken: ct);
            Assert.Contains("Alice", started, StringComparison.Ordinal);
            Assert.Contains("Bruna", started, StringComparison.Ordinal);

            string before = await tools.Observe("Alice");
            Assert.Equal(3, CountItem(before, "Health potion"));
            string dropped = await tools.DropItem("Alice", "Health potion", 1, ct);
            Assert.Contains("dropped 1 Health potion", dropped, StringComparison.Ordinal);
            Assert.Equal(2, CountItem(await tools.Observe("Alice"), "Health potion"));

            string picked = await tools.PickUp("Bruna", cancellationToken: ct);
            Assert.Contains("picked up", picked, StringComparison.Ordinal);
            Assert.Equal(4, CountItem(await tools.Observe("Bruna"), "Health potion"));
            Assert.Equal(2, CountItem(await tools.Observe("Alice"), "Health potion"));
        }
        finally
        {
            await session.StopAsync();
        }
    }

    [Fact]
    public async Task Staff_roles_mute_report_and_refuse_disallowed_commands_through_the_tools()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var session = new PlaySession(new Repository(FindRoot()));
        var tools = new PlayTools(session);
        try
        {
            await tools.StartGame(players: 2, cancellationToken: ct);

            string roles = await tools.ListStaffRoles();
            Assert.Contains("Helper", roles, StringComparison.Ordinal);
            Assert.Contains("Moderator", roles, StringComparison.Ordinal);
            string described = await tools.DescribeStaffRole("Helper");
            Assert.Contains("rights:", described, StringComparison.Ordinal);
            Assert.Contains("mute", described, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("readReports", described, StringComparison.OrdinalIgnoreCase);

            string assigned = await tools.AssignStaffRole("Alice", "Helper", ct);
            Assert.DoesNotContain("error[", assigned, StringComparison.Ordinal);
            Assert.Contains("role=", assigned, StringComparison.Ordinal);
            string marked = await WaitForObserveAsync(tools, "Bruna", "[Helper] Alice", ct);
            Assert.Contains("[Helper] Alice", marked, StringComparison.Ordinal);

            string muted = await tools.Mute("Alice", "Bruna", "1h", "spam chat", ct);
            Assert.Contains("Muted", muted, StringComparison.Ordinal);
            Assert.Contains("spam chat", muted, StringComparison.Ordinal);

            string said = await tools.Say("Bruna", "hello there", ct);
            Assert.Contains("REJECTED", said, StringComparison.Ordinal);
            Assert.Contains("Muted", said, StringComparison.Ordinal);

            string reported = await tools.Report("Bruna", "Alice", "rude in chat", ct);
            Assert.Contains("report was sent", reported, StringComparison.OrdinalIgnoreCase);

            string reportsResult = await tools.Reports("Alice", cancellationToken: ct);
            Assert.DoesNotContain("not allowed", reportsResult, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("rude in chat", reportsResult, StringComparison.Ordinal);

            string banned = await tools.Ban("Alice", "Bruna", "1h", "rude", ct);
            Assert.Contains("not allowed", banned, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("ban", banned, StringComparison.OrdinalIgnoreCase);

            string revoked = await tools.RevokeStaffRole("Alice", ct);
            Assert.DoesNotContain("error[", revoked, StringComparison.Ordinal);
            Assert.Contains("account=", revoked, StringComparison.Ordinal);

            string refused = await tools.Reports("Alice", cancellationToken: ct);
            Assert.Contains("not allowed", refused, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("see reports", refused, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await tools.StopGame();
        }
    }

    private static async Task<string> WaitForObserveAsync(PlayTools tools, string player, string text, CancellationToken cancellationToken)
    {
        var started = Stopwatch.StartNew();
        while (true)
        {
            string observed = await tools.Observe(player);
            if (observed.Contains(text, StringComparison.Ordinal))
            {
                return observed;
            }

            if (started.Elapsed > TimeSpan.FromSeconds(20))
            {
                Assert.Fail($"'{text}' did not appear in:\n{observed}");
            }

            await Task.Delay(100, cancellationToken);
        }
    }

    private static async Task HealAsync(PlayTools tools, string player, string observed, CancellationToken cancellationToken)
    {
        // Keep one potion for the later sell step.
        for (var dose = 0; dose < 2 && Health(observed) < 100 && CountItem(observed, "Health potion") > 1; dose++)
        {
            int before = Health(observed);
            string used = await tools.UseItem(player, "Health potion", cancellationToken);
            Assert.DoesNotContain("REJECTED", used, StringComparison.Ordinal);
            observed = await WaitForHealthAsync(tools, player, before, cancellationToken);
        }
    }

    private static async Task<string> WaitForHealthAsync(PlayTools tools, string player, int before, CancellationToken cancellationToken)
    {
        var started = Stopwatch.StartNew();
        while (true)
        {
            string observed = await tools.Observe(player);
            if (Health(observed) > before)
            {
                return observed;
            }

            if (started.Elapsed > TimeSpan.FromSeconds(5))
            {
                Assert.Fail($"health did not rise above {before}:\n{observed}");
            }

            await Task.Delay(50, cancellationToken);
        }
    }

    private static int Health(string observe)
    {
        Match match = Regex.Match(observe, @", hp (\d+)/");
        return match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
    }

    private static int CountItem(string observe, string name)
    {
        string inventory = observe
            .Split('\n')
            .FirstOrDefault(static line => line.StartsWith("inventory: ", StringComparison.Ordinal)) ?? string.Empty;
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
