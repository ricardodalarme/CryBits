using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using CryBits.Client.Bank;
using CryBits.Client.Chat;
using CryBits.Client.Combat;
using CryBits.Client.Commands;
using CryBits.Client.Crafting;
using CryBits.Client.Dialogues;
using CryBits.Client.Events;
using CryBits.Client.Progression;
using CryBits.Client.Quests;
using CryBits.Client.Replication;
using CryBits.Client.Shops;
using CryBits.Client.Trade;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Localization;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Rendering.Views;

namespace CryBits.Cli.Mcp.Play;

/// <summary>
/// One running game: the server and its players. The replica is not thread safe, so everything that reads or
/// writes it goes through <see cref="With{T}"/>, which also guards the background pump.
/// </summary>
public sealed class PlaySession(Repository repository) : IAsyncDisposable
{
    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly Dictionary<string, Player> _players = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly Dictionary<EntityKey, string> _names = [];
    private readonly Dictionary<string, PlayClientWindow> _windows = [with(StringComparer.OrdinalIgnoreCase)];
    private CancellationTokenSource? _pumping;
    private Task _pump = Task.CompletedTask;

    /// <summary>The engine checkout.</summary>
    public Repository Repository => repository;

    /// <summary>The running server.</summary>
    /// <exception cref="InvalidOperationException">No game is running.</exception>
    public DevServer Server => _server ?? throw new InvalidOperationException("No game is running. Call start_game.");

    private DevServer? _server;

    internal ContentSnapshot Content { get; private set; } = ContentSnapshot.Empty;

    /// <summary>The deterministic world seed of the running development server.</summary>
    public ulong Seed { get; private set; } = 1;

    /// <summary>Starts a fresh server with the default seed, replacing any running game.</summary>
    public Task StartAsync(CancellationToken cancellationToken) => StartAsync(1, cancellationToken);

    /// <summary>Starts a fresh development server with a world seed, replacing any running game.</summary>
    /// <param name="seed">The deterministic world seed.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <param name="module">A module of the sample game to build and add, or empty for none.</param>
    public async Task StartAsync(ulong seed, CancellationToken cancellationToken, string module = "")
    {
        await StopAsync().ConfigureAwait(false);
        _server = await DevServer.StartAsync(repository, seed, cancellationToken, module).ConfigureAwait(false);
        Seed = seed;
        _pumping = new CancellationTokenSource();
        _pump = PumpAsync(_pumping.Token);
    }

    /// <summary>Pauses the development tick loop.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The server's pause confirmation.</returns>
    public Task<string> PauseAsync(CancellationToken cancellationToken = default) =>
        Server.PauseAsync(cancellationToken);

    /// <summary>Resumes the development tick loop.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The server's resume confirmation.</returns>
    public Task<string> ResumeAsync(CancellationToken cancellationToken = default) =>
        Server.ResumeAsync(cancellationToken);

    /// <summary>Runs a number of ticks on the development server, pausing first when needed.</summary>
    /// <param name="ticks">The positive number of ticks.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The last tick that completed.</returns>
    public Task<long> StepTicksAsync(int ticks, CancellationToken cancellationToken = default) =>
        Server.StepAsync(ticks, cancellationToken);

    /// <summary>Sets the world seed by restarting the development server and rejoining its players.</summary>
    /// <param name="seed">The deterministic world seed.</param>
    /// <param name="cancellationToken">Cancels the restart.</param>
    /// <returns>A summary of the restart and rejoined players.</returns>
    public async Task<string> SetSeedAsync(ulong seed, CancellationToken cancellationToken = default)
    {
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_server is null)
            {
                Seed = seed;
                return $"No game is running. The next start_game uses seed {seed}.";
            }

            string[] names = [.. _players.Keys.Order(StringComparer.Ordinal)];
            if (_pumping is not null)
            {
                await _pumping.CancelAsync().ConfigureAwait(false);
                await _pump.ConfigureAwait(false);
                _pumping.Dispose();
                _pumping = null;
            }

            foreach (var window in _windows.Keys.ToArray())
            {
                CloseWindow(window);
            }

            Player[] old = [.. _players.Values];
            _players.Clear();
            foreach (var player in old)
            {
                await player.DisposeAsync().ConfigureAwait(false);
            }

            _names.Clear();
            await _server.RestartAsync(seed, cancellationToken).ConfigureAwait(false);
            Seed = seed;
            _pumping = new CancellationTokenSource();
            _pump = PumpAsync(_pumping.Token);

            var rejoined = new List<string>();
            foreach (var name in names)
            {
                var player = await JoinAsync(name, register: false, cancellationToken).ConfigureAwait(false);
                rejoined.Add(With(() => Status(player)));
            }

            return rejoined.Count == 0
                ? $"Seed set to {seed}. The development server restarted."
                : $"Seed set to {seed}. The development server restarted and rejoined {names.Length} player(s).\n{string.Join('\n', rejoined)}";
        }
        finally
        {
            _lifecycle.Release();
        }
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

            foreach (var name in _windows.Keys.ToArray())
            {
                CloseWindow(name);
            }

            foreach (var name in _players.Keys.ToArray())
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

    /// <summary>Keeps a client window until it or the game is closed.</summary>
    /// <param name="player">The name it was opened with.</param>
    /// <param name="window">The window.</param>
    /// <returns>The window.</returns>
    public PlayClientWindow OpenWindow(string player, PlayClientWindow window) => _windows[player] = window;

    /// <summary>The open window of a name.</summary>
    /// <param name="player">The name it was opened with.</param>
    /// <returns>The window.</returns>
    /// <exception cref="InvalidOperationException">No window is open for the name.</exception>
    public PlayClientWindow Window(string player) =>
        _windows.TryGetValue(player, out var window)
            ? window
            : throw new InvalidOperationException($"No window is open for '{player}'. Call open_window.");

    /// <summary>Closes the window of a name, if one is open.</summary>
    /// <param name="player">The name it was opened with.</param>
    public void CloseWindow(string player)
    {
        if (_windows.Remove(player, out var window))
        {
            window.Dispose();
        }
    }

    /// <summary>Brings a player into the world.</summary>
    public async Task<Player> JoinAsync(string name, bool register, CancellationToken cancellationToken)
    {
        var server = Server;
        if (With(() => _players.ContainsKey(name)))
        {
            throw new InvalidOperationException($"{name} is already playing.");
        }

        Player player;
        try
        {
            player = await Player.JoinAsync(name, server, register, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException exception)
        {
            throw new InvalidOperationException(
                $"{name} could not join: {exception.Message}\n{server.Log(15)}",
                exception
            );
        }

        lock (_lock)
        {
            _players[name] = player;
            Content = player.Content.Snapshot ?? Content;
        }

        if (!await UntilAsync(() => With(() => player.Self is not null), 10, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException(
                $"{name} entered but never received its own character.\n{server.Log(15)}"
            );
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
    public Player Find(string name) =>
        With(() =>
            _players.TryGetValue(name, out var player)
                ? player
                : throw new InvalidOperationException(
                    $"No player '{name}'. Players: {string.Join(", ", _players.Keys)}."
                )
        );

    /// <summary>Returns the account name of a joined player, or the value unchanged when it is already an account name.</summary>
    public string ResolveAccount(string nameOrAccount) =>
        With(() => _players.TryGetValue(nameOrAccount, out var player) ? player.Account : nameOrAccount);

    /// <summary>The localized name of a staff role, or its key when the game defines no text.</summary>
    public string StaffRoleName(StaffRoleDefinition role) => Text(role.Name);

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
        if (Server.IsPaused)
        {
            throw new InvalidOperationException(
                "The development server is paused. Use step_ticks or resume before sending commands."
            );
        }

        var sending = With(send);
        var result = await sending.ConfigureAwait(false);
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
        text.Append(
            CultureInfo.InvariantCulture,
            $"{player.Name} at {Where(self.Position)} facing {self.Position.Facing}"
        );
        if (self.Position.Floor != Floors.Ground)
        {
            text.Append(", up on a bridge");
        }

        text.Append(
            CultureInfo.InvariantCulture,
            $", hp {self.Vitals.Hp}/{self.Vitals.MaxHp} mp {self.Vitals.Mp}/{self.Vitals.MaxMp}"
        );
        if (self.Progression is { } progress)
        {
            text.Append(
                CultureInfo.InvariantCulture,
                $", level {progress.Level} xp {progress.Experience} stat points {progress.StatPoints}"
            );
        }

        if (QuestSummary(player) is { Length: > 0 } quests)
        {
            text.Append(", ").Append(quests);
        }

        return text.ToString();
    }

    /// <summary>The open dialogue and shop as this player's client sees them. Call inside <see cref="With{T}"/>.</summary>
    public string Dialogue(Player player)
    {
        var text = new StringBuilder();
        var screens = player.Screens;
        if (screens.State<DialogueState>().IsOpen)
        {
            text.AppendLine(
                CultureInfo.InvariantCulture,
                $"dialogue: {screens.State<DialogueState>().Speaker}: {screens.State<DialogueState>().Text}"
            );
            if (screens.State<DialogueState>().SingleLine)
            {
                text.AppendLine("  (single line; no choices)");
            }
            else if (screens.State<DialogueState>().Choices.Count == 0)
            {
                text.AppendLine("  (no choices)");
            }
            else
            {
                for (var index = 0; index < screens.State<DialogueState>().Choices.Count; index++)
                {
                    var choice = screens.State<DialogueState>().Choices[index];
                    text.AppendLine(
                        CultureInfo.InvariantCulture,
                        $"  {index + 1}. {choice.Text} (choice {choice.Choice}){(choice.Locked ? " [locked]" : string.Empty)}"
                    );
                }
            }
        }
        else
        {
            text.AppendLine("dialogue: (none)");
        }

        if (screens.Get<ShopWindow>().Shop is { } shop)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"shop: {ShopName(shop)}");
        }

        if (screens.State<BankState>().Current is { } bank)
        {
            var held = bank.Items.Select(stack =>
                string.Create(CultureInfo.InvariantCulture, $"{ItemName(stack.Item)} x{stack.Amount}")
            );
            text.AppendLine(
                CultureInfo.InvariantCulture,
                $"bank ({(bank.Place == BankPlace.Shared ? "account" : "mine")}, {bank.BoughtTabs} bought tabs): {bank.Money} money; {(bank.Items.IsEmpty ? "no items" : string.Join(", ", held))}"
            );
        }

        if (screens.State<CraftingState>().Current is { } station)
        {
            var name = Content.Definitions.CraftingStations.TryGet(station, out var place)
                ? Text(place.Name)
                : "unknown";
            var recipes = Recipes(player, station)
                .Select(recipe =>
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{Text(recipe.Name)} (needs {string.Join(", ", recipe.Ingredients.Select(part => $"{MaterialName(part)} x{part.Amount}"))})"
                    )
                );
            text.AppendLine(CultureInfo.InvariantCulture, $"crafting at {name}: {string.Join("; ", recipes)}");
        }

        var job = screens.State<CraftingState>().Job;
        if (job.IsWorking && Content.Definitions.Recipes.TryGet(job.Recipe, out var making))
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"making {Text(making.Name)}: {job.Remaining} left");
        }

        foreach (var profession in Content.Definitions.Professions.All)
        {
            var (level, into, step) = player.Screens.State<CraftingState>().Practice(profession);
            if (level > 1 || into > 0)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"{Text(profession.Name)}: level {level}, {into}/{step}");
            }
        }

        if (
            player.Screens.State<GatheringState>().Job is { IsWorking: true } gathering
            && Content.Definitions.GatheringSpots.TryGet(gathering.Spot, out var spot)
        )
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"gathering at {Text(spot.Name)}");
        }

        return text.ToString().TrimEnd();
    }

    /// <summary>A recipe the player can work on here whose name contains the text.</summary>
    public RecipeDefinition Recipe(Player player, string name)
    {
        var station = player.Screens.State<CraftingState>().Current;
        var recipes = Recipes(player, station).ToList();
        return recipes.FirstOrDefault(recipe => Text(recipe.Name).Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? recipes.FirstOrDefault(recipe => Text(recipe.Name).Contains(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(
                $"Nothing named '{name}' is made here. Recipes: {string.Join(", ", recipes.Select(recipe => Text(recipe.Name)))}."
            );
    }

    private IEnumerable<RecipeDefinition> Recipes(Player player, ContentId<CraftingStationDefinition>? station) =>
        Content.Definitions.Recipes.Items.Where(recipe =>
            (recipe.Station is null || recipe.Station == station) && player.Screens.State<CraftingState>().Knows(recipe)
        );

    private string MaterialName(RecipeMaterial material) =>
        material.Item is { } item ? ItemName(item)
        : material.Category is { } id && Content.Definitions.ItemCategories.TryGet(id, out var category)
            ? $"any {Text(category.Name)}"
        : "unknown";

    /// <summary>The open trade window as text, or <c>trade: (none)</c>. Call inside <see cref="With{T}"/>.</summary>
    public string Trade(Player player)
    {
        var screens = player.Screens;
        if (
            !screens.State<ClientTradeState>().IsOpen
            && screens.State<ClientTradeState>().Partner.IsEmpty
            && screens.State<ClientTradeState>().Offers.Count == 0
            && screens.State<ClientTradeState>().PartnerOffers.Count == 0
        )
        {
            return "trade: (none)";
        }

        var partner =
            screens.State<ClientTradeState>().Partner.IsEmpty ? "(none)"
            : player.World.TryGet(screens.State<ClientTradeState>().Partner, out var other) ? Label(other)
            : screens.State<ClientTradeState>().Partner.ToString();
        var text = new StringBuilder();
        text.AppendLine(
            CultureInfo.InvariantCulture,
            $"trade: {(screens.State<ClientTradeState>().IsOpen ? "open" : "closed")} with {partner}"
        );
        text.AppendLine(
            CultureInfo.InvariantCulture,
            $"  your offers: {TradeOffers(screens.State<ClientTradeState>().Offers)}"
        );
        text.AppendLine(
            CultureInfo.InvariantCulture,
            $"  their offers: {TradeOffers(screens.State<ClientTradeState>().PartnerOffers)}"
        );
        text.Append(
            CultureInfo.InvariantCulture,
            $"  confirmed: you {screens.State<ClientTradeState>().OwnConfirmed}, them {screens.State<ClientTradeState>().PartnerConfirmed}"
        );
        return text.ToString();
    }

    private string TradeOffers(IReadOnlyList<TradeOfferLine> offers) =>
        offers.Count == 0
            ? "(none)"
            : string.Join(
                ", ",
                offers.Select(offer =>
                    FormattableString.Invariant($"[{offer.InventorySlot}] {ItemName(offer.Item)} x{offer.Amount}")
                )
            );

    /// <summary>The player's accepted quests with progress, readiness and rewards. Call inside <see cref="With{T}"/>.</summary>
    public string Quests(Player player)
    {
        var lines = player.Screens.Get<QuestsWindow>().Quests();
        if (lines.Count == 0)
        {
            return "(none)";
        }

        var text = new StringBuilder();
        foreach (var quest in lines)
        {
            var status =
                quest.Done ? "done"
                : quest.Ready ? "ready to hand in"
                : "active";
            text.AppendLine(CultureInfo.InvariantCulture, $"{quest.Name} [{status}]");
            foreach (var objective in quest.Objectives)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"  {(objective.Met ? "[x]" : "[ ]")} {objective.Text}");
            }

            text.AppendLine(CultureInfo.InvariantCulture, $"  rewards: {quest.Rewards}");
        }

        return text.ToString().TrimEnd();
    }

    /// <summary>The detailed quest log window text. Call inside <see cref="With{T}"/>.</summary>
    public string QuestLog(Player player) => player.Screens.Get<QuestsWindow>().QuestLogText();

    /// <summary>The offered choice index that opens a shop in the open dialogue, or <see langword="null"/>.</summary>
    public int? OpenShopChoice(Player player)
    {
        if (
            player.DialogueId.IsEmpty
            || !Content.Definitions.Get<DialogueDefinition>().TryGet(player.DialogueId, out var dialogue)
            || (uint)player.DialogueNode >= (uint)dialogue.Nodes.Length
        )
        {
            return null;
        }

        var node = dialogue.Nodes[player.DialogueNode];
        foreach (var choice in player.Screens.State<DialogueState>().Choices)
        {
            if (
                !choice.Locked
                && (uint)choice.Choice < (uint)node.Choices.Length
                && node.Choices[choice.Choice].OpensShop
            )
            {
                return choice.Choice;
            }
        }

        return null;
    }

    /// <summary>The nearest visible shopkeeper whose shop matches, or else the nearest trader.</summary>
    public ReplicaEntity Shopkeeper(Player player, ContentId<ShopDefinition> shop)
    {
        var self = player.Self ?? throw new InvalidOperationException($"{player.Name} is not in the world.");
        ReplicaEntity? exact = null;
        ReplicaEntity? any = null;
        var exactDistance = int.MaxValue;
        var anyDistance = int.MaxValue;
        foreach (var entity in player.World.Entities)
        {
            if (
                entity.Kind != EntityKind.Npc
                || entity.Npc is not { } npc
                || !Content.Definitions.Npcs.TryGet(npc, out var definition)
                || definition.Shop is not { } keeperShop
            )
            {
                continue;
            }

            var distance = Distance(entity, self);
            if (keeperShop == shop && distance < exactDistance)
            {
                exact = entity;
                exactDistance = distance;
            }

            if (distance < anyDistance)
            {
                any = entity;
                anyDistance = distance;
            }
        }

        return exact
            ?? any
            ?? throw new InvalidOperationException(
                $"No trader is in sight for {player.Name}. Move closer to a shopkeeper first."
            );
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

        text.Append("map: ").AppendLine(Walking.MapName(Content, player.World.CurrentMap));
        if (self.Progression is { } progress)
        {
            text.AppendLine(
                CultureInfo.InvariantCulture,
                $"str {progress.Strength} end {progress.Endurance} int {progress.Intelligence} agi {progress.Agility} wil {progress.Will}"
            );
        }

        text.Append("inventory: ").AppendLine(Slots(self.Inventory));
        var now = (long)player.World.LastServerTick;
        var spells = string.Join(
            ", ",
            self.Get<Spellbook>()
                .Known.Select(known =>
                    SpellName(known.Spell)
                    + (
                        known.ReadyAtTick.Value > now
                            ? $" (ready in {known.ReadyAtTick.Value - now} ticks)"
                            : string.Empty
                    )
                )
        );
        text.Append("spells: ").AppendLine(spells.Length == 0 ? "(none)" : spells);
        text.Append("equipped: ").AppendLine(Slots(self.Equipment));
        text.AppendLine(Dialogue(player));
        text.Append(Events(player));
        text.AppendLine(Trade(player));
        text.AppendLine("quests:");
        foreach (var line in Quests(player).Split('\n'))
        {
            text.Append("  ").AppendLine(line);
        }

        text.AppendLine("nearby (tiles away):");
        foreach (
            var entity in player
                .World.Entities.Where(entity => entity.Key != self.Key)
                .OrderBy(entity => Distance(entity, self))
                .Take(25)
        )
        {
            text.Append(
                CultureInfo.InvariantCulture,
                $"  #{entity.WireId.Value} {entity.Kind} {Label(entity)} at {Where(entity.Position)} ({Distance(entity, self)})"
            );
            if (entity.Kind != EntityKind.GroundItem && entity.Vitals.MaxHp > 0)
            {
                text.Append(CultureInfo.InvariantCulture, $" hp {entity.Vitals.Hp}/{entity.Vitals.MaxHp}");
            }

            text.AppendLine();
        }

        text.AppendLine("new messages:").Append(News(player));
        return text.ToString();
    }

    /// <summary>The map events the player sees, with the page of each. Call inside <see cref="With{T}"/>.</summary>
    public string Events(Player player)
    {
        if (player.Self is not { } self || !Content.Maps.TryGet(self.Events.Map, out var map))
        {
            return string.Empty;
        }

        var text = new StringBuilder("events (#index name page tile):\n");
        foreach (var seen in self.Events.Seen)
        {
            if (
                seen.Placement >= map.Definition.Events.Length
                || !Content.Definitions.Events.TryGet(map.Definition.Events[seen.Placement].Event, out var definition)
            )
            {
                continue;
            }

            var at = map.Definition.Events[seen.Placement].Position;
            text.AppendLine(
                CultureInfo.InvariantCulture,
                $"  #{seen.Placement} {EventName(definition)} page {seen.Page + 1} at {at.X},{at.Y}"
            );
        }

        return text.ToString();
    }

    /// <summary>The localized name of an event.</summary>
    public string EventName(EventDefinition definition) => Text(definition.Name);

    /// <summary>The entity named by <c>#number</c> or by the nearest one whose name contains the text.</summary>
    /// <param name="player">The player who sees the entity.</param>
    /// <param name="target">The <c>#number</c> alias or part of the entity name.</param>
    /// <param name="kind">The kind to restrict a name search to, or <see langword="null"/> for any.</param>
    /// <returns>The entity, or <see langword="null"/> when the player does not see it now.</returns>
    public ReplicaEntity? FindTarget(Player player, string target, EntityKind? kind = null)
    {
        var self = player.Self ?? throw new InvalidOperationException($"{player.Name} is not in the world.");
        return
            target.StartsWith('#', StringComparison.Ordinal)
            && uint.TryParse(target.AsSpan(1), CultureInfo.InvariantCulture, out var id)
            ? player.World.Entities.FirstOrDefault(entity => entity.WireId.Value == id)
            : player
                .World.Entities.Where(entity =>
                    entity.Key != self.Key
                    && (kind is null || entity.Kind == kind)
                    && (entity.Vitals.MaxHp <= 0 || entity.Vitals.Hp > 0)
                    && Label(entity).Contains(target, StringComparison.OrdinalIgnoreCase)
                )
                .OrderBy(entity => Distance(entity, self))
                .FirstOrDefault();
    }

    /// <summary>The entity named by <c>#number</c> or by the nearest one whose name contains the text.</summary>
    /// <param name="player">The player who sees the entity.</param>
    /// <param name="target">The <c>#number</c> alias or part of the entity name.</param>
    /// <param name="kind">The kind to restrict a name search to, or <see langword="null"/> for any.</param>
    /// <returns>The entity.</returns>
    /// <exception cref="InvalidOperationException">The player does not see the target.</exception>
    public ReplicaEntity Target(Player player, string target, EntityKind? kind = null) =>
        FindTarget(player, target, kind) ?? throw new InvalidOperationException($"{player.Name} sees no '{target}'.");

    /// <summary>The item definition whose name contains the text.</summary>
    public ItemDefinition Item(string name) =>
        Content.Definitions.Items.Items.FirstOrDefault(item =>
            Text(item.Name).Contains(name, StringComparison.OrdinalIgnoreCase)
        )
        ?? throw new InvalidOperationException(
            $"No item '{name}'. Items: {string.Join(", ", Content.Definitions.Items.Items.Select(item => Text(item.Name)))}."
        );

    /// <summary>The shop that offers an item.</summary>
    public ShopDefinition ShopSelling(ItemDefinition item) =>
        Content.Definitions.Shops.Items.FirstOrDefault(shop => shop.Items.Any(entry => entry.Item == item.Id))
        ?? Content.Definitions.Shops.Items.FirstOrDefault()
        ?? throw new InvalidOperationException("The game has no shop.");

    /// <summary>The loaded game content.</summary>
    public ContentSnapshot Snapshot => Content;

    /// <summary>The known spell whose name contains the text.</summary>
    public ContentId<SpellDefinition> Spell(Player player, string name)
    {
        var known = player.Self?.Get<Spellbook>().Known ?? [];
        foreach (var spell in known)
        {
            if (SpellName(spell.Spell).Contains(name, StringComparison.OrdinalIgnoreCase))
            {
                return spell.Spell;
            }
        }

        throw new InvalidOperationException(
            $"{player.Name} does not know '{name}'. Spells: {string.Join(", ", known.Select(spell => SpellName(spell.Spell)))}."
        );
    }

    private string SpellName(ContentId<SpellDefinition> id) =>
        Content.Definitions.Spells.TryGet(id, out var spell) ? Text(spell.Name) : "unknown spell";

    /// <summary>The bank a player has open.</summary>
    public BankContents OpenBank(Player player) =>
        player.Screens.State<BankState>().Current
        ?? throw new InvalidOperationException($"{player.Name} has no bank open. Talk to a banker first.");

    /// <summary>A stack in the open bank whose item name contains the text.</summary>
    public BankStack Banked(Player player, string item) =>
        OpenBank(player)
            .Items.FirstOrDefault(stack => ItemName(stack.Item).Contains(item, StringComparison.OrdinalIgnoreCase))
            is { Amount: > 0 } found
            ? found
            : throw new InvalidOperationException($"The bank holds no '{item}'.");

    /// <summary>The money in a player's bag.</summary>
    public int Money(Player player) =>
        (int)
            Math.Min(
                int.MaxValue,
                player
                    .Self?.Inventory?.Slots.Where(slot =>
                        !slot.IsEmpty
                        && Content.Definitions.Items.TryGet(slot.Item, out var item)
                        && item.Kind == ItemKind.Currency
                    )
                    .Sum(slot => (long)slot.Amount)
                    ?? 0
            );

    /// <summary>The slot of the first inventory item whose name contains the text.</summary>
    public int Slot(Player player, string item)
    {
        var inventory = player.Self?.Inventory;
        for (var index = 0; inventory is not null && index < inventory.Slots.Length; index++)
        {
            if (
                !inventory[index].IsEmpty
                && ItemName(inventory[index].Item).Contains(item, StringComparison.OrdinalIgnoreCase)
            )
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

    private static int Distance(ReplicaEntity first, ReplicaEntity second) =>
        Math.Max(
            Math.Abs(first.Position.Tile.X - second.Position.Tile.X),
            Math.Abs(first.Position.Tile.Y - second.Position.Tile.Y)
        );

    private string Text(LocalizationKey key) => Content.Localization.Get(key);

    private string Filled(Player player, NoticeCommand notice, ImmutableArray<string> values) =>
        TextCodes
            .Fill(
                Text(notice.Text),
                TextCodes.Of(Content.Localization, TextCodes.Keys(notice)),
                values.IsDefault ? [] : values
            )
            .Replace("{name}", player.Name, StringComparison.Ordinal);

    private string ItemName(ContentId<ItemDefinition> id) =>
        Content.Definitions.Items.TryGet(id, out var item) ? Text(item.Name) : "unknown item";

    private string ShopName(ContentId<ShopDefinition> id) =>
        Content.Definitions.Shops.TryGet(id, out var shop) ? Text(shop.Name) : "unknown shop";

    private static string QuestSummary(Player player)
    {
        var active = new List<string>();
        foreach (var quest in player.Screens.Get<QuestsWindow>().Quests())
        {
            if (!quest.Done)
            {
                active.Add($"{quest.Name} ({(quest.Ready ? "ready" : "active")})");
            }
        }

        return active.Count == 0 ? string.Empty : "quests " + string.Join(", ", active);
    }

    private string Label(ReplicaEntity entity)
    {
        if (entity.GroundItem is { } ground)
        {
            return $"{ItemName(ground.Item)} x{ground.Amount}";
        }

        if (entity.Npc is { } npc && Content.Definitions.Npcs.TryGet(npc, out var definition))
        {
            return Text(definition.Name);
        }

        return entity.Profile is { } profile ? profile.DisplayName : entity.Kind.ToString();
    }

    /// <summary>The filled slots as one line.</summary>
    public string Slots(InventoryView? inventory)
    {
        if (inventory is null)
        {
            return "(not received)";
        }

        var filled = inventory
            .Slots.Select((slot, index) => slot.IsEmpty ? null : $"[{index}] {ItemName(slot.Item)} x{slot.Amount}")
            .Where(static line => line is not null)
            .ToList();
        return filled.Count == 0 ? "(empty)" : string.Join(", ", filled);
    }

    private string Who(EntityKey key) => _names.GetValueOrDefault(key, key.IsEmpty ? "nobody" : "someone");

    // Says why the number is what it is, as the combat log does.
    private static string Hit(in DamageRaised happened, string attacker, string target) =>
        happened.Outcome switch
        {
            HitOutcome.Miss => $"{attacker} missed {target}",
            HitOutcome.Dodge => $"{target} dodged {attacker}",
            HitOutcome.Immune => $"{target} is immune to {attacker}",
            HitOutcome.Absorbed => $"{target}'s shield stopped {attacker} ({happened.ShieldAbsorbed})",
            HitOutcome.Heal => $"{attacker} healed {target} for {happened.DamageAmount}",
            HitOutcome.Critical => $"{attacker} hit {target} for {happened.DamageAmount} (critical)",
            HitOutcome.Block => $"{attacker} hit {target} for {happened.DamageAmount} (blocked part)",
            _ => $"{attacker} hit {target} for {happened.DamageAmount}",
        };

    private string? Describe(Player player, ClientEvent happened) =>
        happened switch
        {
            ChatRaised chat => $"chat {Who(chat.Subject)}: {chat.Message}",
            SystemMessageRaised system => $"chat {Who(system.Subject)}: {system.Message}",
            EventCueRaised cue when cue.Page == EventCueEvent.CommandListed => CommandListed(cue),
            EventCueRaised cue => cue.CueCommand(Content) switch
            {
                NoticeCommand notice => $"notice: {Filled(player, notice, cue.TextValues)}",
                SoundCommand played => $"sound: {played.Sound.Value:D}",
                MusicCommand music => music.Music.IsEmpty ? "music: the map's own" : $"music: {music.Music.Value:D}",
                _ => null,
            },
            DamageRaised damage => Hit(damage, Who(damage.Subject), Who(damage.Target)),
            EntityDiedRaised died => $"{Who(died.Subject)} died (killer: {Who(died.Target)})",
            LevelUpRaised level => $"{Who(level.Subject)} reached level {level.Amount}",
            ShopRaised trade =>
                $"shop: {Who(trade.Subject)} {(trade.Bought ? "bought" : "sold")} {trade.Amount} {ItemName(trade.Item)} for {trade.Price}",
            CommandRejectedRaised rejected => $"REJECTED by server: {rejected.Reason}",
            // A keyframe spawns everything again, so only the first sight of an item is news.
            EntitySpawnedRaised
                when player.World.TryGet(happened.Subject, out var seen)
                    && seen.GroundItem is not null
                    && player.SeenDrops.Add(seen.Key) => $"item on the ground: {Label(seen)} at {Where(seen.Position)}",
            _ => null,
        };

    private string? CommandListed(in EventCueRaised happened) =>
        Content.Definitions.Events.TryGet(new ContentId<EventDefinition>(happened.EventId), out var definition)
        && (uint)happened.Page < (uint)definition.Pages.Length
            ? $"command: /{definition.Pages[happened.Page].About}"
            : null;

    /// <summary>Takes over a player joined elsewhere, as a replay does.</summary>
    /// <param name="player">The joined player.</param>
    public void Adopt(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        lock (_lock)
        {
            _players[player.Name] = player;
            Content = player.Content.Snapshot ?? Content;
        }
    }

    /// <summary>Applies what the server sent to every player.</summary>
    public void Pump()
    {
        lock (_lock)
        {
            foreach (var player in _players.Values)
            {
                foreach (var entity in player.World.Entities)
                {
                    _names[entity.Key] = Label(entity);
                }

                player.Pump(Describe);
            }
        }
    }

    private async Task PumpAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            Pump();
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
