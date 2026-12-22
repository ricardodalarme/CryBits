using System.Diagnostics;
using System.Globalization;
using System.Text;
using CryBits.Client.Composition.Session;
using CryBits.Client.Runtime.Events;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Presentation.Views;

namespace CryBits.Mcp;

/// <summary>
/// One running game: the server and its players. The replica is not thread safe, so everything that reads or
/// writes it goes through <see cref="With{T}"/>, which also guards the background pump.
/// </summary>
public sealed class PlaySession(Repository repository) : IAsyncDisposable
{
    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly Dictionary<string, Player> _players = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<EntityKey, string> _names = [];
    private CancellationTokenSource? _pumping;
    private Task _pump = Task.CompletedTask;

    /// <summary>The engine checkout.</summary>
    public Repository Repository => repository;

    /// <summary>The running server.</summary>
    /// <exception cref="InvalidOperationException">No game is running.</exception>
    public DevServer Server => _server ?? throw new InvalidOperationException("No game is running. Call start_game.");

    private DevServer? _server;

    private ContentSnapshot Content { get; set; } = ContentSnapshot.Empty;

    /// <summary>Starts a fresh server, replacing any running game.</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await StopAsync().ConfigureAwait(false);
        _server = await DevServer.StartAsync(repository, cancellationToken).ConfigureAwait(false);
        _pumping = new CancellationTokenSource();
        _pump = PumpAsync(_pumping.Token);
    }

    /// <summary>Stops the players and the server.</summary>
    public async Task StopAsync()
    {
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_pumping is not null)
            {
                await _pumping.CancelAsync().ConfigureAwait(false);
                await _pump.ConfigureAwait(false);
                _pumping.Dispose();
                _pumping = null;
            }

            foreach (string name in _players.Keys.ToArray())
            {
                await LeaveAsync(name).ConfigureAwait(false);
            }

            _server?.Dispose();
            _server = null;
            _names.Clear();
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>Brings a player into the world, retrying while a new server is still starting.</summary>
    public async Task<Player> JoinAsync(string name, bool register, CancellationToken cancellationToken)
    {
        DevServer server = Server;
        var waited = Stopwatch.StartNew();
        Player? player = null;
        while (player is null)
        {
            try
            {
                player = await Player.JoinAsync(name, server, register, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException) when (server.IsRunning && waited.Elapsed < TimeSpan.FromSeconds(30))
            {
                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException exception)
            {
                throw new InvalidOperationException($"{name} could not join: {exception.Message}\n{server.Log(15)}", exception);
            }
        }

        lock (_lock)
        {
            _players[name] = player;
            Content = player.Content.Snapshot ?? Content;
        }

        if (!await UntilAsync(() => With(() => player.Self is not null), 10, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"{name} entered but never received its own character.\n{server.Log(15)}");
        }

        return player;
    }

    /// <summary>Removes a player, saving its character on the server.</summary>
    public async Task LeaveAsync(string name)
    {
        Player? player;
        lock (_lock)
        {
            _players.Remove(name, out player);
        }

        if (player is not null)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Finds a player by character name.</summary>
    public Player Find(string name) => With(() => _players.TryGetValue(name, out Player? player)
        ? player
        : throw new InvalidOperationException($"No player '{name}'. Players: {string.Join(", ", _players.Keys)}."));

    /// <summary>Reads or changes game state while the pump is paused.</summary>
    public T With<T>(Func<T> read)
    {
        lock (_lock)
        {
            return read();
        }
    }

    /// <summary>Starts a send while the pump is paused and waits for it outside.</summary>
    public async Task SendAsync(Func<Task<ClientCommandResult>> send)
    {
        Task<ClientCommandResult> sending = With(send);
        ClientCommandResult result = await sending.ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(result.Error);
        }
    }

    /// <summary>Waits until a condition holds.</summary>
    public static async Task<bool> UntilAsync(Func<bool> done, double seconds, CancellationToken cancellationToken)
    {
        var waited = Stopwatch.StartNew();
        while (!done())
        {
            if (waited.Elapsed.TotalSeconds >= seconds)
            {
                return false;
            }

            await Task.Delay(25, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>The messages a player received since the last report. Call inside <see cref="With{T}"/>.</summary>
    public static string News(Player player)
    {
        var fresh = player.Messages.Skip(player.Reported).ToList();
        player.Reported = player.Messages.Count;
        return fresh.Count == 0 ? "(no new messages)" : string.Join('\n', fresh.TakeLast(30));
    }

    /// <summary>One line about the player. Call inside <see cref="With{T}"/>.</summary>
    public string Status(Player player)
    {
        if (player.Self is not { } self)
        {
            return $"{player.Name}: not in the world (session {player.Session.Session.State}).";
        }

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{player.Name} at {Where(self.Position)} facing {self.Position.Facing}");
        text.Append(CultureInfo.InvariantCulture, $", hp {self.Vitals.Hp}/{self.Vitals.MaxHp} mp {self.Vitals.Mp}/{self.Vitals.MaxMp}");
        if (self.Progression is { } progress)
        {
            text.Append(CultureInfo.InvariantCulture, $", level {progress.Level} xp {progress.Experience} stat points {progress.StatPoints}");
        }

        return text.ToString();
    }

    /// <summary>Everything the player can see. Call inside <see cref="With{T}"/>.</summary>
    public string Observe(Player player)
    {
        var text = new StringBuilder();
        text.AppendLine(Status(player));
        if (player.Self is not { } self)
        {
            return text.ToString();
        }

        text.Append("map: ").AppendLine(Walking.MapName(Content));
        if (self.Progression is { } progress)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"str {progress.Strength} end {progress.Endurance} int {progress.Intelligence} agi {progress.Agility} wil {progress.Will}");
        }

        text.Append("inventory: ").AppendLine(Slots(self.Inventory));
        text.Append("equipped: ").AppendLine(Slots(self.Equipment));
        text.AppendLine("nearby (tiles away):");
        foreach (ReplicaEntity entity in player.World.Entities
            .Where(entity => entity.Key != self.Key)
            .OrderBy(entity => Distance(entity, self))
            .Take(25))
        {
            text.Append(CultureInfo.InvariantCulture, $"  #{entity.WireId.Value} {entity.Kind} {Label(entity)} at {Where(entity.Position)} ({Distance(entity, self)})");
            if (entity.Kind != EntityKind.GroundItem && entity.Vitals.MaxHp > 0)
            {
                text.Append(CultureInfo.InvariantCulture, $" hp {entity.Vitals.Hp}/{entity.Vitals.MaxHp}");
            }

            text.AppendLine();
        }

        text.AppendLine("new messages:").Append(News(player));
        return text.ToString();
    }

    /// <summary>The entity named by <c>#number</c> or by the nearest one whose name contains the text.</summary>
    public ReplicaEntity Target(Player player, string target, EntityKind? kind = null)
    {
        ReplicaEntity self = player.Self ?? throw new InvalidOperationException($"{player.Name} is not in the world.");
        ReplicaEntity? found = target.StartsWith('#') && uint.TryParse(target.AsSpan(1), CultureInfo.InvariantCulture, out uint id)
            ? player.World.Entities.FirstOrDefault(entity => entity.WireId.Value == id)
            : player.World.Entities
                .Where(entity => entity.Key != self.Key && (kind is null || entity.Kind == kind)
                    && Label(entity).Contains(target, StringComparison.OrdinalIgnoreCase))
                .OrderBy(entity => Distance(entity, self))
                .FirstOrDefault();
        return found ?? throw new InvalidOperationException($"{player.Name} sees no '{target}'.");
    }

    /// <summary>The item definition whose name contains the text.</summary>
    public ItemDefinition Item(string name) =>
        Content.Definitions.Items.Items.FirstOrDefault(item => Text(item.Name).Contains(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException(
            $"No item '{name}'. Items: {string.Join(", ", Content.Definitions.Items.Items.Select(item => Text(item.Name)))}.");

    /// <summary>The shop that offers an item.</summary>
    public ShopDefinition ShopSelling(ItemDefinition item) =>
        Content.Definitions.Shops.Items.FirstOrDefault(shop => shop.Items.Any(entry => entry.Item == item.Id))
        ?? Content.Definitions.Shops.Items.FirstOrDefault()
        ?? throw new InvalidOperationException("The game has no shop.");

    /// <summary>The loaded game content.</summary>
    public ContentSnapshot Snapshot => Content;

    /// <summary>The slot of the first inventory item whose name contains the text.</summary>
    public int Slot(Player player, string item)
    {
        InventoryView? inventory = player.Self?.Inventory;
        for (var index = 0; inventory is not null && index < inventory.Slots.Length; index++)
        {
            if (!inventory[index].IsEmpty && ItemName(inventory[index].Item).Contains(item, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        throw new InvalidOperationException($"{player.Name} has no '{item}'. Inventory: {Slots(inventory)}.");
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _lifecycle.Dispose();
    }

    private static string Where(PositionView position) =>
        string.Create(CultureInfo.InvariantCulture, $"({position.Tile.X},{position.Tile.Y})");

    private static int Distance(ReplicaEntity first, ReplicaEntity second) => Math.Max(
        Math.Abs(first.Position.Tile.X - second.Position.Tile.X),
        Math.Abs(first.Position.Tile.Y - second.Position.Tile.Y));

    private string Text(LocalizationKey key) => Content.Localization.Get(key);

    private string ItemName(ContentId<ItemDefinition> id) =>
        Content.Definitions.Items.TryGet(id, out ItemDefinition? item) ? Text(item.Name) : "unknown item";

    private string Label(ReplicaEntity entity)
    {
        if (entity.GroundItem is { } ground)
        {
            return $"{ItemName(ground.Item)} x{ground.Amount}";
        }

        if (entity.Npc is { } npc && Content.Definitions.Npcs.TryGet(npc, out NpcDefinition? definition))
        {
            return Text(definition.Name);
        }

        return entity.Profile is { } profile ? profile.Name : entity.Kind.ToString();
    }

    /// <summary>The filled slots as one line.</summary>
    public string Slots(InventoryView? inventory)
    {
        if (inventory is null)
        {
            return "(not received)";
        }

        var filled = inventory.Slots
            .Select((slot, index) => slot.IsEmpty ? null : $"[{index}] {ItemName(slot.Item)} x{slot.Amount}")
            .Where(static line => line is not null)
            .ToList();
        return filled.Count == 0 ? "(empty)" : string.Join(", ", filled);
    }

    private string Who(EntityKey key) => _names.GetValueOrDefault(key, key.IsEmpty ? "nobody" : "someone");

    private string? Describe(Player player, ClientEvent happened) => happened.Kind switch
    {
        ClientEventKind.Chat => $"chat {Who(happened.Subject)}: {happened.Message}",
        ClientEventKind.Damage => $"{Who(happened.Subject)} hit {Who(happened.Target)} for {happened.Amount}{(happened.Detail != 0 ? " (critical)" : "")}",
        ClientEventKind.EntityDied => $"{Who(happened.Subject)} died (killer: {Who(happened.Target)})",
        ClientEventKind.LevelUp => $"{Who(happened.Subject)} reached level {happened.Amount}",
        ClientEventKind.Shop => $"shop: {Who(happened.Subject)} traded {happened.Amount} {ItemName(happened.Item)} for {happened.Price}",
        ClientEventKind.CommandRejected => $"REJECTED by server: {(CryBits.Client.Runtime.Events.CommandRejectionReason)happened.Detail}",
        // A keyframe spawns everything again, so only the first sight of an item is news.
        ClientEventKind.EntitySpawned when player.World.TryGet(happened.Subject, out ReplicaEntity? seen) && seen.GroundItem is not null
            && player.SeenDrops.Add(seen.Key) => $"item on the ground: {Label(seen)} at {Where(seen.Position)}",
        _ => null,
    };

    private async Task PumpAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            lock (_lock)
            {
                foreach (Player player in _players.Values)
                {
                    foreach (ReplicaEntity entity in player.World.Entities)
                    {
                        _names[entity.Key] = Label(entity);
                    }

                    player.Pump(Describe);
                }
            }

            try
            {
                await Task.Delay(15, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
