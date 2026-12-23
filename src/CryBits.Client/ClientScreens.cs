using System.Globalization;
using CryBits.Client.Session;
using CryBits.Client.Interface;
using CryBits.Client.Settings;
using CryBits.Client;
using CryBits.Client.Events;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;

namespace CryBits.Client;

/// <summary>
/// What the screens show and do. It reads the session and the replica and provides every name the
/// screen files can bind to; it has no drawing in it, so it can be tested without a window.
/// </summary>
public sealed partial class ClientScreens
{
    private readonly LiveClientSession _session;
    private readonly ReplicaWorld _world;
    private readonly ClientUiLocalPlayer _player;
    private readonly Func<ContentSnapshot> _content;
    private readonly ClientEventReader _events;
    private readonly List<string> _chat = [];
    private Func<Task>? _pending;
    private Task _running = Task.CompletedTask;
    private IReadOnlyList<CharacterSummary> _characters = [];
    private int _character;
    private string _notice = string.Empty;
    private long _noticeUntil;

    /// <summary>Creates the model.</summary>
    /// <param name="session">The session the actions use.</param>
    /// <param name="runtime">The runtime whose events fill the chat log.</param>
    /// <param name="world">The replicated world.</param>
    /// <param name="player">Who plays.</param>
    /// <param name="content">The game's content.</param>
    /// <param name="options">The user options file store, or <see langword="null"/> for in-memory defaults.</param>
    public ClientScreens(
        LiveClientSession session,
        ClientRuntime runtime,
        ReplicaWorld world,
        ClientUiLocalPlayer player,
        Func<ContentSnapshot> content,
        ClientOptionsStore? options = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        _session = session;
        _world = world;
        _player = player;
        _content = content;
        _optionsStore = options;
        _options = options?.Load() ?? ClientOptions.Default;
        _events = runtime.Events.Subscribe();
        Bindings = Bind();
    }

    /// <summary>The names screen files can use.</summary>
    public InterfaceBindings Bindings { get; }

    /// <summary>The screen to show: <c>Login</c>, <c>Register</c>, <c>Characters</c> or <c>Hud</c>.</summary>
    public string Screen { get; private set; } = "Login";

    /// <summary>The message of the menu screens.</summary>
    public string Status { get; private set; } = string.Empty;

    /// <summary>The user name typed on the login screen.</summary>
    public Func<(string User, string Password)> Credentials { get; set; } = () => (string.Empty, string.Empty);

    /// <summary>The password typed a second time on the register screen.</summary>
    public Func<string> ConfirmPassword { get; set; } = () => string.Empty;

    /// <summary>The invite code typed on the register screen, or empty on an open server.</summary>
    public Func<string> InviteCode { get; set; } = () => string.Empty;

    /// <summary>The name typed for a new character.</summary>
    public Func<string> NewCharacterName { get; set; } = () => string.Empty;

    /// <summary>Whether the inventory window is open.</summary>
    public bool InventoryOpen { get; set; }

    /// <summary>Whether the equipment window is open.</summary>
    public bool EquipmentOpen { get; set; }

    /// <summary>Whether the character window is open.</summary>
    public bool CharacterOpen { get; set; }

    /// <summary>The open shop, if any.</summary>
    public ContentId<ShopDefinition>? Shop { get; set; }

    /// <summary>The player's replicated entity, once in the world.</summary>
    public ReplicaEntity? Player =>
        _world.TryGet(_player.Key, out ReplicaEntity? entity) ? entity : null;

    private ContentSnapshot Content => _content();

    /// <summary>Finishes the running request and collects what happened since the last frame.</summary>
    public void Update()
    {
        if (_running.IsCompleted)
        {
            if (_running.Exception is { } failure)
            {
                Status = failure.GetBaseException().Message;
                _running = Task.CompletedTask;
            }

            if (_pending is { } next)
            {
                _pending = null;
                _running = next();
            }
        }

        while (_events.TryRead(out ClientEvent raised))
        {
            Record(raised);
        }

        UpdateQuestChanges();
        UpdateGridWaiting();
        UpdatePartyWaiting();
        UpdateTradeWaiting();
    }

    /// <summary>Signs in and moves to the character screen.</summary>
    public void LogIn(string user, string password) => Run(async () =>
    {
        Status = "Signing in...";
        ClientCommandResult result = await _session.LoginAsync(user, password);
        if (!result.Succeeded)
        {
            Status = Friendly(result.Error!);
            return;
        }

        await RefreshCharactersAsync();
        Status = _characters.Count == 0 ? "Create your first character." : string.Empty;
        Screen = "Characters";
    });

    /// <summary>Enters the world with one character.</summary>
    /// <param name="name">The character name, or <see langword="null"/> for the selected one.</param>
    public void Play(string? name = null) => Run(async () =>
    {
        CharacterSummary? chosen = name is null
            ? _characters.ElementAtOrDefault(_character)
            : _characters.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        if (chosen is null)
        {
            Status = "Choose a character first.";
            return;
        }

        Status = "Entering the world...";
        ClientCommandResult result = await _session.SelectCharacterAsync(chosen.Id);
        if (!result.Succeeded)
        {
            Status = result.Error!;
            return;
        }

        Status = string.Empty;
        Screen = "Hud";
    });

    /// <summary>Sends a chat line.</summary>
    public void Say(string text) => Send(() => _session.SendChatAsync(text));

    /// <summary>Sends a request and shows its failure in the chat log.</summary>
    public void Send(Func<Task<ClientCommandResult>> request) => _ = ReportAsync(request);

    /// <summary>Adds a line to the chat log.</summary>
    public void Log(string line)
    {
        lock (_chat)
        {
            _chat.Add(line);
            if (_chat.Count > 8)
            {
                _chat.RemoveAt(0);
            }
        }
    }

    /// <summary>The localized name of a definition, or its key.</summary>
    public string Text(LocalizationKey key) =>
        Content.Localization.TryGet(key, out string? value) ? value : key.Value;

    /// <summary>The localized name of the map the local player stands on, or empty before placement.</summary>
    public string MapName() =>
        !_world.CurrentMap.IsEmpty && Content.Maps.TryGet(_world.CurrentMap, out MapContent? map)
            ? Text(map.Definition.Name)
            : string.Empty;

    private async Task ReportAsync(Func<Task<ClientCommandResult>> request)
    {
        ClientCommandResult result = await request();
        if (!result.Succeeded)
        {
            Log(result.Error!);
        }
    }

    private void Run(Func<Task> work)
    {
        if (_running.IsCompleted)
        {
            _pending = work;
        }
    }

    private async Task RefreshCharactersAsync()
    {
        CharacterListResult list = await _session.ListCharactersAsync();
        _characters = list.Characters;
        _character = Math.Clamp(_character, 0, Math.Max(0, _characters.Count - 1));
    }

    private void Record(in ClientEvent raised)
    {
        var self = _player.Key;
        switch (raised.Kind)
        {
            case ClientEventKind.Chat when raised.Channel == ChatChannel.System:
                Log(raised.Message ?? string.Empty);
                break;
            case ClientEventKind.Chat:
                Log(raised.Subject == self
                    ? $"You: {raised.Message}"
                    : $"{NameOf(raised.Subject)}: {raised.Message}");
                break;
            case ClientEventKind.Damage when raised.Subject == self:
                Log($"You hit {NameOf(raised.Target)} for {raised.Amount}.");
                break;
            case ClientEventKind.Damage when raised.Target == self:
                Log($"{NameOf(raised.Subject)} hits you for {raised.Amount}.");
                break;
            case ClientEventKind.ShopOpened when raised.Subject == self:
                Shop = raised.ShopId;
                InventoryOpen = true;
                break;
            case ClientEventKind.ShopClosed when raised.Subject == self:
                Shop = null;
                break;
            case ClientEventKind.LevelUp when raised.Subject == self:
                _player.Level = raised.Amount;
                Log($"You reached level {raised.Amount}!");
                Announce($"Level {raised.Amount}!");
                break;
            case ClientEventKind.Party:
                RecordParty(raised);
                break;
            case ClientEventKind.PartyRoster:
                RecordPartyRoster(raised);
                break;
            case ClientEventKind.Trade:
                RecordTrade(raised);
                break;
            case ClientEventKind.TradeUpdated:
                RecordTradeUpdate(raised);
                break;
            case ClientEventKind.CommandRejected:
            {
                _dialogueWaiting = false;
                var reason = (CommandRejectionReason)raised.Detail;
                if (Refusal(reason) is { } why)
                {
                    RefuseWaiting(why);
                    RefusePartyWaiting(why);
                    RefuseTradeWaiting(why);
                    Log(why);
                }
                else if (RefuseWaiting("The server refused that.")
                    | RefusePartyWaiting("The server refused that.")
                    | RefuseTradeWaiting("The server refused that."))
                {
                    Log("The server refused that.");
                }

                break;
            }
            case ClientEventKind.Experience when raised.Subject == self:
                Log($"You gain {raised.Amount} experience.");
                break;
            case ClientEventKind.DialogueShown when raised.Subject == self:
                ShowDialogue(raised);
                break;
            case ClientEventKind.DialogueClosed when raised.Subject == self:
                CloseDialogue();
                break;
            case ClientEventKind.ReplicaReset:
                CloseDialogue();
                ClearPendingHotbar();
                ResetTradeOnZoneChange();
                break;
            case ClientEventKind.EntityDied when raised.Subject == self:
                Log("You were defeated.");
                Announce("You were defeated!\nYou wake up back at the start.", 5);
                break;
        }
    }

    /// <summary>What to tell the player about a refused request, or <see langword="null"/> to stay quiet.</summary>
    /// <param name="reason">Why the server refused.</param>
    public static string? Refusal(CommandRejectionReason reason) => reason switch
    {
        CommandRejectionReason.OutOfRangeTarget => "Too far away.",
        CommandRejectionReason.NotVisible => "You cannot see that.",
        CommandRejectionReason.NotEnoughCurrency => "Not enough gold.",
        CommandRejectionReason.InventoryFull => "Your bag is full.",
        CommandRejectionReason.OutOfRange => "That slot is not there.",
        CommandRejectionReason.InvalidState => "You cannot do that now.",
        CommandRejectionReason.ReservationConflict => "That slot is reserved by a trade.",
        CommandRejectionReason.RateLimited => "Too fast. Wait a moment.",
        CommandRejectionReason.Unauthorized => "You cannot do that.",
        CommandRejectionReason.UnknownTarget => "That is no longer there.",
        _ => null,
    };

    /// <summary>Shows a large message in the middle of the screen for a while.</summary>
    /// <param name="text">The message.</param>
    /// <param name="seconds">How long it stays.</param>
    public void Announce(string text, double seconds = 3)
    {
        _notice = text;
        _noticeUntil = Environment.TickCount64 + (long)(seconds * 1000);
    }

    private string NameOf(EntityKey key)
    {
        if (!_world.TryGet(key, out ReplicaEntity? entity))
        {
            return "Someone";
        }

        if (entity.Profile is { } profile)
        {
            return profile.Name;
        }

        return entity.Npc is { } npc && Content.Definitions.Npcs.TryGet(npc, out var definition)
            ? Text(definition.Name)
            : "Someone";
    }

    private string ItemName(ContentId<ItemDefinition> id) =>
        Content.Definitions.Items.TryGet(id, out var item) ? Text(item.Name) : "Unknown item";

    private InterfaceBindings Bind()
    {
        var bindings = new InterfaceBindings();
        BindMenus(bindings);
        BindPlayer(bindings);
        BindDialogue(bindings);
        BindQuests(bindings);
        BindWindows(bindings);
        BindParty(bindings);
        BindTrade(bindings);
        BindSettings(bindings);
        BindKeyBindings(bindings);
        return bindings;
    }

    private void BindPlayer(InterfaceBindings b)
    {
        b.Values["player.title"] = () =>
            $"{_player.Name}   level {Player?.Progression?.Level ?? _player.Level}";
        b.Values["player.health"] = () => Player is { } p ? $"Health {p.Vitals.Hp}/{p.Vitals.MaxHp}" : "Health";
        b.Values["player.mana"] = () => Player is { } p ? $"Mana {p.Vitals.Mp}/{p.Vitals.MaxMp}" : "Mana";
        b.Values["player.experience"] = () => Player?.Progression is { } p
            ? $"Experience {p.Experience}/{ExperienceFor(p.Level + 1)}"
            : "Experience";
        b.Percents["player.health_percent"] = () => Player is { } p ? Percent(p.Vitals.Hp, p.Vitals.MaxHp) : 0;
        b.Percents["player.mana_percent"] = () => Player is { } p ? Percent(p.Vitals.Mp, p.Vitals.MaxMp) : 0;
        b.Percents["player.experience_percent"] = () => Player?.Progression is { } p
            ? Percent(
                p.Experience - (p.Level <= 1 ? 0 : ExperienceFor(p.Level)),
                ExperienceFor(p.Level + 1) - (p.Level <= 1 ? 0 : ExperienceFor(p.Level)))
            : 0;
        b.Values["player.stat_points"] = () => $"Stat points: {Player?.Progression?.StatPoints ?? 0}";
        b.Flags["player.can_spend"] = () => Player?.Progression?.StatPoints > 0;
        Stat(b, "strength", AttributeKind.Strength, p => p.Strength);
        Stat(b, "endurance", AttributeKind.Endurance, p => p.Endurance);
        Stat(b, "intelligence", AttributeKind.Intelligence, p => p.Intelligence);
        Stat(b, "agility", AttributeKind.Agility, p => p.Agility);
        Stat(b, "will", AttributeKind.Will, p => p.Will);
        b.Values["chat.log"] = () =>
        {
            lock (_chat)
            {
                return string.Join('\n', _chat);
            }
        };

        b.Values["player.gold"] = () => string.Create(CultureInfo.InvariantCulture, $"{Gold()} gold");
        b.Values["map.name"] = MapName;
        b.Values["game.hint"] = () => string.Empty;
        b.Values["game.notice"] = () => Environment.TickCount64 < _noticeUntil ? _notice : string.Empty;
    }

    // Money is the currency item in the bag.
    private long Gold()
    {
        long total = 0;
        if (Player?.Inventory is { } inventory)
        {
            for (var index = 0; index < inventory.Slots.Length; index++)
            {
                var slot = inventory[index];
                if (!slot.IsEmpty
                    && Content.Definitions.Items.TryGet(slot.Item, out var item)
                    && item.Kind == ItemKind.Currency)
                {
                    total += slot.Amount;
                }
            }
        }

        return total;
    }

    private void Stat(InterfaceBindings b, string name, AttributeKind kind, Func<ProgressionView, int> read)
    {
        b.Values["player." + name] = () => string.Create(
            CultureInfo.InvariantCulture,
            $"{kind}: {(Player?.Progression is { } p ? read(p) : 0)}");
        b.Actions["rpg.spend_" + name] = () => Send(() => _session.AllocateStatAsync(kind));
    }

    private long ExperienceFor(int level)
    {
        // Mirrors the server's curve: each threshold is the previous one grown by a fixed share.
        var rules = Content.Rules.Progression;
        long required = rules.BaseExperience;
        for (var current = 1; current < level; current++)
        {
            required = required * (1000L + rules.ExperienceGrowthPerMille) / 1000;
        }

        return required;
    }

    private static double Percent(long value, long maximum) =>
        maximum <= 0 ? 0 : Math.Clamp(100.0 * value / maximum, 0, 100);

    private void BindWindows(InterfaceBindings b)
    {
        b.Flags["window.inventory"] = () => InventoryOpen;
        b.Flags["window.equipment"] = () => EquipmentOpen;
        b.Flags["window.character"] = () => CharacterOpen;
        b.Flags["window.shop"] = () => Shop is not null;
        b.Actions["rpg.toggle_inventory"] = () => InventoryOpen = !InventoryOpen;
        b.Actions["rpg.toggle_equipment"] = () => EquipmentOpen = !EquipmentOpen;
        b.Actions["rpg.toggle_character"] = () => CharacterOpen = !CharacterOpen;
        b.Actions["rpg.close_inventory"] = () => InventoryOpen = false;
        b.Actions["rpg.close_equipment"] = () => EquipmentOpen = false;
        b.Actions["rpg.close_shop"] = () => Shop = null;
        b.Values["inventory.status"] = () => GridStatusText(ItemGridKind.Inventory);
        b.Values["equipment.status"] = () => GridStatusText(ItemGridKind.Equipment);
        b.Values["hotbar.status"] = () => GridStatusText(ItemGridKind.Hotbar);
        b.Values["shop.status"] = () => GridStatusText(ItemGridKind.Shop);
        b.Flags["inventory.waiting"] = () => IsGridWaiting(ItemGridKind.Inventory);
        b.Flags["equipment.waiting"] = () => IsGridWaiting(ItemGridKind.Equipment);
        b.Flags["hotbar.waiting"] = () => IsGridWaiting(ItemGridKind.Hotbar);
        b.Flags["shop.waiting"] = () => IsGridWaiting(ItemGridKind.Shop);
        b.Lists[InventoryGrid] = InventoryRows;
        b.Lists[EquipmentGrid] = EquipmentRows;
        b.Lists[HotbarGrid] = HotbarRows;
        b.Lists[ShopGrid] = ShopRows;
        b.GridDrops[InventoryGrid] = drop => ApplyGridDrop(drop);
        b.GridDrops[EquipmentGrid] = drop => ApplyGridDrop(drop);
        b.GridDrops[HotbarGrid] = drop => ApplyGridDrop(drop);
        b.GridDrops[ShopGrid] = drop => ApplyGridDrop(drop);
        b.GridWaiting[InventoryGrid] = () => IsGridWaiting(ItemGridKind.Inventory);
        b.GridWaiting[EquipmentGrid] = () => IsGridWaiting(ItemGridKind.Equipment);
        b.GridWaiting[HotbarGrid] = () => IsGridWaiting(ItemGridKind.Hotbar);
        b.GridWaiting[ShopGrid] = () => IsGridWaiting(ItemGridKind.Shop);
    }
}
