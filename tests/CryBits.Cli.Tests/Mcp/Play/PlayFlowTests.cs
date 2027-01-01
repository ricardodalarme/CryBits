using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using CryBits.Cli.Mcp;
using CryBits.Cli.Mcp.Play;

namespace CryBits.Cli.Tests.Mcp.Play;

/// <summary>Plays the starter game through the play tools against a real server, without a window.</summary>
public sealed class PlayFlowTests
{
    // A notice sent before the player's program knows the character is lost, so this needs a real server.
    [Fact]
    public async Task A_login_event_is_heard_on_joining_and_again_on_coming_back()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var session = new PlaySession(new Repository(FindRoot()));
        var tools = new PlayTools(session);

        await tools.StartGame(players: 1, cancellationToken: ct);
        var joined = await tools.WaitFor("Alice", "Welcome, Alice", seconds: 10, cancellationToken: ct);
        Assert.StartsWith("happened", joined, StringComparison.Ordinal);

        await tools.Leave("Alice");
        await tools.Rejoin("Alice", ct);
        var back = await tools.WaitFor("Alice", "Welcome, Alice", seconds: 10, cancellationToken: ct);
        Assert.StartsWith("happened", back, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Talking_accepting_a_quest_buying_and_handing_in_work_through_the_tools()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var session = new PlaySession(new Repository(FindRoot()));
        var tools = new PlayTools(session);
        try
        {
            var started = await tools.StartGame(players: 1, cancellationToken: ct);
            Assert.Contains("Alice", started, StringComparison.Ordinal);

            // Equip the starting sword so the spider fights end in two swings instead of three.
            var equipped = await tools.Equip("Alice", "Short sword", ct);
            Assert.DoesNotContain("REJECTED", equipped, StringComparison.Ordinal);
            Assert.Contains("equipped: [0] Short sword", await tools.Observe("Alice"), StringComparison.Ordinal);

            // Buying without an open shop walks to the trader, talks, chooses Trade and then buys.
            var bought = await tools.Buy("Alice", "Health potion", 1, ct);
            Assert.Contains("bought 1 Health potion for 15", bought, StringComparison.Ordinal);
            var afterBuy = await tools.Observe("Alice");
            Assert.Contains("shop: Bruno's goods", afterBuy, StringComparison.Ordinal);
            Assert.Equal(4, CountItem(afterBuy, "Health potion"));

            // Moving away closes the shop; Tomas offers the spider quest when spoken to.
            var moved = await tools.Move("Alice", target: "Tomas", run: true, cancellationToken: ct);
            Assert.Contains("arrived", moved, StringComparison.Ordinal);
            var closedShop = await tools.WaitFor(
                "Alice",
                "shop: Bruno's goods",
                gone: true,
                seconds: 5,
                cancellationToken: ct
            );
            Assert.StartsWith("happened", closedShop, StringComparison.Ordinal);

            var talk = await tools.Talk("Alice", "Tomas", ct);
            Assert.Contains("Tomas", talk, StringComparison.Ordinal);
            Assert.Contains("clear three", talk, StringComparison.Ordinal);
            Assert.Contains("1. I'll clear the spiders", talk, StringComparison.Ordinal);
            Assert.Contains("2. Not now", talk, StringComparison.Ordinal);

            var accepted = await tools.Choose("Alice", 1, cancellationToken: ct);
            Assert.Contains("Thank you", accepted, StringComparison.Ordinal);
            var questSeen = await WaitForObserveAsync(tools, "Alice", "Spider patrol", ct);
            Assert.Contains("[active]", questSeen, StringComparison.Ordinal);
            Assert.Contains("Forest spider 0/3", questSeen, StringComparison.Ordinal);

            var closed = await tools.Choose("Alice", 1, cancellationToken: ct);
            Assert.Contains("dialogue: (none)", closed, StringComparison.Ordinal);

            // Enter the wilds and kill three forest spiders.
            var wilds = await tools.Move("Alice", x: 39, y: 14, run: true, cancellationToken: ct);
            Assert.Contains("Old wilds", wilds, StringComparison.Ordinal);

            var ready = string.Empty;
            for (var attempt = 0; attempt < 8 && ready.Length == 0; attempt++)
            {
                var combat = await tools.Attack("Alice", "Forest spider", 30, ct);
                Assert.DoesNotContain("you died", combat, StringComparison.OrdinalIgnoreCase);
                var seen = await tools.Observe("Alice");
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
            var back = await tools.Move("Alice", x: 0, y: 14, run: true, cancellationToken: ct);
            Assert.Contains("Clearing village", back, StringComparison.Ordinal);
            var toTomas = await tools.Move("Alice", target: "Tomas", run: true, cancellationToken: ct);
            Assert.Contains("arrived", toTomas, StringComparison.Ordinal);

            var readyTalk = await tools.Talk("Alice", "Tomas", ct);
            Assert.Contains("Show me the work is done", readyTalk, StringComparison.Ordinal);
            Assert.Contains("1. Here is my report", readyTalk, StringComparison.Ordinal);
            var finished = await tools.Choose("Alice", 1, cancellationToken: ct);
            Assert.Contains("Take this for your trouble", finished, StringComparison.Ordinal);
            var doneSeen = await WaitForObserveAsync(tools, "Alice", "Spider patrol [done]", ct);
            Assert.Contains("Spider patrol [done]", doneSeen, StringComparison.Ordinal);
            var bye = await tools.Choose("Alice", 1, cancellationToken: ct);
            Assert.Contains("dialogue: (none)", bye, StringComparison.Ordinal);

            // Talk to Bruno, open trade, then sell and buy while the shop is open.
            var toBruno = await tools.Move("Alice", target: "Bruno", run: true, cancellationToken: ct);
            Assert.Contains("arrived", toBruno, StringComparison.Ordinal);
            var shopTalk = await tools.Talk("Alice", "Bruno", ct);
            Assert.Contains("Bruno the trader", shopTalk, StringComparison.Ordinal);
            Assert.Contains("1. Trade", shopTalk, StringComparison.Ordinal);
            var trade = await tools.Choose("Alice", choice: 0, ordinal: false, cancellationToken: ct);
            Assert.Contains("shop: Bruno's goods", trade, StringComparison.Ordinal);

            var beforeSell = CountItem(await tools.Observe("Alice"), "Health potion");
            var sold = await tools.Sell("Alice", "Health potion", 1, ct);
            Assert.Contains("sold 1 Health potion for 7", sold, StringComparison.Ordinal);
            await WaitForItemCountAsync(tools, "Alice", "Health potion", beforeSell - 1, ct);

            var finalBuy = await tools.Buy("Alice", "Health potion", 1, ct);
            Assert.Contains("bought 1 Health potion for 15", finalBuy, StringComparison.Ordinal);
            var finalSeen = await WaitForItemCountAsync(tools, "Alice", "Health potion", beforeSell, ct);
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
        var ct = TestContext.Current.CancellationToken;
        await using var session = new PlaySession(new Repository(FindRoot()));
        var tools = new PlayTools(session);
        try
        {
            var started = await tools.StartGame(players: 2, cancellationToken: ct);
            Assert.Contains("Alice", started, StringComparison.Ordinal);
            Assert.Contains("Bruna", started, StringComparison.Ordinal);

            var before = await tools.Observe("Alice");
            Assert.Equal(3, CountItem(before, "Health potion"));
            var dropped = await tools.DropItem("Alice", "Health potion", 1, ct);
            Assert.Contains("dropped 1 Health potion", dropped, StringComparison.Ordinal);
            Assert.Equal(2, CountItem(await tools.Observe("Alice"), "Health potion"));

            var picked = await tools.PickUp("Bruna", cancellationToken: ct);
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
        var ct = TestContext.Current.CancellationToken;
        await using var session = new PlaySession(new Repository(FindRoot()));
        var tools = new PlayTools(session);
        try
        {
            await tools.StartGame(players: 2, cancellationToken: ct);

            var roles = await tools.ListStaffRoles();
            Assert.Contains("Helper", roles, StringComparison.Ordinal);
            Assert.Contains("Moderator", roles, StringComparison.Ordinal);
            var described = await tools.DescribeStaffRole("Helper");
            Assert.Contains("rights:", described, StringComparison.Ordinal);
            Assert.Contains("mute", described, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("readReports", described, StringComparison.OrdinalIgnoreCase);

            var assigned = await tools.AssignStaffRole("Alice", "Helper", ct);
            Assert.DoesNotContain("error[", assigned, StringComparison.Ordinal);
            Assert.Contains("role=", assigned, StringComparison.Ordinal);
            var marked = await WaitForObserveAsync(tools, "Bruna", "[Helper] Alice", ct);
            Assert.Contains("[Helper] Alice", marked, StringComparison.Ordinal);

            var muted = await tools.Mute("Alice", "Bruna", "1h", "spam chat", ct);
            if (!muted.Contains("Muted", StringComparison.Ordinal))
            {
                // Another message can answer first; the server's reply follows.
                muted = await tools.WaitFor("Alice", "Muted", cancellationToken: ct);
            }

            Assert.Contains("Muted", muted, StringComparison.Ordinal);
            Assert.Contains("spam chat", muted, StringComparison.Ordinal);

            var said = await tools.Say("Bruna", "hello there", ct);
            Assert.Contains("REJECTED", said, StringComparison.Ordinal);
            Assert.Contains("Muted", said, StringComparison.Ordinal);

            var reported = await tools.Report("Bruna", "Alice", "rude in chat", ct);
            Assert.Contains("report was sent", reported, StringComparison.OrdinalIgnoreCase);

            var reportsResult = await tools.Reports("Alice", cancellationToken: ct);
            Assert.DoesNotContain("not allowed", reportsResult, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("rude in chat", reportsResult, StringComparison.Ordinal);

            var banned = await tools.Ban("Alice", "Bruna", "1h", "rude", ct);
            Assert.Contains("not allowed", banned, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("ban", banned, StringComparison.OrdinalIgnoreCase);

            var revoked = await tools.RevokeStaffRole("Alice", ct);
            Assert.DoesNotContain("error[", revoked, StringComparison.Ordinal);
            Assert.Contains("account=", revoked, StringComparison.Ordinal);

            var refused = await tools.Reports("Alice", cancellationToken: ct);
            Assert.Contains("not allowed", refused, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("see reports", refused, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await tools.StopGame();
        }
    }

    private static async Task<string> WaitForObserveAsync(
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
                return observed;
            }

            if (started.Elapsed > TimeSpan.FromSeconds(20))
            {
                Assert.Fail($"'{text}' did not appear in:\n{observed}");
            }

            await Task.Delay(100, cancellationToken);
        }
    }

    // A command is answered before the bag it changed is observed.
    private static async Task<string> WaitForItemCountAsync(
        PlayTools tools,
        string player,
        string item,
        int count,
        CancellationToken cancellationToken
    )
    {
        var started = Stopwatch.StartNew();
        while (true)
        {
            var observed = await tools.Observe(player);
            if (CountItem(observed, item) == count)
            {
                return observed;
            }

            if (started.Elapsed > TimeSpan.FromSeconds(20))
            {
                Assert.Fail($"{item} did not reach {count} in:\n{observed}");
            }

            await Task.Delay(100, cancellationToken);
        }
    }

    private static async Task HealAsync(
        PlayTools tools,
        string player,
        string observed,
        CancellationToken cancellationToken
    )
    {
        // Keep one potion for the later sell step.
        for (var dose = 0; dose < 2 && Health(observed) < 100 && CountItem(observed, "Health potion") > 1; dose++)
        {
            var before = Health(observed);
            var used = await tools.UseItem(player, "Health potion", cancellationToken);
            Assert.DoesNotContain("REJECTED", used, StringComparison.Ordinal);
            observed = await WaitForHealthAsync(tools, player, before, cancellationToken);
        }
    }

    private static async Task<string> WaitForHealthAsync(
        PlayTools tools,
        string player,
        int before,
        CancellationToken cancellationToken
    )
    {
        var started = Stopwatch.StartNew();
        while (true)
        {
            var observed = await tools.Observe(player);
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
        var match = Regex.Match(observe, @", hp (\d+)/");
        return match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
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
