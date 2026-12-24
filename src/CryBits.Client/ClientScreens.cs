using CryBits.Client.Startup;
using CryBits.Contracts.Commands;
using System.Text;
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
    private int? _minute;
    private readonly ReplicaWorld _world;
    private readonly ClientUiLocalPlayer _player;
    private readonly Func<ContentSnapshot> _content;
    private readonly ClientEventReader _events;
    private readonly List<string> _chat = [];

    // The HUD chat label holds six lines of about 24 characters in the starter screen. Older messages
    // are dropped from what is shown so the newest lines stay visible inside the fixed chat box.
    private const int ChatLogLineBudget = 6;
    private const int ChatLogCharactersPerLine = 24;
    private Func<Task>? _pending;
    private Task _running = Task.CompletedTask;
    private IReadOnlyList<CharacterSummary> _characters = [];
    private int _character;
    private string _notice = string.Empty;
    private long _noticeUntil;
    private string _status = string.Empty;
    private bool _inventoryOpen;
    private bool _equipmentOpen;
    private bool _characterOpen;
    private ContentId<ShopDefinition>? _shop;
    private long _lastSnapshotCount;
    private bool _hasHudStamp;
    private HudStamp _lastHudStamp;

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

    /// <summary>The screen to show: <c>Login</c>, <c>Register</c>, <c>Recover</c>, <c>Characters</c>, <c>Account</c> or <c>Hud</c>.</summary>
    public string Screen { get; private set; } = "Login";

    /// <summary>The message of the menu screens.</summary>
    public string Status
    {
        get => _status;
        private set
        {
            if (!string.Equals(_status, value, StringComparison.Ordinal))
            {
                _status = value;
                Bindings.Changed();
            }
        }
    }

    /// <summary>The user name typed on the login screen.</summary>
    public Func<(string User, string Password)> Credentials { get; set; } = () => (string.Empty, string.Empty);

    /// <summary>The password typed a second time on the register screen.</summary>
    public Func<string> ConfirmPassword { get; set; } = () => string.Empty;

    /// <summary>The optional recovery email address typed on the register screen.</summary>
    public Func<string> RegistrationEmail { get; set; } = () => string.Empty;

    /// <summary>The values typed on the recover screen: user name, recovery code (blank for email), new password, repeated password.</summary>
    public Func<(string User, string Code, string Password, string Again)> RecoveryInputs { get; set; } =
        () => (string.Empty, string.Empty, string.Empty, string.Empty);

    /// <summary>The values typed on the account screen: current password, new password, repeated password.</summary>
    public Func<(string Current, string New, string Again)> ChangePasswordInputs { get; set; } =
        () => (string.Empty, string.Empty, string.Empty);

    /// <summary>The password typed to delete the signed-in account.</summary>
    public Func<string> DeleteAccountPassword { get; set; } = () => string.Empty;

    /// <summary>The name typed for a new character.</summary>
    public Func<string> NewCharacterName { get; set; } = () => string.Empty;

    /// <summary>Whether the inventory window is open.</summary>
    public bool InventoryOpen
    {
        get => _inventoryOpen;
        set
        {
            if (_inventoryOpen != value)
            {
                _inventoryOpen = value;
                Bindings.Changed();
            }
        }
    }

    /// <summary>Whether the equipment window is open.</summary>
    public bool EquipmentOpen
    {
        get => _equipmentOpen;
        set
        {
            if (_equipmentOpen != value)
            {
                _equipmentOpen = value;
                Bindings.Changed();
            }
        }
    }

    /// <summary>Whether the character window is open.</summary>
    public bool CharacterOpen
    {
        get => _characterOpen;
        set
        {
            if (_characterOpen != value)
            {
                _characterOpen = value;
                Bindings.Changed();
            }
        }
    }

    /// <summary>The open shop, if any.</summary>
    public ContentId<ShopDefinition>? Shop
    {
        get => _shop;
        set
        {
            if (_shop != value)
            {
                _shop = value;
                Bindings.Changed();
            }
        }
    }

    /// <summary>The player's replicated entity, once in the world.</summary>
    public ReplicaEntity? Player =>
        _world.TryGet(_player.Key, out ReplicaEntity? entity) ? entity : null;

    private ContentSnapshot Content => _content();

    /// <summary>Applies completed requests on this thread and collects what happened since the last frame.</summary>
    public void Update()
    {
        long snapshots = _session.SnapshotCount;
        var eventsRead = false;
        ApplyCompletions();
        ValidateTarget();
        LeaveIfDisconnected();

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
                _running = OnGameThread(next);
            }
        }

        while (_events.TryRead(out ClientEvent raised))
        {
            eventsRead = true;
            Record(raised);
        }

        UpdateQuestChanges();
        UpdateGridWaiting();
        UpdatePartyWaiting();
        UpdateTradeWaiting();

        bool noticeExpired = _noticeUntil != 0 && Environment.TickCount64 >= _noticeUntil;
        if (noticeExpired)
        {
            _noticeUntil = 0;
            _notice = string.Empty;
        }

        bool snapshotChanged = false;
        if (snapshots != _lastSnapshotCount)
        {
            _lastSnapshotCount = snapshots;
            HudStamp stamp = CaptureHudStamp();
            if (!_hasHudStamp || !stamp.Equals(_lastHudStamp))
            {
                _hasHudStamp = true;
                _lastHudStamp = stamp;
                snapshotChanged = true;
            }
        }

        if (eventsRead || snapshotChanged || noticeExpired)
        {
            Bindings.Changed();
        }
    }

    private HudStamp CaptureHudStamp()
    {
        ReplicaEntity? self = Player;
        ReplicaEntity? target = CurrentTarget();
        int nearbyHash = 0;
        if (_partyOpen || _tradeOpen)
        {
            foreach (ReplicaEntity entity in _world.Entities)
            {
                if (entity.Kind == CryBits.Contracts.Events.EntityKind.Player && entity.Key != _player.Key)
                {
                    nearbyHash = HashCode.Combine(nearbyHash, entity.Key, entity.Profile, entity.Vitals);
                }
            }
        }

        return new HudStamp(
            _world.CurrentMap,
            self is not null,
            self?.Vitals ?? VitalsView.Zero,
            self?.CustomVitals,
            self?.Progression,
            self?.Inventory,
            self?.Equipment,
            self?.Hotbar,
            self?.Profile,
            self?.QuestLog,
            self?.ActiveStatuses,
            target?.Key ?? EntityKey.Empty,
            target?.Vitals ?? VitalsView.Zero,
            target?.Progression,
            target?.Profile,
            target?.ActiveStatuses,
            (self is not null && !self.ActiveStatuses.IsEmpty) || (target is not null && !target.ActiveStatuses.IsEmpty)
                ? (long)(_world.LastServerTick / 20)
                : 0L,
            nearbyHash);
    }

    private readonly record struct HudStamp(
        MapId Map,
        bool HasPlayer,
        VitalsView PlayerVitals,
        CustomVitalsView? PlayerCustomVitals,
        ProgressionView? PlayerProgression,
        InventoryView? PlayerInventory,
        InventoryView? PlayerEquipment,
        HotbarView? PlayerHotbar,
        ProfileView? PlayerProfile,
        QuestLogView? PlayerQuestLog,
        ActiveStatusesView? PlayerStatuses,
        EntityKey TargetKey,
        VitalsView TargetVitals,
        ProgressionView? TargetProgression,
        ProfileView? TargetProfile,
        ActiveStatusesView? TargetStatuses,
        long StatusSecondBucket,
        int NearbyHash);

    // Without this the world just freezes on screen when the server closes the session.
    private void LeaveIfDisconnected()
    {
        if (Screen == "Hud" && !_session.IsActive && _running.IsCompleted && _pending is null)
        {
            Run(async () =>
            {
                await _session.DisconnectAsync();
                Open("Login");
                Status = Local("ui.connection.lost", "You were disconnected from the server. Log in again.");
            });
        }
    }

    /// <summary>Signs in and moves to the character screen.</summary>
    public void LogIn(string user, string password) => Run(async () =>
    {
        Status = Local("ui.login.signing_in", "Signing in...");
        ClientCommandResult result = await _session.LoginAsync(user, password);
        if (!result.Succeeded)
        {
            Status = Friendly(result.Error!);
            return;
        }

        await RefreshCharactersAsync();
        Status = _characters.Count == 0
            ? Local("ui.login.no_characters", "Create your first character.")
            : string.Empty;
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
            Status = Local("ui.login.choose_character", "Choose a character first.");
            return;
        }

        Status = Local("ui.login.entering_world", "Entering the world...");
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
    public void Send(Func<Task<ClientCommandResult>> request) => _ = OnGameThread(() => ReportAsync(request));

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

        Bindings.Changed();
    }

    /// <summary>The newest chat lines that fit inside the chat window.</summary>
    /// <returns>The visible chat lines, oldest first, joined by newlines.</returns>
    private string ChatLogText()
    {
        lock (_chat)
        {
            if (_chat.Count == 0)
            {
                return string.Empty;
            }

            int start = _chat.Count;
            int lines = 0;
            for (int index = _chat.Count - 1; index >= 0; index--)
            {
                int needed = Math.Max(1, (_chat[index].Length + ChatLogCharactersPerLine - 1) / ChatLogCharactersPerLine);
                if (start < _chat.Count && lines + needed > ChatLogLineBudget)
                {
                    break;
                }

                lines += needed;
                start = index;
            }

            var text = new StringBuilder();
            for (int index = start; index < _chat.Count; index++)
            {
                if (text.Length > 0)
                {
                    text.Append('\n');
                }

                text.Append(_chat[index]);
            }

            return text.ToString();
        }
    }

    /// <summary>The localized name of a definition, or its key.</summary>
    public string Text(LocalizationKey key) =>
        Content.Localization.TryGet(key, out string? value) ? value : key.Value;

    /// <summary>
    /// The localized name of the map the local player stands on, with the time of day when the game has a
    /// clock; empty before placement.
    /// </summary>
    public string MapName() =>
        !_world.CurrentMap.IsEmpty && Content.Maps.TryGet(_world.CurrentMap, out MapContent? map)
            ? _minute is { } minute
                ? string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"{Text(map.Definition.Name)}  {minute / 60:00}:{minute % 60:00}")
                : Text(map.Definition.Name)
            : string.Empty;

    /// <summary>Takes the time of day and tells the player when night falls or day breaks.</summary>
    /// <param name="minute">The minute of the game day, or <see langword="null"/> without a clock.</param>
    public void TellTime(int? minute)
    {
        if (_minute == minute)
        {
            return;
        }

        if (minute is { } now && _minute is { } before)
        {
            bool night = Content.Rules.Clock.IsNight(now);
            if (night != Content.Rules.Clock.IsNight(before))
            {
                Log(night
                    ? Local("ui.clock.night", "Night falls.")
                    : Local("ui.clock.day", "Day breaks."));
            }
        }

        _minute = minute;
        Bindings.Changed();
    }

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
                    ? Format("ui.chat.you", "You: {0}", raised.Message ?? string.Empty)
                    : Format(
                        "ui.chat.other",
                        "{0}: {1}",
                        NameOf(raised.Subject),
                        raised.Message ?? string.Empty));
                break;
            case ClientEventKind.Damage:
                RecordHitLine(raised);
                var plain = (HitOutcome)raised.Detail is HitOutcome.Normal or HitOutcome.Critical;
                if (raised.Subject == self && raised.Target != self)
                {
                    SelectTarget(raised.Target);
                    RecordCombat(raised.Target);
                    Log(plain
                        ? Format("ui.chat.hit_dealt", "You hit {0} for {1}.", NameOf(raised.Target), raised.Amount)
                        : HitLine(raised));
                }
                else if (raised.Target == self)
                {
                    if (TargetKey.IsEmpty)
                    {
                        SelectTarget(raised.Subject);
                    }

                    RecordCombat(raised.Subject);
                    Log(plain
                        ? Format("ui.chat.hit_taken", "{0} hits you for {1}.", NameOf(raised.Subject), raised.Amount)
                        : HitLine(raised));
                }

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
                Log(Format("ui.chat.level_up", "You reached level {0}!", raised.Amount));
                Announce(Format("ui.notice.level_up", "Level {0}!", raised.Amount));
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
                    if (RefusalText(reason) is { } why)
                    {
                        RefuseWaiting(why);
                        RefusePartyWaiting(why);
                        RefuseTradeWaiting(why);
                        Log(why);
                    }
                    else
                    {
                        string refused = Local("ui.refusal.default", "The server refused that.");
                        if (RefuseWaiting(refused)
                            | RefusePartyWaiting(refused)
                            | RefuseTradeWaiting(refused))
                        {
                            Log(refused);
                        }
                    }

                    break;
                }
            case ClientEventKind.Experience when raised.Subject == self:
                Log(Format("ui.chat.experience", "You gain {0} experience.", raised.Amount));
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
                ClearTarget();
                ClearCombat();
                break;
            case ClientEventKind.EntityDied when raised.Subject == self:
                ClearTarget();
                ClearCombat();
                Log(Local("ui.chat.defeated", "You were defeated."));
                Announce(Local(
                    "ui.notice.defeated",
                    "You were defeated!\nYou wake up back at the start."), 5);
                break;
            case ClientEventKind.EntityDied when raised.Subject == _targetKey:
                ClearTarget();
                break;
        }
    }

    /// <summary>What to tell the player about a refused request, or <see langword="null"/> to stay quiet.</summary>
    /// <param name="reason">Why the server refused.</param>
    public static string? Refusal(CommandRejectionReason reason) => RefusalFallback(reason);

    private string? RefusalText(CommandRejectionReason reason) =>
        RefusalKey(reason) is { } key ? Local(key, RefusalFallback(reason)!) : null;

    private static string? RefusalKey(CommandRejectionReason reason) => reason switch
    {
        CommandRejectionReason.OutOfRangeTarget => "ui.refusal.out_of_range_target",
        CommandRejectionReason.NotVisible => "ui.refusal.not_visible",
        CommandRejectionReason.NotEnoughCurrency => "ui.refusal.not_enough_currency",
        CommandRejectionReason.InventoryFull => "ui.refusal.inventory_full",
        CommandRejectionReason.OutOfRange => "ui.refusal.out_of_range",
        CommandRejectionReason.InvalidState => "ui.refusal.invalid_state",
        CommandRejectionReason.ReservationConflict => "ui.refusal.reservation_conflict",
        CommandRejectionReason.OnCooldown => "ui.refusal.on_cooldown",
        CommandRejectionReason.RateLimited => "ui.refusal.rate_limited",
        CommandRejectionReason.Unauthorized => "ui.refusal.unauthorized",
        CommandRejectionReason.UnknownTarget => "ui.refusal.unknown_target",
        CommandRejectionReason.RequirementNotMet => "ui.refusal.requirement_not_met",
        CommandRejectionReason.SafeArea => "ui.refusal.safe_area",
        CommandRejectionReason.TargetProtected => "ui.refusal.target_protected",
        CommandRejectionReason.SameParty => "ui.refusal.same_party",
        CommandRejectionReason.InCombat => "ui.refusal.in_combat",
        CommandRejectionReason.NotYourLoot => "ui.refusal.not_your_loot",
        CommandRejectionReason.ShopClosed => "ui.refusal.shop_closed",
        CommandRejectionReason.StatusPrevented => "ui.refusal.status_prevented",
        _ => null,
    };

    private static string? RefusalFallback(CommandRejectionReason reason) => reason switch
    {
        CommandRejectionReason.OutOfRangeTarget => "Too far away.",
        CommandRejectionReason.NotVisible => "You cannot see that.",
        CommandRejectionReason.NotEnoughCurrency => "Not enough gold.",
        CommandRejectionReason.InventoryFull => "Your bag is full.",
        CommandRejectionReason.OutOfRange => "That slot is not there.",
        CommandRejectionReason.InvalidState => "You cannot do that now.",
        CommandRejectionReason.ReservationConflict => "That slot is reserved by a trade.",
        CommandRejectionReason.OnCooldown => "Wait a moment before doing that again.",
        CommandRejectionReason.RateLimited => "Too fast. Wait a moment.",
        CommandRejectionReason.Unauthorized => "You cannot do that.",
        CommandRejectionReason.UnknownTarget => "That is no longer there.",
        CommandRejectionReason.RequirementNotMet => "Your level or stats do not meet what a slot needs.",
        CommandRejectionReason.SafeArea => "Players cannot fight here.",
        CommandRejectionReason.TargetProtected => "That player is protected right now.",
        CommandRejectionReason.SameParty => "You cannot hurt your own party.",
        CommandRejectionReason.InCombat => "Not while you are in combat.",
        CommandRejectionReason.NotYourLoot => "That is not yours yet.",
        CommandRejectionReason.ShopClosed => "The shop is closed at this hour.",
        CommandRejectionReason.StatusPrevented => "A status effect prevents that right now.",
        _ => null,
    };

    /// <summary>Shows a large message in the middle of the screen for a while.</summary>
    /// <param name="text">The message.</param>
    /// <param name="seconds">How long it stays.</param>
    public void Announce(string text, double seconds = 3)
    {
        _notice = text;
        Bindings.Changed();
        _noticeUntil = Environment.TickCount64 + (long)(seconds * 1000);
    }

    private string NameOf(EntityKey key)
    {
        if (!_world.TryGet(key, out ReplicaEntity? entity))
        {
            return Local("ui.common.someone", "Someone");
        }

        if (entity.Profile is { } profile)
        {
            return profile.Name;
        }

        return entity.Npc is { } npc && Content.Definitions.Npcs.TryGet(npc, out var definition)
            ? Text(definition.Name)
            : Local("ui.common.someone", "Someone");
    }

    private string ItemName(ContentId<ItemDefinition> id) =>
        Content.Definitions.Items.TryGet(id, out var item)
            ? Text(item.Name)
            : Local("ui.item.unknown", "Unknown item");

    private InterfaceBindings Bind()
    {
        var bindings = new InterfaceBindings();
        BindMenus(bindings);
        BindLabels(bindings);
        BindPlayer(bindings);
        BindFight(bindings);
        BindTarget(bindings);
        BindStatuses(bindings);
        BindDialogue(bindings);
        BindQuests(bindings);
        BindCombatLog(bindings);
        BindWindows(bindings);
        BindParty(bindings);
        BindTrade(bindings);
        BindSettings(bindings);
        BindKeyBindings(bindings);
        bindings.DynamicValues = ResolveDynamicValue;
        bindings.DynamicPercents = ResolveDynamicPercent;
        bindings.DynamicFlags = ResolveDynamicFlag;
        bindings.DynamicActions = ResolveDynamicAction;
        return bindings;
    }

    private void BindPlayer(InterfaceBindings b)
    {
        b.Values["player.title"] = () => Format(
            "ui.hud.player_title",
            "{0}   level {1}",
            _player.Name,
            Player?.Progression?.Level ?? _player.Level);
        b.Values["player.health"] = () => Player is { } p
            ? Format("ui.hud.health", "Health {0}/{1}", p.Vitals.Hp, p.Vitals.MaxHp)
            : Local("ui.hud.health_label", "Health");
        b.Values["player.mana"] = () => Player is { } p
            ? Format("ui.hud.mana", "Mana {0}/{1}", p.Vitals.Mp, p.Vitals.MaxMp)
            : Local("ui.hud.mana_label", "Mana");
        b.Values["player.experience"] = () => Player?.Progression is { } p
            ? Format("ui.hud.experience", "Experience {0}/{1}", p.Experience, ExperienceFor(p.Level + 1))
            : Local("ui.hud.experience_label", "Experience");
        b.Percents["player.health_percent"] = () => Player is { } p ? Percent(p.Vitals.Hp, p.Vitals.MaxHp) : 0;
        b.Percents["player.mana_percent"] = () => Player is { } p ? Percent(p.Vitals.Mp, p.Vitals.MaxMp) : 0;
        b.Percents["player.experience_percent"] = () => Player?.Progression is { } p
            ? Percent(
                p.Experience - (p.Level <= 1 ? 0 : ExperienceFor(p.Level)),
                ExperienceFor(p.Level + 1) - (p.Level <= 1 ? 0 : ExperienceFor(p.Level)))
            : 0;
        b.Values["player.stat_points"] = () => Format(
            "ui.hud.stat_points",
            "Stat points: {0}",
            AvailableStatPoints());
        b.Flags["player.can_spend"] = () => AvailableStatPoints() > 0;
        Stat(b, "strength", AttributeKind.Strength, p => p.Strength);
        Stat(b, "endurance", AttributeKind.Endurance, p => p.Endurance);
        Stat(b, "intelligence", AttributeKind.Intelligence, p => p.Intelligence);
        Stat(b, "agility", AttributeKind.Agility, p => p.Agility);
        Stat(b, "will", AttributeKind.Will, p => p.Will);
        b.Values["chat.log"] = ChatLogText;

        b.Values["player.gold"] = () => Format("ui.hud.gold", "{0} gold", Gold());
        b.Values["map.name"] = MapName;
        b.Values["game.hint"] = () => string.Empty;
        b.Values["game.notice"] = () => Environment.TickCount64 < _noticeUntil ? _notice : string.Empty;
    }

    private void BindLabels(InterfaceBindings b)
    {
        b.Values["hud.chat_placeholder"] = () =>
            Local("ui.hud.chat_placeholder", "Press Enter to chat");
        b.Values["hud.inventory_button"] = () => Local("ui.hud.inventory_button", "Inventory (I)");
        b.Values["hud.equipment_button"] = () => Local("ui.hud.equipment_button", "Equipment (G)");
        b.Values["hud.character_button"] = () => Local("ui.hud.character_button", "Character (C)");
        b.Values["hud.inventory_title"] = () => Local("ui.hud.inventory_title", "Inventory");
        b.Values["hud.equipment_title"] = () => Local("ui.hud.equipment_title", "Equipment");
        b.Values["hud.shop_title"] = () => Local("ui.hud.shop_title", "Shop");
        b.Values["hud.help"] = () => Local(
            "ui.hud.help",
            "WASD move · Shift run · Space attack · F take · E talk");
        b.Values["hud.hotbar_title"] = () => Local("ui.hud.hotbar_title", "Hotbar");
        b.Values["hud.dialogue_leave"] = () => Local("ui.hud.dialogue_leave", "Close");
        b.Values["hud.quest_log_title"] = () => Local("ui.hud.quest_log_title", "Quest log");
        b.Values["hud.party_button"] = () => Local("ui.hud.party_button", "Party (P)");
        b.Values["hud.trade_button"] = () => Local("ui.hud.trade_button", "Trade (T)");
        b.Values["hud.target_title"] = () => Local("ui.hud.target_title", "Target");
        b.Values["hud.settings_button"] = () => Local("ui.hud.settings_button", "Options (O)");
        b.Values["hud.keys_button"] = () => Local("ui.hud.keys_button", "Keys (K)");
        b.Values["hud.settings_scale"] = () => Local("ui.hud.settings_scale", "Change");
        b.Values["hud.settings_mute"] = () => Local("ui.hud.settings_mute", "Sound on/off");
        b.Values["hud.settings_flashing"] = () => Local("ui.hud.settings_flashing", "Reduce flashing");
        b.Values["hud.settings_weather"] = () => Local("ui.hud.settings_weather", "Less weather");
        b.Values["hud.settings_keys"] = () => Local("ui.hud.settings_keys", "Key bindings");
        b.Values["hud.keybindings_prev"] = () => Local("ui.hud.keybindings_prev", "Prev");
        b.Values["hud.keybindings_next"] = () => Local("ui.hud.keybindings_next", "Next");
        b.Values["hud.keybindings_reset"] = () => Local("ui.hud.keybindings_reset", "Defaults");
        b.Values["ui.character.confirm_stats"] = () => Local("ui.character.confirm_stats", "Confirm");
        b.Values["ui.character.undo_stats"] = () => Local("ui.character.undo_stats", "Undo");
    }

    private string AttributeName(AttributeKind kind) => Local("ui.attribute." + kind, kind.ToString());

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
        b.Values["player." + name] = () => StatWithSources(name, kind, read);
        b.Actions["rpg.spend_" + name] = () => Send(() => _session.AllocateStatAsync(kind));
    }

    private string StatWithSources(string name, AttributeKind kind, Func<ProgressionView, int> read)
    {
        int value = Player?.Progression is { } progression ? read(progression) : 0;
        var level = Player?.Progression?.Level ?? 1;
        var totals = ModifierTotals(name, level);
        var baseStats = Player?.Profile is { } profile
            && Content.Definitions.Classes.TryGet(profile.Class, out var characterClass)
            && characterClass is not null
            ? kind switch
            {
                AttributeKind.Strength => characterClass.BaseStats.Strength,
                AttributeKind.Endurance => characterClass.BaseStats.Endurance,
                AttributeKind.Intelligence => characterClass.BaseStats.Intelligence,
                AttributeKind.Agility => characterClass.BaseStats.Agility,
                AttributeKind.Will => characterClass.BaseStats.Will,
                _ => 0,
            }
            : 0;
        return Format(
            "ui.hud.stat_sources",
            "{0}: {1} (base {2}, flat {3}, percent {4}%)",
            AttributeName(kind),
            value,
            baseStats,
            totals.Flat,
            PercentText(totals.Percent));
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
        b.Actions["rpg.confirm_custom_stats"] = ConfirmCustomStats;
        b.Actions["rpg.undo_custom_stats"] = UndoCustomStats;
        b.Values["inventory.filter"] = () => CategoryFilterText(ItemGridKind.Inventory);
        b.Values["shop.filter"] = () => CategoryFilterText(ItemGridKind.Shop);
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
        b.Lists[CharacterStatsList] = CharacterStatRows;
        b.Lists["player.vitals"] = VitalRows;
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
