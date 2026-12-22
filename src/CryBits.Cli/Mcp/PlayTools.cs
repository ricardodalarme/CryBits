using System.ComponentModel;
using System.Globalization;
using CryBits.Content.Definitions;
using CryBits.Core.Math;
using CryBits.Presentation.Views;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace CryBits.Mcp;

/// <summary>The play tools. Their names are a public interface (ADR-084).</summary>
[McpServerToolType]
public sealed class PlayTools(PlaySession game)
{
    private static readonly string[] Names = ["Alice", "Bruna", "Carla", "Dario"];

    [McpServerTool(Name = "start_game"), Description("Build the sample game, start a real server with an empty database and join players. Replaces a running game. Takes up to a minute after code changes.")]
    public Task<string> StartGame(
        [Description("How many players to join, 0 to 4")] int players = 2,
        CancellationToken cancellationToken = default) => Run(async () =>
    {
        await game.StartAsync(cancellationToken).ConfigureAwait(false);
        var joined = new List<string>();
        foreach (string name in Names.Take(Math.Clamp(players, 0, Names.Length)))
        {
            Player player = await game.JoinAsync(name, register: true, cancellationToken).ConfigureAwait(false);
            joined.Add(game.With(() => game.Status(player)));
        }

        return $"server on 127.0.0.1:{game.Server.Port}\n{string.Join('\n', joined)}";
    });

    [McpServerTool(Name = "add_player"), Description("Create an account and character and join the running game.")]
    public Task<string> AddPlayer(
        [Description("Character name, letters only, at least 3")] string name,
        CancellationToken cancellationToken = default) => Run(async () =>
    {
        Player player = await game.JoinAsync(name, register: true, cancellationToken).ConfigureAwait(false);
        return game.With(() => game.Observe(player));
    });

    [McpServerTool(Name = "observe"), Description("What one player sees: own state, inventory, nearby characters and items, new messages.")]
    public Task<string> Observe(string player) => Run(() =>
    {
        Player who = game.Find(player);
        return Task.FromResult(game.With(() => game.Observe(who)));
    });

    [McpServerTool(Name = "move"), Description("Walk to a tile (x and y) or next to a target (#id or part of its name). Walks around walls.")]
    public Task<string> Move(
        string player,
        int? x = null,
        int? y = null,
        string? target = null,
        bool run = false,
        CancellationToken cancellationToken = default) => Run(async () =>
    {
        Player who = game.Find(player);
        Func<WorldPosition> goal;
        var reach = Walking.OnSpot;
        if (target is not null)
        {
            ReplicaEntity entity = game.With(() => game.Target(who, target));
            reach = entity.Kind == EntityKind.GroundItem ? Walking.OnSpot : Walking.Beside;
            goal = () => entity.Position.World;
        }
        else
        {
            var tile = new TilePosition(
                x ?? throw new InvalidOperationException("Give x and y, or a target."),
                y ?? throw new InvalidOperationException("Give x and y, or a target."));
            goal = () => tile.ToWorldCenter();
        }

        string ended = await Walking.ToAsync(game, who, goal, reach, run, 30, cancellationToken).ConfigureAwait(false);
        return game.With(() => $"{ended}\n{game.Status(who)}\n{PlaySession.News(who)}");
    });

    [McpServerTool(Name = "say"), Description("Say something to nearby players.")]
    public Task<string> Say(string player, string text, CancellationToken cancellationToken = default) =>
        Act(player, who => who.Session.SendChatAsync(text, cancellationToken), cancellationToken);

    [McpServerTool(Name = "attack"), Description("Walk next to a target and attack it until it dies, you die or the swings run out.")]
    public Task<string> Attack(
        string player,
        [Description("#id or part of a name")] string target,
        int swings = 30,
        CancellationToken cancellationToken = default) => Run(async () =>
    {
        Player who = game.Find(player);
        ReplicaEntity enemy = game.With(() => game.Target(who, target));
        var done = 0;
        var ended = "ran out of swings";
        while (done < swings)
        {
            if (game.With(() => enemy.Vitals.Hp <= 0 || !who.World.TryGet(enemy.Key, out _)))
            {
                ended = "target is dead or gone";
                break;
            }

            if (game.With(() => who.Self is not { } self || self.Vitals.Hp <= 0))
            {
                ended = "you died";
                break;
            }

            string walked = await Walking.ToAsync(game, who, () => enemy.Position.World, Walking.Beside, run: false, 10, cancellationToken).ConfigureAwait(false);
            if (walked != "arrived")
            {
                ended = walked;
                break;
            }

            await game.SendAsync(() => who.Session.AttackAsync(enemy.Key, cancellationToken)).ConfigureAwait(false);
            done++;
            await Task.Delay(850, cancellationToken).ConfigureAwait(false);
        }

        await Task.Delay(300, cancellationToken).ConfigureAwait(false);
        return game.With(() => $"{done} swings, {ended}\n{game.Status(who)}\n{PlaySession.News(who)}");
    });

    [McpServerTool(Name = "pick_up"), Description("Walk to an item on the ground and pick it up. Without a target, the nearest item.")]
    public Task<string> PickUp(string player, string target = "", CancellationToken cancellationToken = default) => Run(async () =>
    {
        Player who = game.Find(player);
        ReplicaEntity item = game.With(() => game.Target(who, target, EntityKind.GroundItem));
        string walked = await Walking.ToAsync(game, who, () => item.Position.World, Walking.OnSpot, run: false, 20, cancellationToken).ConfigureAwait(false);
        await game.SendAsync(() => who.Session.PickUpAsync(item.Key, cancellationToken)).ConfigureAwait(false);
        bool gone = await PlaySession.UntilAsync(() => game.With(() => !who.World.TryGet(item.Key, out _)), 2, cancellationToken).ConfigureAwait(false);
        return game.With(() => $"{walked}, {(gone ? "picked up" : "the item is still there")}\n{Inventory(who)}");
    });

    [McpServerTool(Name = "buy"), Description("Buy an item from the shop that sells it. Stand next to the trader first.")]
    public Task<string> Buy(string player, string item, int amount = 1, CancellationToken cancellationToken = default) => Run(async () =>
    {
        ItemDefinition wanted = game.With(() => game.Item(item));
        ShopDefinition shop = game.With(() => game.ShopSelling(wanted));
        return await Act(player, who => who.Session.BuyAsync(shop.Id, wanted.Id, amount, cancellationToken), cancellationToken).ConfigureAwait(false);
    });

    [McpServerTool(Name = "sell"), Description("Sell an item from the inventory to a shop.")]
    public Task<string> Sell(string player, string item, int amount = 1, CancellationToken cancellationToken = default) => Run(async () =>
    {
        ItemDefinition wanted = game.With(() => game.Item(item));
        ShopDefinition shop = game.With(() => game.ShopSelling(wanted));
        return await Act(player, who => who.Session.SellAsync(shop.Id, wanted.Id, amount, cancellationToken), cancellationToken).ConfigureAwait(false);
    });

    [McpServerTool(Name = "use_item"), Description("Use an inventory item, such as a potion.")]
    public Task<string> UseItem(string player, string item, CancellationToken cancellationToken = default) =>
        Act(player, who => who.Session.UseItemAsync(game.Slot(who, item), cancellationToken), cancellationToken);

    [McpServerTool(Name = "equip"), Description("Equip an inventory item.")]
    public Task<string> Equip(string player, string item, CancellationToken cancellationToken = default) =>
        Act(player, who => who.Session.EquipAsync(game.Slot(who, item), cancellationToken), cancellationToken);

    [McpServerTool(Name = "allocate_stat"), Description("Spend one stat point: strength, endurance, intelligence, agility or will.")]
    public Task<string> AllocateStat(string player, string attribute, CancellationToken cancellationToken = default) => Run(() =>
        Enum.TryParse(attribute, ignoreCase: true, out AttributeKind kind) && Enum.IsDefined(kind)
            ? Act(player, who => who.Session.AllocateStatAsync(kind, cancellationToken), cancellationToken)
            : throw new InvalidOperationException("Unknown attribute."));

    [McpServerTool(Name = "wait_for"), Description("Wait until a new message or the player's observation contains a text, instead of guessing a time.")]
    public Task<string> WaitFor(
        string player,
        string text,
        [Description("Wait for the text to disappear instead")] bool gone = false,
        double seconds = 30,
        CancellationToken cancellationToken = default) => Run(async () =>
    {
        Player who = game.Find(player);
        int from = game.With(() => who.Reported);
        bool Holds() => game.With(() =>
        {
            int reported = who.Reported;
            who.Reported = from;
            bool contains = game.Observe(who).Contains(text, StringComparison.OrdinalIgnoreCase);
            who.Reported = reported;
            return contains != gone;
        });
        bool found = await PlaySession.UntilAsync(Holds, seconds, cancellationToken).ConfigureAwait(false);
        string result = found ? "happened" : string.Create(CultureInfo.InvariantCulture, $"not within {seconds}s");
        return game.With(() => $"{result}\n{game.Observe(who)}");
    });

    [McpServerTool(Name = "leave"), Description("Disconnect one player. Join again with rejoin to test saving.")]
    public Task<string> Leave(string player) => Run(async () =>
    {
        game.Find(player);
        await game.LeaveAsync(player).ConfigureAwait(false);
        return $"{player} left";
    });

    [McpServerTool(Name = "rejoin"), Description("Log an existing account back in.")]
    public Task<string> Rejoin(string player, CancellationToken cancellationToken = default) => Run(async () =>
    {
        Player who = await game.JoinAsync(player, register: false, cancellationToken).ConfigureAwait(false);
        return game.With(() => game.Observe(who));
    });

    [McpServerTool(Name = "screenshot"), Description("Picture of a real client window for one player. The player logs out, the window logs in, then the player returns.")]
    public Task<ImageContentBlock> Screenshot(
        string player,
        [Description("Windows to open: inventory, character, equipment (comma separated)")] string open = "",
        CancellationToken cancellationToken = default) => Run(async () =>
    {
        string name = game.Find(player).Name;
        string account = game.Find(player).Account;
        await game.LeaveAsync(name).ConfigureAwait(false);
        try
        {
            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            byte[] picture = await game.Server.PictureAsync(game.Repository, account, name, open, cancellationToken).ConfigureAwait(false);
            return ImageContentBlock.FromBytes(picture, "image/png");
        }
        finally
        {
            await game.JoinAsync(name, register: false, cancellationToken).ConfigureAwait(false);
        }
    });

    [McpServerTool(Name = "server_log"), Description("The newest lines the server wrote.")]
    public Task<string> ServerLog(int lines = 40) => Run(() => Task.FromResult(game.Server.Log(lines)));

    [McpServerTool(Name = "stop_game"), Description("Disconnect the players and stop the server.")]
    public Task<string> StopGame() => Run(async () =>
    {
        await game.StopAsync().ConfigureAwait(false);
        return "stopped";
    });

    // The SDK hides exception text from the client unless it is an McpException, and the agent needs it.
    private static async Task<T> Run<T>(Func<Task<T>> tool)
    {
        try
        {
            return await tool().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or InvalidDataException)
        {
            throw new McpException(exception.Message);
        }
    }

    private Task<string> Act(
        string player,
        Func<Player, Task<CryBits.Client.Composition.Session.ClientCommandResult>> send,
        CancellationToken cancellationToken) => Run(async () =>
    {
        Player who = game.Find(player);
        await game.SendAsync(() => send(who)).ConfigureAwait(false);
        await Task.Delay(400, cancellationToken).ConfigureAwait(false);
        return game.With(() => $"{game.Status(who)}\n{Inventory(who)}\n{PlaySession.News(who)}");
    });

    private string Inventory(Player player) => "inventory: " + game.Slots(player.Self?.Inventory);
}
