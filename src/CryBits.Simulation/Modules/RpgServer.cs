using CryBits.Simulation.Systems.Common;
using CryBits.Contracts.Modules;
using CryBits.Simulation.Domain.History;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Domain.Trade;
using CryBits.Simulation.Effects;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Systems.Ai;
using CryBits.Simulation.Systems.Chat;
using CryBits.Simulation.Systems.Combat;
using CryBits.Simulation.Systems.Death;
using CryBits.Simulation.Systems.Dialogues;
using CryBits.Simulation.Systems.Equipment;
using CryBits.Simulation.Systems.Events;
using CryBits.Simulation.Systems.GroundItems;
using CryBits.Simulation.Systems.Hotbar;
using CryBits.Simulation.Systems.Inventory;
using CryBits.Simulation.Systems.Movement;
using CryBits.Simulation.Systems.Progression;
using CryBits.Simulation.Systems.Quests;
using CryBits.Simulation.Systems.Shops;
using CryBits.Simulation.Systems.Spawning;
using CryBits.Simulation.Systems.Spells;
using CryBits.Simulation.Systems.Statuses;
using CryBits.Simulation.Systems.Vitals;
using CryBits.Simulation.Systems.Maps;
using CryBits.Simulation.Variables;
using CryBits.Simulation.Zones;

namespace CryBits.Simulation.Modules;

/// <summary>Configures the lifetime of ground item stacks for a zone.</summary>
/// <param name="DespawnTicks">The lifetime of a ground stack in ticks, or zero when stacks never expire.</param>
public sealed record GroundItemOptions(int DespawnTicks = GroundItemSystem.DefaultDespawnTicks);

/// <summary>
/// Provides the per-zone and world-scoped services that <see cref="RpgServer"/> systems resolve when a zone
/// graph is built, falling back to an optional host <see cref="IServiceProvider"/> for module systems.
/// </summary>
public sealed class ZoneServiceProvider : IServiceProvider
{
    private readonly TradeRegistry _trades;
    private readonly PartyRegistry _parties;
    private readonly ICharacterSnapshotSink _snapshotSink;
    private readonly EffectHandlerRegistry? _effectHandlers;
    private readonly IItemCustodyJournal? _itemCustody;
    private readonly IItemHistoryJournal? _itemHistory;
    private readonly IChatModerationQuery? _chatModeration;
    private readonly IChatRoutingQuery? _chatRouting;
    private readonly GroundItemOptions _groundItemOptions;
    private readonly CharacterSnapshotOptions? _snapshotOptions;
    private readonly VariableStore _variables;
    private readonly EventStage _eventStage = new();
    private readonly IServiceProvider? _fallback;
    private readonly ZoneCopy? _copy;

    /// <summary>Initializes the zone service provider.</summary>
    /// <param name="trades">The zone-scoped trade registry (also the inventory reservation query).</param>
    /// <param name="parties">The world-scoped party registry.</param>
    /// <param name="snapshotSink">The character snapshot sink.</param>
    /// <param name="effectHandlers">The effect handler registry, or <see langword="null"/> for built-ins.</param>
    /// <param name="itemCustody">The durable ground-item custody port, or <see langword="null"/> when off.</param>
    /// <param name="itemHistory">The item and money history port, or <see langword="null"/> when off.</param>
    /// <param name="chatModeration">The chat moderation query, or <see langword="null"/> when off.</param>
    /// <param name="chatRouting">The chat routing query, or <see langword="null"/> for zone-only routing.</param>
    /// <param name="groundItemOptions">The ground-item lifetime options, or <see langword="null"/> for defaults.</param>
    /// <param name="snapshotOptions">The character snapshot cadence options, or <see langword="null"/> for defaults.</param>
    /// <param name="fallback">An optional host service provider consulted for any other service type.</param>
    /// <param name="variables">The variable store for character and world variables, or <see langword="null"/> for a new store.</param>
    /// <param name="copy">The map the zone is a copy of; <see langword="null"/> for a shared zone.</param>
    public ZoneServiceProvider(
        TradeRegistry trades,
        PartyRegistry parties,
        ICharacterSnapshotSink snapshotSink,
        EffectHandlerRegistry? effectHandlers = null,
        IItemCustodyJournal? itemCustody = null,
        IItemHistoryJournal? itemHistory = null,
        IChatModerationQuery? chatModeration = null,
        IChatRoutingQuery? chatRouting = null,
        GroundItemOptions? groundItemOptions = null,
        CharacterSnapshotOptions? snapshotOptions = null,
        IServiceProvider? fallback = null,
        VariableStore? variables = null,
        ZoneCopy? copy = null)
    {
        ArgumentNullException.ThrowIfNull(trades);
        ArgumentNullException.ThrowIfNull(parties);
        ArgumentNullException.ThrowIfNull(snapshotSink);

        _trades = trades;
        _parties = parties;
        _snapshotSink = snapshotSink;
        _effectHandlers = effectHandlers;
        _itemCustody = itemCustody;
        _itemHistory = itemHistory;
        _chatModeration = chatModeration;
        _chatRouting = chatRouting;
        _groundItemOptions = groundItemOptions ?? new GroundItemOptions();
        _snapshotOptions = snapshotOptions;
        _variables = variables ?? new VariableStore();
        _fallback = fallback;
        _copy = copy;
    }

    /// <inheritdoc />
    public object? GetService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        if (serviceType == typeof(TradeRegistry) || serviceType == typeof(IInventoryReservationQuery))
        {
            return _trades;
        }

        if (serviceType == typeof(PartyRegistry))
        {
            return _parties;
        }

        if (serviceType == typeof(ICharacterSnapshotSink))
        {
            return _snapshotSink;
        }

        if (serviceType == typeof(EffectHandlerRegistry))
        {
            return _effectHandlers;
        }

        if (serviceType == typeof(IItemCustodyJournal))
        {
            return _itemCustody;
        }

        if (serviceType == typeof(IItemHistoryJournal))
        {
            return _itemHistory;
        }

        if (serviceType == typeof(IChatModerationQuery))
        {
            return _chatModeration;
        }

        if (serviceType == typeof(IChatRoutingQuery))
        {
            return _chatRouting;
        }

        if (serviceType == typeof(GroundItemOptions))
        {
            return _groundItemOptions;
        }

        if (serviceType == typeof(CharacterSnapshotOptions))
        {
            return _snapshotOptions;
        }

        if (serviceType == typeof(VariableStore))
        {
            return _variables;
        }

        if (serviceType == typeof(ZoneCopy))
        {
            return _copy;
        }

        if (serviceType == typeof(EventStage))
        {
            return _eventStage;
        }

        return _fallback?.GetService(serviceType);
    }
}

/// <summary>
/// The single authoritative registration list of the engine's built-in simulation systems.
/// </summary>
/// <remarks>
/// <para>
/// Both the production server (<c>ProductionServerZoneLayout</c>) and the deterministic simulation harness
/// (<c>HarnessWorld</c>) build their zone graphs from this module, so tests run the exact same system set
/// as production and modules can order against built-in <c>rpg.*</c> system names.
/// </para>
/// <para>
/// Systems that depend on per-zone or world-scoped services resolve them from the <see cref="IServiceProvider"/>
/// passed to <see cref="ServerModel.CreateDescriptors"/> or <see cref="ServerModel.CreateSystems"/> (typically
/// a <see cref="ZoneServiceProvider"/>).
/// </para>
/// </remarks>
public sealed class RpgServer : IServerModule
{
    private readonly Func<IReadOnlyList<Action<ServerBuilder>>, IEnumerable<Action<ServerBuilder>>>? _order;

    /// <summary>Initializes the built-in server module.</summary>
    public RpgServer()
    {
    }

    /// <summary>
    /// Initializes the built-in server module with a custom registration order transform, used by tests to
    /// prove that shuffling registration order does not change the system graph or state hash.
    /// </summary>
    /// <param name="order">A transform that reorders the system registration actions.</param>
    public RpgServer(Func<IReadOnlyList<Action<ServerBuilder>>, IEnumerable<Action<ServerBuilder>>> order)
    {
        ArgumentNullException.ThrowIfNull(order);
        _order = order;
    }

    /// <summary>Builds the default engine-only <see cref="GameModel"/> with <see cref="RpgShared"/> and <see cref="RpgServer"/>.</summary>
    public static GameModel CreateDefaultGame() =>
        new GameBuilder()
            .Add<RpgShared>()
            .AddServer<RpgServer>()
            .Build();

    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);

        Action<ServerBuilder>[] registrations =
        [
            static s => s.AddSystem<StatusSystem>(
                services => new StatusSystem(Require<PartyRegistry>(services)), name: "rpg.statuses"),
            static s => s.AddSystem(
                services => new MovementSystem(
                    Optional<VariableStore>(services), Require<PartyRegistry>(services), Optional<EventStage>(services),
                    Optional<IGameDay>(services)),
                name: "rpg.movement"),
            static s => s.AddSystem(
                services => new MapAreaSystem(
                    Optional<VariableStore>(services), Require<PartyRegistry>(services), Optional<IGameDay>(services)),
                name: "rpg.map_area"),
            static s => s.AddSystem(
                services => new EventSystem(
                    Optional<VariableStore>(services),
                    Require<PartyRegistry>(services),
                    Optional<EventStage>(services),
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services),
                    Optional<IGameDay>(services),
                    Optional<ZoneCopy>(services)),
                name: "rpg.events"),
            static s => s.AddSystem(
                services => new EventTriggerSystem(Optional<VariableStore>(services)), name: "rpg.event_triggers"),
            static s => s.AddSystem(
                services => new CombatSystem(Require<PartyRegistry>(services), Optional<VariableStore>(services)),
                name: "rpg.combat"),
            static s => s.AddSystem(
                services => new SpellSystem(
                    Require<PartyRegistry>(services),
                    Optional<VariableStore>(services),
                    Require<TradeRegistry>(services),
                    Optional<IGameDay>(services)),
                name: "rpg.spells"),
            static s => s.AddSystem<AggroSystem>(name: "rpg.aggro"),
            static s => s.AddSystem<NpcBrainSystem>(name: "rpg.npc_brain"),
            static s => s.AddSystem<ThreatSystem>(name: "rpg.threat"),
            static s => s.AddSystem<VitalsRegenSystem>(name: "rpg.vitals_regen"),
            static s => s.AddSystem<CustomVitalsSystem>(name: "rpg.custom_vitals"),
            static s => s.AddSystem<HotbarSystem>(name: "rpg.hotbar"),
            static s => s.AddSystem(
                services => new MapNoteSystem(Optional<VariableStore>(services)), name: "rpg.map_notes"),
            static s => s.AddSystem(
                services => new ExploreSystem(Optional<VariableStore>(services)), name: "rpg.explore"),
            static s => s.AddSystem(
                services => new InventorySystem(
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services),
                    Optional<VariableStore>(services),
                    Require<PartyRegistry>(services),
                    Optional<IGameDay>(services)),
                name: "rpg.inventory"),
            static s => s.AddSystem(
                services => new LevelRewardSystem(Require<TradeRegistry>(services)),
                name: "rpg.level_rewards"),
            static s => s.AddSystem(
                services => new EffectSystem(
                    Require<TradeRegistry>(services),
                    Optional<EffectHandlerRegistry>(services),
                    variables: Optional<VariableStore>(services),
                    parties: Require<PartyRegistry>(services),
                    day: Optional<IGameDay>(services)),
                name: "rpg.effects"),
            static s => s.AddSystem(
                services => new EquipmentSystem(Require<TradeRegistry>(services)),
                name: "rpg.equipment"),
            static s => s.AddSystem(
                services => new ShopSystem(
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services),
                    Optional<VariableStore>(services),
                    Require<PartyRegistry>(services),
                    Optional<EventStage>(services),
                    Optional<IGameDay>(services)),
                name: "rpg.shops"),
            static s => s.AddSystem(
                services => new DialogueSystem(
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services),
                    Optional<VariableStore>(services),
                    Require<PartyRegistry>(services),
                    Optional<IGameDay>(services)),
                name: "rpg.dialogue"),
            static s => s.AddSystem(
                services => new QuestSystem(
                    Require<PartyRegistry>(services),
                    Optional<VariableStore>(services),
                    Optional<IGameDay>(services)),
                name: "rpg.quests"),
            static s => s.AddSystem(
                services => new ChatSystem(
                    Optional<IChatModerationQuery>(services),
                    Optional<IChatRoutingQuery>(services)),
                name: "rpg.chat"),
            static s => s.AddSystem<CryBits.Simulation.Systems.Chat.EmoteSystem>(name: "rpg.emotes"),
            static s => s.AddSystem(
                services => new GroundItemSystem(
                    Require<TradeRegistry>(services),
                    Optional<GroundItemOptions>(services)?.DespawnTicks ?? GroundItemSystem.DefaultDespawnTicks,
                    Optional<IItemCustodyJournal>(services),
                    Optional<IItemHistoryJournal>(services),
                    Require<PartyRegistry>(services),
                    Optional<VariableStore>(services),
                    Optional<IGameDay>(services)),
                name: "rpg.ground_items"),
            static s => s.AddSystem(
                services => new NpcSpawnSystem(Optional<ZoneCopy>(services), Optional<EventStage>(services)),
                name: "rpg.npc_spawn"),
            static s => s.AddSystem<LevelingSystem>(name: "rpg.progression"),
            static s => s.AddSystem<NpcRespawnSystem>(name: "rpg.npc_respawn"),
            static s => s.AddSystem(
                services => new DeathSystem(Require<PartyRegistry>(services), Optional<VariableStore>(services)),
                name: "rpg.death"),
            static s => s.AddSystem(
                services => new PartySystem(Require<PartyRegistry>(services)),
                name: "rpg.party"),
            static s => s.AddSystem(
                services => new TradeSystem(
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services)),
                name: "rpg.trade"),
            static s => s.AddSystem(
                services => new CharacterSnapshotSystem(
                    Require<ICharacterSnapshotSink>(services),
                    Require<PartyRegistry>(services),
                    OptionalValue<CharacterSnapshotOptions>(services),
                    variables: Optional<VariableStore>(services)),
                name: "rpg.character_snapshot"),
        ];

        IEnumerable<Action<ServerBuilder>> ordered = _order is null ? registrations : _order(registrations);
        foreach (Action<ServerBuilder> register in ordered)
        {
            register(server);
        }
    }

    private static T Require<T>(IServiceProvider services)
        where T : class =>
        services.GetService(typeof(T)) as T
        ?? throw new ModuleException($"RpgServer: zone services do not provide {typeof(T).Name}.");

    private static T? Optional<T>(IServiceProvider services)
        where T : class =>
        services.GetService(typeof(T)) as T;

    private static T? OptionalValue<T>(IServiceProvider services)
        where T : struct =>
        services.GetService(typeof(T)) is T value ? value : null;
}
