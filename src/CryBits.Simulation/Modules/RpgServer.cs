using CryBits.Simulation.Ai;
using CryBits.Simulation.Chat;
using CryBits.Simulation.Combat;
using CryBits.Simulation.Common;
using CryBits.Simulation.Death;
using CryBits.Simulation.Dialogues;
using CryBits.Simulation.Equipment;
using CryBits.Simulation.Events;
using CryBits.Simulation.GroundItems;
using CryBits.Simulation.History;
using CryBits.Simulation.Hotbar;
using CryBits.Simulation.Inventory;
using CryBits.Simulation.Maps;
using CryBits.Simulation.Movement;
using CryBits.Simulation.Party;
using CryBits.Simulation.Progression;
using CryBits.Simulation.Quests;
using CryBits.Simulation.Shops;
using CryBits.Simulation.Spawning;
using CryBits.Simulation.Spells;
using CryBits.Simulation.Statuses;
using CryBits.Simulation.Trade;
using CryBits.Simulation.Vitals;
using CryBits.Contracts.Modules;
using CryBits.Simulation.Effects;
using CryBits.Simulation.Snapshots;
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
                services => new StatusSystem(Require<PartyRegistry>(services))),
            static s => s.AddSystem(
                services => new MovementSystem(
                    Optional<VariableStore>(services), Require<PartyRegistry>(services), Optional<EventStage>(services),
                    Optional<IGameDay>(services))),
            static s => s.AddSystem(
                services => new MapAreaSystem(
                    Optional<VariableStore>(services), Require<PartyRegistry>(services), Optional<IGameDay>(services))),
            static s => s.AddSystem(
                services => new EventSystem(
                    Optional<VariableStore>(services),
                    Require<PartyRegistry>(services),
                    Optional<EventStage>(services),
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services),
                    Optional<IGameDay>(services),
                    Optional<ZoneCopy>(services)),
                name: SystemNames.Events),
            static s => s.AddSystem(
                services => new EventTriggerSystem(Optional<VariableStore>(services)), name: SystemNames.EventTriggers),
            static s => s.AddSystem(
                services => new CombatSystem(Require<PartyRegistry>(services), Optional<VariableStore>(services))),
            static s => s.Game.AddServer<SpellsServer>(),
            static s => s.AddSystem<AggroSystem>(),
            static s => s.AddSystem<NpcBrainSystem>(),
            static s => s.AddSystem<ThreatSystem>(name: SystemNames.Threat),
            static s => s.AddSystem<VitalsRegenSystem>(),
            static s => s.AddSystem<CustomVitalsSystem>(),
            static s => s.AddSystem<HotbarSystem>(),
            static s => s.AddSystem(
                services => new MapNoteSystem(Optional<VariableStore>(services))),
            static s => s.AddSystem(
                services => new ExploreSystem(Optional<VariableStore>(services))),
            static s => s.AddSystem(
                services => new InventorySystem(
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services),
                    Optional<VariableStore>(services),
                    Require<PartyRegistry>(services),
                    Optional<IGameDay>(services))),
            static s => s.AddSystem(
                services => new LevelRewardSystem(Require<TradeRegistry>(services))),
            static s => s.AddSystem(
                services => new EffectSystem(
                    Require<TradeRegistry>(services),
                    Optional<EffectHandlerRegistry>(services),
                    variables: Optional<VariableStore>(services),
                    parties: Require<PartyRegistry>(services),
                    day: Optional<IGameDay>(services)),
                name: SystemNames.Effects),
            static s => s.AddSystem(
                services => new EquipmentSystem(Require<TradeRegistry>(services))),
            static s => s.AddSystem(
                services => new ShopSystem(
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services),
                    Optional<VariableStore>(services),
                    Require<PartyRegistry>(services),
                    Optional<EventStage>(services),
                    Optional<IGameDay>(services))),
            static s => s.AddSystem(
                services => new DialogueSystem(
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services),
                    Optional<VariableStore>(services),
                    Require<PartyRegistry>(services),
                    Optional<IGameDay>(services))),
            static s => s.AddSystem(
                services => new QuestSystem(
                    Require<PartyRegistry>(services),
                    Optional<VariableStore>(services),
                    Optional<IGameDay>(services))),
            static s => s.AddSystem(
                services => new ChatSystem(
                    Optional<IChatModerationQuery>(services),
                    Optional<IChatRoutingQuery>(services))),
            static s => s.AddSystem<CryBits.Simulation.Chat.EmoteSystem>(name: SystemNames.Emotes),
            static s => s.AddSystem(
                services => new GroundItemSystem(
                    Require<TradeRegistry>(services),
                    Optional<GroundItemOptions>(services)?.DespawnTicks ?? GroundItemSystem.DefaultDespawnTicks,
                    Optional<IItemCustodyJournal>(services),
                    Optional<IItemHistoryJournal>(services),
                    Require<PartyRegistry>(services),
                    Optional<VariableStore>(services),
                    Optional<IGameDay>(services))),
            static s => s.AddSystem(
                services => new NpcSpawnSystem(Optional<ZoneCopy>(services), Optional<EventStage>(services))),
            static s => s.AddSystem<LevelingSystem>(),
            static s => s.AddSystem<NpcRespawnSystem>(),
            static s => s.AddSystem(
                services => new DeathSystem(Require<PartyRegistry>(services), Optional<VariableStore>(services))),
            static s => s.AddSystem(
                services => new PartySystem(Require<PartyRegistry>(services)),
                name: SystemNames.Party),
            static s => s.AddSystem(
                services => new TradeSystem(
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services)),
                name: SystemNames.Trade),
            static s => s.AddSystem(
                services => new CharacterSnapshotSystem(
                    Require<ICharacterSnapshotSink>(services),
                    Require<PartyRegistry>(services),
                    OptionalValue<CharacterSnapshotOptions>(services),
                    variables: Optional<VariableStore>(services)),
                name: SystemNames.CharacterSnapshot),
        ];

        // What each feature receives and tells.
        server.Game.AddServer<ChatServer>();
        server.Game.AddServer<CombatServer>();
        server.Game.AddServer<CommonServer>();
        server.Game.AddServer<DeathServer>();
        server.Game.AddServer<DialoguesServer>();
        server.Game.AddServer<EquipmentServer>();
        server.Game.AddServer<EventsServer>();
        server.Game.AddServer<GroundItemsServer>();
        server.Game.AddServer<HotbarServer>();
        server.Game.AddServer<InventoryServer>();
        server.Game.AddServer<PartyServer>();
        server.Game.AddServer<ProgressionServer>();
        server.Game.AddServer<ShopsServer>();
        server.Game.AddServer<SpawningServer>();
        server.Game.AddServer<StatusesServer>();
        server.Game.AddServer<TradeServer>();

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
