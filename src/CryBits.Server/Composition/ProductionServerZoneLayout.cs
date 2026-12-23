using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Server.Admin;
using CryBits.Server.Options;
using CryBits.Server.Ticking;
using CryBits.Contracts.Components;
using CryBits.Simulation.Domain.History;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Domain.Trade;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Effects;
using CryBits.Simulation.Systems.Ai;
using CryBits.Simulation.Systems.Chat;
using CryBits.Simulation.Systems.Combat;
using CryBits.Simulation.Systems.Death;
using CryBits.Simulation.Systems.Equipment;
using CryBits.Simulation.Systems.GroundItems;
using CryBits.Simulation.Systems.Hotbar;
using CryBits.Simulation.Systems.Inventory;
using CryBits.Simulation.Systems.Movement;
using CryBits.Simulation.Systems.Progression;
using CryBits.Simulation.Systems.Dialogues;
using CryBits.Simulation.Systems.Quests;
using CryBits.Simulation.Systems.Shops;
using CryBits.Simulation.Systems.Spawning;
using CryBits.Simulation.Systems.Vitals;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;
using MovementComponent = CryBits.Contracts.Components.Movement;
using SimulationWorld = CryBits.Simulation.Ecs.World;

namespace CryBits.Server.Composition;

/// <summary>
/// The gameplay zone layout of a real server: the full component registry, the production system graph, and
/// one factory per zone.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="EmptyServerZoneLayout"/> exists so a host that composes no gameplay reports zero zones instead of
/// inventing one. This is the opposite: the layout a product server binds. Every zone registers all
/// seventeen published component ids, so the zone can host a player, be replicated, and be saved; a world
/// without that registry could be entered but never simulated.
/// </para>
/// <para>
/// <b>Scope of the systems.</b> The graph is the merged W4 gameplay set in the W4 phase order: path planning
/// in <see cref="SystemPhase.PreSimulation"/>; movement, combat, aggro, NPC brain, vitals, hotbar, inventory,
/// equipment, and shops in <see cref="SystemPhase.Simulation"/>; ground items, NPC spawn, parties, and trades
/// in <see cref="SystemPhase.GlobalDomain"/>; leveling and death in
/// <see cref="SystemPhase.PostSimulation"/>; character snapshot extraction in
/// <see cref="SystemPhase.Persistence"/>. Chat runs in <see cref="SystemPhase.Simulation"/> after the systems
/// whose state it validates against. Every shared writer is ordered by the declarations the systems already
/// carry, so the graph builds without an ambiguous-writer or cycle error; a plan that would not is refused at
/// construction instead of at the first tick.
/// </para>
/// <para>
/// <b>Registry ownership.</b> Party membership is world-scoped and keyed by <see cref="EntityKey"/>
/// (ADR-053), so one <see cref="PartyRegistry"/> is shared by every zone's party system and by every
/// character snapshot extraction. Trade sessions hold zone-local handles, so each zone owns its own
/// <see cref="TradeRegistry"/>, and that same registry is the inventory reservation query of the zone's
/// inventory, equipment, shop, and ground-item systems.
/// </para>
/// <para>
/// <b>Factories.</b> Each definition carries its own factory, so the tick host builds a zone whose world
/// registers the components the zone's systems and the replication projection read. The factory closes over
/// the zone identity and seed only; it captures no world, so two hosts that compose the same layout create
/// the same zones with the same seeds and a comparable state hash.
/// </para>
/// </remarks>
public sealed class ProductionServerZoneLayout : IServerZoneLayout
{
    /// <summary>
    /// The zone identity a server serves when no zone is configured and the game's maps name none.
    /// </summary>
    /// <remarks>
    /// A fresh deployment with no game content and no configured zone still has to admit a player. Character
    /// states written against another zone identity stay unroutable until that identity is declared in
    /// <see cref="ServerOptions.ZoneIds"/> or a map names it, so a real deployment configures the zones it
    /// actually persists.
    /// </remarks>
    public static readonly ZoneId DefaultZone = new(Guid.Parse("9f1c2a4e-7b3d-4c5a-8e6f-0a1b2c3d4e5f"));

    /// <summary>The world seed a server uses when none is configured.</summary>
    /// <remarks>
    /// The seed is configuration because it must be constant for the life of the world. The zone identity
    /// seeds the random streams as well, so two zones of one host never share a stream.
    /// </remarks>
    public const ulong DefaultWorldSeed = 1;

    private readonly ServerZoneDefinition[] _zones;
    private readonly TradeRegistry[] _trades;
    private readonly Func<ZoneId, ulong, (ServerZoneDefinition, TradeRegistry)> _build;
    private readonly ServerModel? _modules;
    private readonly IServiceProvider? _services;
    private readonly ILogger? _logger;
    private readonly Action<SimulationWorld>? _registerComponents;

    /// <summary>Creates the layout for a fixed set of zones.</summary>
    /// <param name="zones">The zone identities to simulate. An empty sequence is refused.</param>
    /// <param name="snapshotSink">
    /// The sink the character snapshot system enqueues to. Required: a zone that cannot extract a character
    /// snapshot would silently skip a required save.
    /// </param>
    /// <param name="worldSeed">The constant world seed of every zone.</param>
    /// <param name="partyStore">The party durability port, or <see langword="null"/> for none.</param>
    /// <param name="tradeJournal">The trade durability port, or <see langword="null"/> for a bounded in-memory one.</param>
    /// <param name="itemCustody">
    /// The dropped-item custody port the ground-item system uses to hold stacks durably and pair pickups.
    /// A host with a trade journal must supply it explicitly; a host without one gets a warning when the
    /// layout has a logger, because dropped stacks are then not durable.
    /// </param>
    /// <param name="journalCapacity">
    /// The replication journal retention window, or <see cref="ReplicationJournal.DefaultCapacity"/>.
    /// </param>
    /// <param name="groundItemDespawnTicks">
    /// The ground-item lifetime, or <see cref="GroundItemSystem.DefaultDespawnTicks"/>.
    /// </param>
    /// <param name="snapshotOptions">
    /// The character snapshot cadence, or <see cref="CharacterSnapshotOptions.Default"/>.
    /// </param>
    /// <param name="loggerFactory">The logger factory, or <see langword="null"/> for none.</param>
    /// <param name="partyRegistry">
    /// The shared world-scoped party registry, or <see langword="null"/> to create one over
    /// <paramref name="partyStore"/>. The composition root supplies the shared instance so the presence sink,
    /// spawn producer, and every zone party system use one registry.
    /// </param>
    /// <param name="effectHandlers">
    /// The effect handlers available to each zone's effect system, or <see langword="null"/> for the built-ins.
    /// </param>
    /// <param name="registerComponents">
    /// An optional hook that registers module components in every zone world, or <see langword="null"/> for
    /// engine components only.
    /// </param>
    /// <param name="modules">
    /// The frozen server part of the game's modules, or <see langword="null"/> for the engine alone.
    /// </param>
    /// <param name="services">
    /// The service provider module systems are built from when they ask for zone services, or
    /// <see langword="null"/> when the game's module systems need none.
    /// </param>
    /// <param name="itemHistory">The item and money history port, or <see langword="null"/> when history is off.</param>
    /// <exception cref="ArgumentNullException"><paramref name="zones"/> or <paramref name="snapshotSink"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="zones"/> is empty, names an empty identity, or declares a zone twice.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The production system graph does not validate, or a trade journal was supplied without an explicit
    /// item custody port.
    /// </exception>
    public ProductionServerZoneLayout(
        IEnumerable<ZoneId> zones,
        ICharacterSnapshotSink snapshotSink,
        ulong worldSeed = DefaultWorldSeed,
        IPartyStore? partyStore = null,
        ITradeJournal? tradeJournal = null,
        IItemCustodyJournal? itemCustody = null,
        int journalCapacity = ReplicationJournal.DefaultCapacity,
        int groundItemDespawnTicks = GroundItemSystem.DefaultDespawnTicks,
        CharacterSnapshotOptions? snapshotOptions = null,
        ILoggerFactory? loggerFactory = null,
        PartyRegistry? partyRegistry = null,
        EffectHandlerRegistry? effectHandlers = null,
        Action<SimulationWorld>? registerComponents = null,
        ServerModel? modules = null,
        IServiceProvider? services = null,
        IItemHistoryJournal? itemHistory = null)
    {
        ArgumentNullException.ThrowIfNull(zones);
        ArgumentNullException.ThrowIfNull(snapshotSink);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(journalCapacity);
        ArgumentOutOfRangeException.ThrowIfNegative(groundItemDespawnTicks);

        var ids = new List<ZoneId>();
        var seen = new HashSet<ZoneId>();

        foreach (var zone in zones)
        {
            if (zone.IsEmpty)
            {
                throw new ArgumentException(
                    "A production zone definition must name a zone identity.",
                    nameof(zones));
            }

            if (!seen.Add(zone))
            {
                throw new ArgumentException(
                    $"The production zone {zone} is declared more than once.",
                    nameof(zones));
            }

            ids.Add(zone);
        }

        if (ids.Count == 0)
        {
            throw new ArgumentException(
                "The production layout must declare at least one zone; a server that simulates no zone binds EmptyServerZoneLayout instead.",
                nameof(zones));
        }

        var logger = loggerFactory?.CreateLogger<ProductionServerZoneLayout>();
        _logger = logger;
        _registerComponents = registerComponents;
        _modules = modules;
        _services = services;

        if (itemCustody is null)
        {
            if (tradeJournal is not null)
            {
                throw new InvalidOperationException(
                    "A production zone layout with a trade journal requires an explicit item custody port; casting the trade journal to IItemCustodyJournal silently disabled item custody.");
            }

            logger?.LogWarning(
                "The production zone layout has no item custody port; dropped ground stacks are not held durably and a pickup between two characters is not paired.");
        }

        var parties = partyRegistry ?? new PartyRegistry(PartyRules.Default, partyStore);
        var definitions = new ServerZoneDefinition[ids.Count];
        var trades = new TradeRegistry[ids.Count];

        _build = (zone, identitySeed) =>
        {
            // ADR-053: a trade session holds zone-local handles, so the registry that owns them belongs to
            // exactly one zone. The party registry is world-scoped and shared across every definition.
            // The identity seed is derived from the zone and the world seed: two zones that both started at
            // the default seed would mint the same trade identities and collide in the journal.
            var registry = new TradeRegistry(
                TradeRules.Default,
                zone,
                tradeJournal ?? new BoundedTradeJournal(),
                identitySeed);

            var descriptors = BuildDescriptors(
                registry,
                parties,
                snapshotSink,
                groundItemDespawnTicks,
                snapshotOptions,
                effectHandlers,
                modules,
                _services,
                itemCustody,
                itemHistory);

            return (
                ServerZoneDefinition.Create(
                    zone,
                    worldSeed,
                    descriptors,
                    CreateFactory(zone, worldSeed, journalCapacity, registerComponents, modules)),
                registry);
        };

        for (var index = 0; index < ids.Count; index++)
        {
            (definitions[index], trades[index]) = _build(ids[index], TradeIdentitySeed(ids[index], worldSeed));
        }

        // Every definition is validated, not only the first: a later zone that cannot be ordered must fail at
        // composition instead of at the first client that enters it.
        for (var index = 0; index < definitions.Length; index++)
        {
            Validate(definitions[index], modules, logger, registerComponents);
        }

        _zones = definitions;
        _trades = trades;
        Parties = parties;
        WorldSeed = worldSeed;
        ValidatedZoneCount = definitions.Length;
    }

    /// <inheritdoc />
    public IReadOnlyList<ServerZoneDefinition> Zones => _zones;

    /// <inheritdoc />
    /// <remarks>
    /// Systems and the trade registry hold per-zone state, so both are made again. The replacement is
    /// validated before either array is touched, so a failed rebuild leaves the layout unchanged.
    /// </remarks>
    public ServerZoneDefinition Rebuild(ServerZoneDefinition definition, int restart)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(restart);

        var index = Array.FindIndex(_zones, zone => zone.Zone == definition.Zone);
        if (index < 0)
        {
            throw new ArgumentException(
                $"The production zone {definition.Zone} does not belong to this layout.",
                nameof(definition));
        }

        var (rebuilt, registry) = _build(
            definition.Zone,
            TradeIdentitySeed(definition.Zone, WorldSeed + ((ulong)restart << 32)));

        // Validate the replacement before mutating the layout: a rebuild that cannot be ordered must leave
        // the previous definition and registry in place.
        Validate(rebuilt, _modules, _logger, _registerComponents);

        _zones[index] = rebuilt;
        _trades[index] = registry;
        return rebuilt;
    }

    /// <summary>The world-scoped party registry every zone's party system shares.</summary>
    /// <remarks>
    /// A coordinator that splits experience or resolves party visibility must use this instance, not a second
    /// registry: two registries would disagree about who belongs to a party.
    /// </remarks>
    public PartyRegistry Parties { get; }

    /// <summary>The zone-scoped trade registries, in declaration order.</summary>
    /// <remarks>
    /// Exposed for a host that has to cancel a disconnecting session's trade
    /// (<see cref="TradeRegistry.CancelFor"/>): the registry that owns the handles must be the one that
    /// releases them.
    /// </remarks>
    public IReadOnlyList<TradeRegistry> Trades => _trades;

    /// <summary>The constant world seed of every zone.</summary>
    public ulong WorldSeed { get; }

    /// <summary>The number of zone plans validated when the layout was constructed.</summary>
    /// <remarks>
    /// Equal to <see cref="Zones"/><c>.Count</c>: the constructor validates every definition, so a later zone
    /// with an unorderable plan fails composition instead of failing the first tick that enters it. Exposed so
    /// a test can pin that the whole set was checked rather than only the first entry.
    /// </remarks>
    public int ValidatedZoneCount { get; }

    /// <summary>Derives the trade identity seed of one zone.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <param name="worldSeed">The layout's constant world seed.</param>
    /// <returns>A non-zero seed that is a function of both inputs.</returns>
    /// <remarks>
    /// <para>
    /// Trade identities end up in the durable journal, so two zones must never mint the same one. Deriving the
    /// seed from the zone identity (and the world seed, so two worlds of the same shard differ) makes that a
    /// property of the layout rather than of declaration order.
    /// </para>
    /// <para>
    /// The mix is a 64-bit FNV-1a over the zone GUID and the world seed. It is deterministic, allocation-free,
    /// and has no cryptographic role. Zero is remapped to one because the registry treats zero as "use the
    /// default seed".
    /// </para>
    /// </remarks>
    public static ulong TradeIdentitySeed(ZoneId zone, ulong worldSeed)
    {
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;

        var hash = offsetBasis;

        Span<byte> bytes = stackalloc byte[16];
        _ = zone.Value.TryWriteBytes(bytes);

        for (var index = 0; index < bytes.Length; index++)
        {
            hash = (hash ^ bytes[index]) * prime;
        }

        for (var shift = 0; shift < 64; shift += 8)
        {
            hash = (hash ^ ((worldSeed >> shift) & 0xFF)) * prime;
        }

        return hash == 0 ? 1UL : hash;
    }

    private static void RegisterWorld(
        SimulationWorld world,
        ServerModel? modules,
        Action<SimulationWorld>? registerComponents)
    {
        if (modules is null)
        {
            RegisterComponents(world);
        }
        else
        {
            modules.RegisterComponents(world);
        }

        registerComponents?.Invoke(world);
    }

    /// <summary>Builds the layout from the server configuration.</summary>
    /// <param name="options">The server options.</param>
    /// <param name="snapshotSink">The character snapshot sink.</param>
    /// <param name="partyStore">The party durability port, or <see langword="null"/> for none.</param>
    /// <param name="tradeJournal">The trade durability port, or <see langword="null"/> for a bounded in-memory one.</param>
    /// <param name="loggerFactory">The logger factory, or <see langword="null"/> for none.</param>
    /// <param name="partyRegistry">The shared world-scoped party registry, or <see langword="null"/> for a fresh one.</param>
    /// <param name="content">The loaded game, whose maps name the zones when none are configured.</param>
    /// <param name="effectHandlers">The effect handlers available to each zone, or <see langword="null"/> for built-ins.</param>
    /// <param name="registerComponents">An optional hook that registers module components in every zone world.</param>
    /// <param name="modules">The frozen server part of the game's modules, or <see langword="null"/> for the engine alone.</param>
    /// <param name="services">The service provider module systems are built from, or <see langword="null"/>.</param>
    /// <param name="itemCustody">
    /// The explicit item custody port, or <see langword="null"/>; when a trade journal is supplied without
    /// it the layout refuses construction instead of silently disabling custody.
    /// </param>
    /// <param name="itemHistory">The item and money history port, or <see langword="null"/> when history is off.</param>
    /// <returns>The configured layout.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A configured zone identity is not a non-empty GUID.</exception>
    /// <remarks>
    /// An unconfigured host serves every zone the loaded game's maps name (one map is one zone unless the map
    /// names another), falling back to <see cref="DefaultZone"/> only when no map names one, so a fresh
    /// deployment admits a player instead of reporting zero zones. A configured list is authoritative: the
    /// identity in a character's saved state has to match one of these zones, or that character is refused
    /// entry until the zone is declared.
    /// </remarks>
    public static ProductionServerZoneLayout Create(
        ServerOptions options,
        ICharacterSnapshotSink snapshotSink,
        IPartyStore? partyStore = null,
        ITradeJournal? tradeJournal = null,
        ILoggerFactory? loggerFactory = null,
        PartyRegistry? partyRegistry = null,
        ContentSnapshot? content = null,
        EffectHandlerRegistry? effectHandlers = null,
        Action<SimulationWorld>? registerComponents = null,
        ServerModel? modules = null,
        IServiceProvider? services = null,
        IItemCustodyJournal? itemCustody = null,
        IItemHistoryJournal? itemHistory = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        var configured = options.ZoneIds;
        var zones = new List<ZoneId>(configured.Length == 0 ? 1 : configured.Length);

        if (configured.Length == 0)
        {
            // Without an explicit list, the server simulates every zone the game's maps name.
            if (content is not null)
            {
                foreach (var map in content.Maps.All)
                {
                    if (!map.Definition.Zone.IsEmpty && !zones.Contains(map.Definition.Zone))
                    {
                        zones.Add(map.Definition.Zone);
                    }
                }
            }

            if (zones.Count == 0)
            {
                zones.Add(DefaultZone);
            }
        }
        else
        {
            foreach (var value in configured)
            {
                if (!Guid.TryParse(value, out var parsed) || parsed == Guid.Empty)
                {
                    throw new ArgumentException(
                        $"The configured zone identity '{value}' is not a non-empty GUID.",
                        nameof(options));
                }

                zones.Add(new ZoneId(parsed));
            }
        }

        return new ProductionServerZoneLayout(
            zones,
            snapshotSink,
            options.ZoneWorldSeed,
            partyStore,
            tradeJournal,
            itemCustody: itemCustody,
            loggerFactory: loggerFactory,
            partyRegistry: partyRegistry,
            effectHandlers: effectHandlers,
            registerComponents: registerComponents,
            modules: modules,
            services: services,
            itemHistory: itemHistory);
    }

    /// <summary>Registers the seventeen published component ids in one world.</summary>
    /// <param name="world">The world to configure.</param>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The registry is the contract the systems, the replication projection, and the character snapshot
    /// extraction all read. A missing id is not a startup error but a runtime one, so the layout registers the
    /// full set rather than the subset one system happens to need.
    /// </remarks>
    public static void RegisterComponents(SimulationWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);

        world.Components.Register<Position>(ComponentId.Position);
        world.Components.Register<MovementComponent>(ComponentId.Movement);
        world.Components.Register<Vitals>(ComponentId.Vitals);
        world.Components.Register<Appearance>(ComponentId.Appearance);
        world.Components.Register<PlayerProfile>(ComponentId.PlayerProfile);
        world.Components.Register<NpcState>(ComponentId.NpcState);
        world.Components.Register<PathFollow>(ComponentId.PathFollow);
        world.Components.Register<Aggro>(ComponentId.Aggro);
        world.Components.Register<Combat>(ComponentId.Combat);
        world.Components.Register<Progression>(ComponentId.Progression);
        world.Components.Register<Spawn>(ComponentId.Spawn);
        world.Components.Register<ZoneTransfer>(ComponentId.ZoneTransfer);
        world.Components.Register<InventoryState>(ComponentId.Inventory);
        world.Components.Register<EquipmentState>(ComponentId.Equipment);
        world.Components.Register<HotbarState>(ComponentId.Hotbar);
        world.Components.Register<ShopSession>(ComponentId.ShopSession);
        world.Components.Register<GroundItem>(ComponentId.GroundItem);
        world.Components.Register<DialogueSession>(ComponentId.DialogueSession);
        world.Components.Register<QuestLog>(ComponentId.QuestLog);
        world.Components.Register<CustomVitals>(ComponentId.CustomVitals);
        world.Components.Register<MapAreaContact>(ComponentId.MapAreaContact);
    }

    /// <summary>Creates the zone factory of one definition.</summary>
    /// <param name="zone">The stable zone identity.</param>
    /// <param name="worldSeed">The constant world seed.</param>
    /// <param name="journalCapacity">The replication journal retention window.</param>
    /// <param name="registerComponents">An optional hook that registers module components in the world.</param>
    /// <param name="modules">The game's frozen server modules, or <see langword="null"/> for the engine alone.</param>
    /// <returns>A factory that builds a fresh zone over a fully registered world.</returns>
    private static Func<ContentSnapshot, ZoneState> CreateFactory(
        ZoneId zone,
        ulong worldSeed,
        int journalCapacity,
        Action<SimulationWorld>? registerComponents,
        ServerModel? modules) =>
        content =>
        {
            var world = new SimulationWorld();
            RegisterWorld(world, modules, registerComponents);

            return new ZoneState(
                zone,
                world,
                content,
                new ZoneSpatialIndex(),
                new ReplicationJournal(journalCapacity),
                worldSeed);
        };

    /// <summary>Builds the production system descriptors of one zone.</summary>
    private static SystemDescriptor[] BuildDescriptors(
        TradeRegistry trades,
        PartyRegistry parties,
        ICharacterSnapshotSink snapshotSink,
        int groundItemDespawnTicks,
        CharacterSnapshotOptions? snapshotOptions,
        EffectHandlerRegistry? effectHandlers,
        ServerModel? modules,
        IServiceProvider? services,
        IItemCustodyJournal? custody,
        IItemHistoryJournal? history)
    {
        var effectSystem = new EffectSystem(trades, effectHandlers ?? modules?.EffectHandlers);
        IChatModerationQuery? moderation = services?.GetService(typeof(ModerationCache)) as IChatModerationQuery;
        ISystem[] systems =
        [
            new MovementSystem(),
            new MapAreaSystem(),
            new CombatSystem(),
            new AggroSystem(),
            new NpcBrainSystem(),
            new VitalsRegenSystem(),
            new CustomVitalsSystem(),
            new HotbarSystem(),
            new InventorySystem(trades, history),
            effectSystem,
            new EquipmentSystem(trades),
            new ShopSystem(trades, history),
            new DialogueSystem(trades, history),
            new QuestSystem(parties),
            new ChatSystem(moderation, new ServerChatRoutingQuery(parties, trades)),
            new GroundItemSystem(trades, groundItemDespawnTicks, custody, history),
            new NpcSpawnSystem(),
            new LevelingSystem(),
            new NpcRespawnSystem(),
            new DeathSystem(parties),
            new PartySystem(parties),
            new TradeSystem(trades, history),
            new CharacterSnapshotSystem(snapshotSink, parties, snapshotOptions),
        ];

        var descriptors = new List<SystemDescriptor>(systems.Length);
        for (var index = 0; index < systems.Length; index++)
        {
            descriptors.Add(systems[index] is EffectSystem effect
                ? effect.CreateDescriptor(enforceWrites: true)
                : SystemDescriptor.FromInstance(systems[index]));
        }

        if (modules is not null)
        {
            descriptors.AddRange(modules.CreateDescriptors(services));
        }

        return [.. descriptors];
    }

    /// <summary>Refuses a plan whose declarations the scheduler cannot order.</summary>
    /// <param name="definition">The definition to validate.</param>
    /// <param name="logger">The logger that receives the informational hazard report, or <see langword="null"/>.</param>
    /// <param name="registerComponents">An optional hook that registers module components in the world.</param>
    /// <param name="modules">The game's frozen server modules, or <see langword="null"/> for the engine alone.</param>
    /// <exception cref="InvalidOperationException">
    /// The declarations are invalid: a duplicate system, an ordering edge that crosses phases or names a
    /// missing system, an ambiguous writer pair, or a cycle.
    /// </exception>
    /// <remarks>
    /// The check runs at composition, not at the first tick. A host that composed an unorderable plan would
    /// otherwise discover it only after a client entered the zone, and the failure would look like a tick
    /// fault instead of a configuration error. A read-after-write hazard is reported, not refused: it is a
    /// legal plan whose order the phase plan happens to define.
    /// </remarks>
    private static void Validate(
        ServerZoneDefinition definition,
        ServerModel? modules,
        ILogger? logger,
        Action<SimulationWorld>? registerComponents)
    {
        var world = new SimulationWorld();
        RegisterWorld(world, modules, registerComponents);

        SystemGraph graph;
        try
        {
            graph = SystemGraph.Build(world.Components, definition.ScheduledSystems);
        }
        catch (Exception exception) when (exception is SystemGraphException or ArgumentException)
        {
            throw new InvalidOperationException(
                $"""
                The production zone graph of {definition.Zone} does not validate. A system declaration is
                invalid: a duplicate system, an ordering edge across phases, an edge naming a system that is
                not scheduled, an ambiguous writer pair, or a cycle.
                """,
                exception);
        }

        if (logger is null)
        {
            return;
        }

        foreach (var hazard in graph.ReadWriteHazards)
        {
            logger.LogDebug(
                "The production zone plan orders the read-after-write pair {Reader} <- {Writer} of {Component} only by phase position, not by a declared edge.",
                hazard.Reader.Name,
                hazard.Writer.Name,
                hazard.Component.Name);
        }
    }
}
