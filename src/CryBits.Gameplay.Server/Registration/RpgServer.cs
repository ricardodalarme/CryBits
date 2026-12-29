using CryBits.Contracts.Modules;
using CryBits.Gameplay.Server.Ai;
using CryBits.Gameplay.Server.Areas;
using CryBits.Gameplay.Server.Bank;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Server.Combat;
using CryBits.Gameplay.Server.Death;
using CryBits.Gameplay.Server.Dialogues;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Server.Equipment;
using CryBits.Gameplay.Server.Events;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.GroundItems;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Hotbar;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Maps;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Progression;
using CryBits.Gameplay.Server.Quests;
using CryBits.Gameplay.Server.Saving;
using CryBits.Gameplay.Server.Shops;
using CryBits.Gameplay.Server.Spawning;
using CryBits.Gameplay.Server.Spells;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Server.Summons;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Registration;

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
    private readonly ICharacterSaveSink _saveSink;
    private readonly EffectHandlerRegistry? _effectHandlers;
    private readonly IItemCustodyJournal? _itemCustody;
    private readonly IItemHistoryJournal? _itemHistory;
    private readonly IChatModerationQuery? _chatModeration;
    private readonly IChatRoutingQuery? _chatRouting;
    private readonly GroundItemOptions _groundItemOptions;
    private readonly CharacterSaveOptions? _saveOptions;
    private readonly VariableStore _variables;
    private readonly EventStage _eventStage = new();
    private readonly IServiceProvider? _fallback;
    private readonly IBankVaults _bankVaults;
    private readonly ZoneCopy? _copy;
    private readonly ItemChanges _items;

    /// <summary>Initializes the zone service provider.</summary>
    /// <param name="trades">The zone-scoped trade registry (also the inventory reservation query).</param>
    /// <param name="parties">The world-scoped party registry.</param>
    /// <param name="saveSink">The character snapshot sink.</param>
    /// <param name="effectHandlers">The effect handler registry, or <see langword="null"/> for built-ins.</param>
    /// <param name="itemCustody">The durable ground-item custody port, or <see langword="null"/> when off.</param>
    /// <param name="itemHistory">The item and money history port, or <see langword="null"/> when off.</param>
    /// <param name="chatModeration">The chat moderation query, or <see langword="null"/> when off.</param>
    /// <param name="chatRouting">The chat routing query, or <see langword="null"/> for zone-only routing.</param>
    /// <param name="groundItemOptions">The ground-item lifetime options, or <see langword="null"/> for defaults.</param>
    /// <param name="saveOptions">The character snapshot cadence options, or <see langword="null"/> for defaults.</param>
    /// <param name="fallback">An optional host service provider consulted for any other service type.</param>
    /// <param name="variables">The variable store for character and world variables, or <see langword="null"/> for a new store.</param>
    /// <param name="copy">The map the zone is a copy of; <see langword="null"/> for a shared zone.</param>
    /// <param name="bankVaults">Where banks are kept, or <see langword="null"/> to keep them in memory.</param>
    public ZoneServiceProvider(
        TradeRegistry trades,
        PartyRegistry parties,
        ICharacterSaveSink saveSink,
        EffectHandlerRegistry? effectHandlers = null,
        IItemCustodyJournal? itemCustody = null,
        IItemHistoryJournal? itemHistory = null,
        IChatModerationQuery? chatModeration = null,
        IChatRoutingQuery? chatRouting = null,
        GroundItemOptions? groundItemOptions = null,
        CharacterSaveOptions? saveOptions = null,
        IServiceProvider? fallback = null,
        VariableStore? variables = null,
        ZoneCopy? copy = null,
        IBankVaults? bankVaults = null
    )
    {
        ArgumentNullException.ThrowIfNull(trades);
        ArgumentNullException.ThrowIfNull(parties);
        ArgumentNullException.ThrowIfNull(saveSink);

        _trades = trades;
        _parties = parties;
        _saveSink = saveSink;
        _effectHandlers = effectHandlers;
        _itemCustody = itemCustody;
        _itemHistory = itemHistory;
        _chatModeration = chatModeration;
        _chatRouting = chatRouting;
        _groundItemOptions = groundItemOptions ?? new GroundItemOptions();
        _saveOptions = saveOptions;
        _variables = variables ?? new VariableStore();
        _fallback = fallback;
        _bankVaults = bankVaults ?? new MemoryBankVaults();
        _copy = copy;
        _items = new ItemChanges(_trades, _itemHistory);
    }

    /// <inheritdoc />
    public object? GetService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        if (serviceType == typeof(TradeRegistry) || serviceType == typeof(IInventoryReservationQuery))
        {
            return _trades;
        }

        if (serviceType == typeof(IBankVaults))
        {
            return _bankVaults;
        }

        if (serviceType == typeof(ItemChanges))
        {
            return _items;
        }

        if (serviceType == typeof(PartyRegistry))
        {
            return _parties;
        }

        if (serviceType == typeof(ICharacterSaveSink))
        {
            return _saveSink;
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

        if (serviceType == typeof(CharacterSaveOptions))
        {
            return _saveOptions;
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
    public RpgServer() { }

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
    public static GameModel CreateDefaultGame() => new GameBuilder().Add<RpgShared>().AddServer<RpgServer>().Build();

    /// <summary>Creates a <see cref="PlaceRegistry"/> populated with the built-in shop, bank and crafting handlers.</summary>
    /// <param name="variables">Optional variable store for shop conditions.</param>
    /// <param name="parties">Optional party registry for shop conditions.</param>
    /// <param name="day">Optional game day clock.</param>
    /// <param name="stage">Optional event stage for shops opened by events.</param>
    /// <param name="vaults">Optional bank vault coordinator released on close.</param>
    public static PlaceRegistry CreateBuiltInPlaces(
        VariableStore? variables = null,
        PartyRegistry? parties = null,
        IGameDay? day = null,
        EventStage? stage = null,
        IBankVaults? vaults = null
    )
    {
        var registry = new PlaceRegistry();
        registry.Add(new ShopPlaceHandler(variables, parties, day, stage));
        registry.Add(new BankPlaceHandler(vaults));
        registry.Add(new Crafting.CraftingPlaceHandler());
        return registry;
    }

    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);

        server.AddPlace(services => new ShopPlaceHandler(
            Optional<VariableStore>(services),
            Optional<PartyRegistry>(services),
            Optional<IGameDay>(services),
            Optional<EventStage>(services)
        ));
        server.AddPlace(services => new BankPlaceHandler(Optional<IBankVaults>(services)));
        server.AddPlace(new Crafting.CraftingPlaceHandler());

        Action<ServerBuilder>[] registrations =
        [
            static s =>
                s.AddSystem(services => new StatusSystem(
                    Require<PartyRegistry>(services),
                    s.Registry<PlaceRegistrations>().Resolve(services)
                )),
            static s =>
                s.AddSystem(services => new MovementSystem(
                    Optional<VariableStore>(services),
                    Require<PartyRegistry>(services),
                    Optional<EventStage>(services),
                    Optional<IGameDay>(services)
                )),
            static s =>
                s.AddSystem(services => new MapAreaSystem(
                    Optional<VariableStore>(services),
                    Require<PartyRegistry>(services),
                    Optional<IGameDay>(services)
                )),
            static s =>
                s.AddSystem(services => new EventSystem(
                    Optional<VariableStore>(services),
                    Require<PartyRegistry>(services),
                    Optional<EventStage>(services),
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services),
                    Optional<IGameDay>(services),
                    Optional<ZoneCopy>(services),
                    s.Registry<EventCommandRegistrations>().Handlers,
                    s.Registry<PlaceRegistrations>().Resolve(services)
                )),
            static s => s.AddSystem(services => new Cutscenes.CutsceneSystem(Optional<VariableStore>(services))),
            static s => s.AddSystem(services => new EventTriggerSystem(Optional<VariableStore>(services))),
            static s =>
                s.AddSystem(services => new ProjectileSystem(
                    Require<PartyRegistry>(services),
                    s.Registry<PlaceRegistrations>().Resolve(services)
                )),
            static s =>
                s.AddSystem(services => new CombatSystem(
                    Require<PartyRegistry>(services),
                    Optional<VariableStore>(services),
                    s.Registry<PlaceRegistrations>().Resolve(services)
                )),
            static s => s.Game.AddServer<SpellsServer>(),
            static s =>
                s.AddSystem(services => new AreaSystem(
                    Require<PartyRegistry>(services),
                    s.Registry<PlaceRegistrations>().Resolve(services)
                )),
            static s => s.AddSystem<AggroSystem>(),
            static s =>
                s.AddSystem(services => new NpcBrainSystem(
                    Require<PartyRegistry>(services),
                    s.Registry<PlaceRegistrations>().Resolve(services)
                )),
            static s => s.AddSystem<ThreatSystem>(),
            static s => s.AddSystem<SummonSystem>(),
            static s => s.AddSystem<VitalsRegenSystem>(),
            static s => s.AddSystem<CustomVitalsSystem>(),
            static s => s.AddSystem<HotbarSystem>(),
            static s => s.AddSystem(services => new MapNoteSystem(Optional<VariableStore>(services))),
            static s => s.AddSystem(services => new ExploreSystem(Optional<VariableStore>(services))),
            static s =>
                s.AddSystem(services => new InventorySystem(
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services),
                    Optional<VariableStore>(services),
                    Require<PartyRegistry>(services),
                    Optional<IGameDay>(services)
                )),
            static s =>
                s.AddSystem(services => new LevelRewardSystem(
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services)
                )),
            static s =>
                s.AddSystem(services => new EffectSystem(
                    Require<TradeRegistry>(services),
                    Optional<EffectHandlerRegistry>(services),
                    variables: Optional<VariableStore>(services),
                    parties: Require<PartyRegistry>(services),
                    day: Optional<IGameDay>(services),
                    history: Optional<IItemHistoryJournal>(services),
                    places: s.Registry<PlaceRegistrations>().Resolve(services)
                )),
            static s => s.AddSystem(services => new EquipmentSystem(Require<TradeRegistry>(services))),
            static s =>
                s.AddSystem(services => new ShopSystem(
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services),
                    Optional<VariableStore>(services),
                    Require<PartyRegistry>(services),
                    Optional<EventStage>(services),
                    Optional<IGameDay>(services)
                )),
            static s =>
                s.AddSystem(services => new BankSystem(
                    Require<IBankVaults>(services),
                    Require<TradeRegistry>(services)
                )),
            static s =>
                s.AddSystem(services => new Gathering.GatheringSystem(
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services),
                    Optional<VariableStore>(services),
                    Require<PartyRegistry>(services),
                    Optional<IGameDay>(services)
                )),
            static s =>
                s.AddSystem(services => new Crafting.CraftingSystem(
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services),
                    Optional<VariableStore>(services),
                    Require<PartyRegistry>(services),
                    Optional<IGameDay>(services)
                )),
            static s =>
                s.AddSystem(services => new DialogueSystem(
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services),
                    Optional<VariableStore>(services),
                    Require<PartyRegistry>(services),
                    Optional<IGameDay>(services),
                    s.Registry<PlaceRegistrations>().Resolve(services)
                )),
            static s =>
                s.AddSystem(services => new QuestSystem(
                    Require<PartyRegistry>(services),
                    Optional<VariableStore>(services),
                    Optional<IGameDay>(services)
                )),
            static s =>
                s.AddSystem(services => new ChatSystem(
                    Optional<IChatModerationQuery>(services),
                    Optional<IChatRoutingQuery>(services),
                    Optional<VariableStore>(services),
                    Optional<PartyRegistry>(services),
                    Optional<IGameDay>(services)
                )),
            static s =>
                s.AddSystem(services => new EmoteSystem(
                    Optional<VariableStore>(services),
                    Require<PartyRegistry>(services),
                    Optional<IGameDay>(services)
                )),
            static s =>
                s.AddSystem(services => new GroundItemSystem(
                    Require<TradeRegistry>(services),
                    Optional<GroundItemOptions>(services)?.DespawnTicks ?? GroundItemSystem.DefaultDespawnTicks,
                    Optional<IItemCustodyJournal>(services),
                    Optional<IItemHistoryJournal>(services),
                    Require<PartyRegistry>(services),
                    Optional<VariableStore>(services),
                    Optional<IGameDay>(services)
                )),
            static s =>
                s.AddSystem(services => new NpcSpawnSystem(
                    Optional<ZoneCopy>(services),
                    Optional<EventStage>(services)
                )),
            static s => s.AddSystem<LevelingSystem>(),
            static s => s.AddSystem<NpcRespawnSystem>(),
            static s =>
                s.AddSystem(services => new DeathSystem(
                    Require<PartyRegistry>(services),
                    Optional<VariableStore>(services)
                )),
            static s => s.AddSystem(services => new PartySystem(Require<PartyRegistry>(services))),
            static s =>
                s.AddSystem(services => new TradeSystem(
                    Require<TradeRegistry>(services),
                    Optional<IItemHistoryJournal>(services)
                )),
            static s =>
                s.AddSystem(services => new CharacterSaveSystem(
                    Require<ICharacterSaveSink>(services),
                    OptionalValue<CharacterSaveOptions>(services),
                    variables: Optional<VariableStore>(services)
                )),
        ];

        server.AddVisibilityRule(new TrapVisibility());
        server.AddVisibilityRule(new HiddenNpcVisibility());

        // The engine's own handlers go through the same public registration route a game uses.
        BuiltInEffectHandlers.Configure(server);
        Conditions.BuiltInConditionHandlers.Configure(server);
        BuiltInEventCommands.Configure(server);

        // What each feature receives and tells.
        server.Game.AddServer<ChatServer>();
        server.Game.AddServer<CombatServer>();
        server.Game.AddServer<CommonServer>();
        server.Game.AddServer<AreasServer>();
        server.Game.AddServer<SummonsServer>();
        server.Game.AddServer<EffectsServer>();
        server.Game.AddServer<DeathServer>();
        server.Game.AddServer<DialoguesServer>();
        server.Game.AddServer<EquipmentServer>();
        server.Game.AddServer<EventsServer>();
        server.Game.AddServer<GroundItemsServer>();
        server.Game.AddServer<InventoryServer>();
        server.Game.AddServer<MapsServer>();
        server.Game.AddServer<PartyServer>();
        server.Game.AddServer<ProgressionServer>();
        server.Game.AddServer<ShopsServer>();
        server.Game.AddServer<BankServer>();
        server.Game.AddServer<Crafting.CraftingServer>();
        server.Game.AddServer<Gathering.GatheringServer>();
        server.Game.AddServer<Professions.ProfessionServer>();
        server.Game.AddServer<Social.SocialServer>();
        server.Game.AddServer<SpawningServer>();
        server.Game.AddServer<TradeServer>();

        var ordered = _order is null ? registrations : _order(registrations);
        foreach (var register in ordered)
        {
            register(server);
        }
    }

    private static T Require<T>(IServiceProvider services)
        where T : class =>
        services.GetService(typeof(T)) as T
        ?? throw new ModuleException($"RpgServer: zone services do not provide {typeof(T).Name}.");

    private static T? Optional<T>(IServiceProvider services)
        where T : class => services.GetService(typeof(T)) as T;

    private static T? OptionalValue<T>(IServiceProvider services)
        where T : struct => services.GetService(typeof(T)) is T value ? value : null;
}
