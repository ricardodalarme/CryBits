using CryBits.Client.Startup;
using CryBits.Contracts.Commands;
using CryBits.Client.Session;
using CryBits.Client.Interface;
using CryBits.Client.Settings;
using CryBits.Client.Screens;
using CryBits.Client.Screens.Character;
using CryBits.Client.Screens.CombatLog;
using CryBits.Client.Screens.Equipment;
using CryBits.Client.Screens.Hotbar;
using CryBits.Client.Screens.Inventory;
using CryBits.Client.Screens.Menus;
using CryBits.Client.Screens.Shop;
using CryBits.Client.Screens.Dialogue;
using CryBits.Client.Screens.KeyBindings;
using CryBits.Client.Screens.Party;
using CryBits.Client.Screens.Quests;
using CryBits.Client.Screens.Settings;
using CryBits.Client.Screens.Shared;
using CryBits.Client.Screens.Statuses;
using CryBits.Client.Screens.Target;
using CryBits.Client.Screens.Trade;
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
    private readonly ScreenContext _context;
    private readonly List<ScreenPart> _parts = [];
    private readonly InterfaceBindings _bindings = new();
    private readonly ClientEventReader _events;
    private readonly PlayerTarget _target;
    private readonly CombatState _combat;
    private readonly LiveClientSession _session;
    private int? _minute;
    private readonly ReplicaWorld _world;
    private readonly ClientUiLocalPlayer _player;
    private readonly Func<ContentSnapshot> _content;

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
        _events = runtime.Events.Subscribe();
        _context = new ScreenContext(session, world, player, content, options, _bindings, _parts.Add);
        _target = PlayerTarget.Of(_context);
        _combat = CombatState.Of(_context);
        _parts.Add(new MenusWindow(_context));
        _parts.Add(new CombatLogWindow(_context));
        _parts.Add(new StatusesWindow(_context));
        _parts.Add(new TargetWindow(_context));
        _parts.Add(new SettingsWindow(_context));
        _parts.Add(new KeyBindingsWindow(_context));
        _parts.Add(new QuestsWindow(_context));
        _parts.Add(new DialogueWindow(_context));
        _parts.Add(new PartyWindow(_context));
        _parts.Add(new TradeWindow(_context));
        _parts.Add(new InventoryWindow(_context));
        _parts.Add(new EquipmentWindow(_context));
        _parts.Add(new CharacterWindow(_context));
        _parts.Add(new ShopWindow(_context));
        _parts.Add(new HotbarWindow(_context));
        Bind(_bindings);
    }

    /// <summary>The player's options.</summary>
    public ClientPreferences Preferences => _context.Options;

    /// <summary>Tells every window that a screen file was put on display.</summary>
    /// <param name="screen">The screen's name.</param>
    /// <param name="ui">The interface showing it.</param>
    public void Shown(string screen, GumInterface ui)
    {
        foreach (ClientWindow window in _parts.OfType<ClientWindow>())
        {
            window.Shown(screen, ui);
        }
    }

    /// <summary>One window, or one of the small classes windows share.</summary>
    /// <typeparam name="T">Its class.</typeparam>
    public T Get<T>()
        where T : ScreenPart => _parts.OfType<T>().Single();

    /// <summary>The names screen files can use.</summary>
    public InterfaceBindings Bindings => _bindings;

    /// <summary>The player's replicated entity, once in the world.</summary>
    public ReplicaEntity? Player =>
        _world.TryGet(_player.Key, out ReplicaEntity? entity) ? entity : null;

    private ContentSnapshot Content => _content();

    /// <summary>Applies completed requests on this thread and collects what happened since the last frame.</summary>
    public void Update()
    {
        long snapshots = _session.SnapshotCount;
        var eventsRead = false;
        _context.Requests.Apply();
        foreach (ScreenPart part in _parts)
        {
            part.BeginFrame();
        }

        while (_events.TryRead(out ClientEvent raised))
        {
            eventsRead = true;
            foreach (ScreenPart part in _parts)
            {
                part.OnEvent(raised);
            }

            Record(raised);
        }

        foreach (ScreenPart part in _parts)
        {
            part.Update();
        }

        bool noticeExpired = _context.Log.Expire();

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
        ReplicaEntity? target = _target.Entity;
        int nearbyHash = 0;
        if (ShowsNearbyPlayers())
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

    /// <summary>Sends a chat line.</summary>
    public void Say(string text) => Send(() => _session.SendChatAsync(text));

    /// <summary>Sends a request and shows its failure in the chat log.</summary>
    public void Send(Func<Task<ClientCommandResult>> request) => _context.Requests.Send(request);

    /// <summary>Adds a line to the chat log.</summary>
    public void Log(string line) => _context.Log.Add(line);

    /// <summary>The localized name of a definition, or its key.</summary>
    public string Text(LocalizationKey key) => _context.Texts.Text(key);

    internal string Local(string key, string fallback) => _context.Texts.Local(key, fallback);

    private string Format(string key, string fallback, params object[] arguments) =>
        _context.Texts.Format(key, fallback, arguments);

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
                var plain = (HitOutcome)raised.Detail is HitOutcome.Normal or HitOutcome.Critical;
                if (raised.Subject == self && raised.Target != self)
                {
                    Log(plain
                        ? Format("ui.chat.hit_dealt", "You hit {0} for {1}.", NameOf(raised.Target), raised.Amount)
                        : HitText.Of(_context, raised));
                }
                else if (raised.Target == self)
                {
                    Log(plain
                        ? Format("ui.chat.hit_taken", "{0} hits you for {1}.", NameOf(raised.Subject), raised.Amount)
                        : HitText.Of(_context, raised));
                }

                break;
            case ClientEventKind.LevelUp when raised.Subject == self:
                _player.Level = raised.Amount;
                Log(Format("ui.chat.level_up", "You reached level {0}!", raised.Amount));
                Announce(Format("ui.notice.level_up", "Level {0}!", raised.Amount));
                break;
            case ClientEventKind.CommandRejected:
                {
                    var reason = (CommandRejectionReason)raised.Detail;
                    if (RefusalText(reason) is { } why)
                    {
                        RefuseAll(why);
                        Log(why);
                    }
                    else
                    {
                        string refused = Local("ui.refusal.default", "The server refused that.");
                        if (RefuseAll(refused))
                        {
                            Log(refused);
                        }
                    }

                    break;
                }
            case ClientEventKind.Experience when raised.Subject == self:
                Log(Format("ui.chat.experience", "You gain {0} experience.", raised.Amount));
                break;
            case ClientEventKind.EntityDied when raised.Subject == self:
                Log(Local("ui.chat.defeated", "You were defeated."));
                Announce(Local(
                    "ui.notice.defeated",
                    "You were defeated!\nYou wake up back at the start."), 5);
                break;
        }
    }

    private bool ShowsNearbyPlayers()
    {
        foreach (ScreenPart part in _parts)
        {
            if (part is ClientWindow { IsOpen: true, ShowsNearbyPlayers: true })
            {
                return true;
            }
        }

        return false;
    }

    // Everyone who was waiting stops, not only the first.
    private bool RefuseAll(string why)
    {
        var waiting = false;
        foreach (ScreenPart part in _parts)
        {
            waiting |= part.OnRefused(why);
        }

        return waiting;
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
    public void Announce(string text, double seconds = 3) => _context.Log.Announce(text, seconds);

    private string NameOf(EntityKey key) => _context.Names.Of(key);

    private void Bind(InterfaceBindings bindings)
    {
        BindLabels(bindings);
        BindPlayer(bindings);
        BindFight(bindings);
        bindings.DynamicValues = ResolveDynamicValue;
        bindings.DynamicPercents = ResolveDynamicPercent;
        bindings.DynamicFlags = ResolveDynamicFlag;
        bindings.DynamicActions = name =>
        {
            foreach (ScreenPart part in _parts)
            {
                if (part.DynamicAction(name) is { } action)
                {
                    return action;
                }
            }

            return null;
        };
        foreach (ScreenPart part in _parts)
        {
            var own = new InterfaceBindings();
            part.Bind(own);
            bindings.Add(own);
        }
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
        b.Lists["player.vitals"] = VitalRows;
        b.Values["chat.log"] = _context.Log.Text;

        b.Values["map.name"] = MapName;
        b.Values["game.hint"] = () => string.Empty;
        b.Values["game.notice"] = () => _context.Log.Notice;
    }

    private void BindLabels(InterfaceBindings b)
    {
        b.Values["hud.chat_placeholder"] = () =>
            Local("ui.hud.chat_placeholder", "Press Enter to chat");
        b.Values["hud.help"] = () => Local(
            "ui.hud.help",
            "WASD move · Shift run · Space attack · F take · E talk");
        b.Values["hud.dialogue_leave"] = () => Local("ui.hud.dialogue_leave", "Close");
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

}
