using CryBits.Content.Catalogs;
using CryBits.Core.Collections;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Buffers;
using CryBits.Contracts.Components;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Domain.Trade;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Effects;
using CryBits.Testing.Fakes;
using CryBits.Testing.Hashing;
using CryBits.Testing.Invariants;
using CryBits.Testing.Scenarios;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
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
using System.Collections.Immutable;
using System.Globalization;
using ItemDefinition = CryBits.Content.Definitions.ItemDefinition;
using MovementComponent = CryBits.Contracts.Components.Movement;

namespace CryBits.Testing;

/// <summary>
/// A headless, deterministic simulation world built from the real systems and a fixture content snapshot.
/// </summary>
/// <remarks>
/// <para>
/// The harness owns one <see cref="ZoneState"/> with its real world, spatial index, replication journal, and
/// deterministic random streams, one <see cref="BuffersPhaseBoundary"/> with its command, event, and
/// structural buffers, and one validated <see cref="SystemGraph"/> of the production systems. Nothing is
/// mocked: a tick runs the same movement kernel, combat resolution, loot roll, death and respawn transition,
/// inventory domain, party and trade registries, and snapshot extraction a server would run.
/// </para>
/// <para>
/// Time comes only from <see cref="HarnessClock"/>. Every authoritative identity is explicit (scenario spawn
/// keys) or derived from the world seed by the simulation itself, so a run is reproducible in any process and
/// on any platform.
/// </para>
/// <para>
/// A tick is: advance the clock, begin the zone tick, apply the scheduled actions, execute the graph, clear
/// the consumed commands, run the invariant checks, fingerprint the settled state, and end the tick. A graph
/// failure aborts the zone tick and resets the buffers, so a failed run never leaves an open tick behind.
/// </para>
/// </remarks>
public sealed class HarnessWorld
{
    private readonly HarnessSchemaHashes _schemaHashes;
    private readonly PartyRegistry _partyRegistry;
    private readonly TradeRegistry _tradeRegistry;
    private readonly ICharacterSnapshotSink _snapshotSink;
    private readonly IPartyStore _partyStore;

    private ImmutableArray<ScenarioAction> _actions = ImmutableArray<ScenarioAction>.Empty;
    private int _actionIndex;

    /// <summary>Initializes a harness world.</summary>
    /// <param name="options">The world configuration.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The configuration cannot drive a deterministic tick.</exception>
    public HarnessWorld(HarnessOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Validate(options);

        Options = options;
        Content = options.Content;
        Zone = options.Zone;
        _schemaHashes = HarnessSchemaHashes.Capture(options.Content);

        var world = CreateWorld();
        World = world;
        Spatial = new ZoneSpatialIndex();
        Journal = new ReplicationJournal(options.JournalCapacity);
        Boundary = new BuffersPhaseBoundary(world);
        State = new ZoneState(options.Zone, world, options.Content, Spatial, Journal, options.WorldSeed);
        Clock = new HarnessClock(options.StartTick, options.Rate);

        _partyStore = options.PartyStore ?? new InMemoryPartyStore();
        _partyRegistry = new PartyRegistry(PartyRules.Default, _partyStore, options.PartyIdSeed);
        TradeJournal = options.TradeJournal ?? new InMemoryTradeJournal();
        _tradeRegistry = new TradeRegistry(TradeRules.Default, options.Zone, TradeJournal, options.TradeIdSeed);
        _snapshotSink = options.SnapshotSink ?? new RecordingCharacterSnapshotSink();

        Graph = BuildGraph(options, world, Boundary, _partyRegistry, _tradeRegistry, _snapshotSink);
    }

    /// <summary>Gets the configuration of the world.</summary>
    public HarnessOptions Options { get; }

    /// <summary>Gets the pinned content snapshot.</summary>
    public ContentSnapshot Content { get; }

    /// <summary>Gets the simulated zone.</summary>
    public ZoneId Zone { get; }

    /// <summary>Gets the real zone state the harness drives.</summary>
    public ZoneState State { get; }

    /// <summary>Gets the world the systems mutate.</summary>
    public World World { get; }

    /// <summary>Gets the spatial index of the zone.</summary>
    public ZoneSpatialIndex Spatial { get; }

    /// <summary>Gets the replication journal of the zone.</summary>
    public ReplicationJournal Journal { get; }

    /// <summary>Gets the phase boundary that owns the command, event, and structural buffers.</summary>
    public BuffersPhaseBoundary Boundary { get; }

    /// <summary>Gets the validated execution plan of the production systems.</summary>
    public SystemGraph Graph { get; }

    /// <summary>Gets the virtual clock of the run.</summary>
    public HarnessClock Clock { get; }

    /// <summary>Gets the world coordinator's party registry.</summary>
    public PartyRegistry Party => _partyRegistry;

    /// <summary>Gets the world coordinator's trade registry.</summary>
    public TradeRegistry Trade => _tradeRegistry;

    /// <summary>Gets the party durability port the registry writes through.</summary>
    public IPartyStore PartyStore => _partyStore;

    /// <summary>Gets the trade journal port the registry writes through.</summary>
    public ITradeJournal TradeJournal { get; }

    /// <summary>Gets the character snapshot sink the extraction system enqueues to.</summary>
    public ICharacterSnapshotSink SnapshotSink => _snapshotSink;

    /// <summary>Gets the tick the zone currently represents.</summary>
    public Tick Tick => State.Tick;

    /// <summary>Gets the schema identity of the run.</summary>
    public HarnessSchemaHashes SchemaHashes => _schemaHashes;

    /// <summary>Schedules the actions of a scenario on this world.</summary>
    /// <param name="scenario">The scenario to schedule.</param>
    /// <exception cref="ArgumentNullException"><paramref name="scenario"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The scenario content instance, zone, seed, rate, start tick, ground-item lifetime, or identity seed
    /// disagrees with this world.
    /// </exception>
    /// <remarks>The scenario's actions are copied; the scenario itself is not retained.</remarks>
    public void Schedule(HarnessScenario scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);

        if (!ReferenceEquals(scenario.Content, Content))
        {
            throw new ArgumentException(
                "The scheduled scenario must use the world's content snapshot instance.",
                nameof(scenario));
        }

        if (!scenario.Zone.Equals(Zone))
        {
            throw new ArgumentException(
                $"The scheduled scenario is zone {scenario.Zone} but the world simulates zone {Zone}.",
                nameof(scenario));
        }

        if (scenario.WorldSeed != Options.WorldSeed)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The scheduled scenario uses seed {scenario.WorldSeed} but the world uses {Options.WorldSeed}."),
                nameof(scenario));
        }

        if (scenario.Rate.Hertz != Options.Rate.Hertz)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The scheduled scenario uses {scenario.Rate.Hertz} Hz but the world uses {Options.Rate.Hertz} Hz."),
                nameof(scenario));
        }

        if (scenario.StartTick != Options.StartTick)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The scheduled scenario starts at tick {scenario.StartTick.Value} but the world starts at {Options.StartTick.Value}."),
                nameof(scenario));
        }

        if (scenario.GroundItemDespawnTicks != Options.GroundItemDespawnTicks)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The scheduled scenario expires ground stacks after {scenario.GroundItemDespawnTicks} tick(s) but the world uses {Options.GroundItemDespawnTicks}."),
                nameof(scenario));
        }

        if (scenario.PartyIdSeed != Options.PartyIdSeed)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The scheduled scenario seeds party identities at {scenario.PartyIdSeed} but the world uses {Options.PartyIdSeed}."),
                nameof(scenario));
        }

        if (scenario.TradeIdSeed != Options.TradeIdSeed)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The scheduled scenario seeds trade identities at {scenario.TradeIdSeed} but the world uses {Options.TradeIdSeed}."),
                nameof(scenario));
        }

        _actions = scenario.Actions;
        _actionIndex = 0;
    }

    /// <summary>Runs one simulated tick.</summary>
    /// <returns>The tick result: its number, its state fingerprint, and any invariant violations.</returns>
    /// <exception cref="HarnessInvariantException">
    /// A violation was observed and <see cref="HarnessOptions.ThrowOnInvariantViolation"/> is set.
    /// </exception>
    public HarnessTickResult RunTick()
    {
        var tick = Clock.Advance();
        State.BeginTick(tick, Content);

        try
        {
            ApplyActions(tick);

            var context = new SystemContext(
                World,
                Content,
                new TickContext(tick, Options.Rate, Content.Revision, Options.WorldSeed),
                Spatial,
                Journal,
                State.Random,
                Boundary.Commands,
                Boundary.Events,
                Boundary.Structural);

            Graph.Execute(in context);
        }
        catch
        {
            Boundary.Reset();
            State.AbortTick();
            throw;
        }

        Boundary.Commands.Clear();

        var violations = HarnessInvariants.Check(this);
        var stateHash = ComputeStateHash(tick);

        State.EndTick();

        var result = new HarnessTickResult(tick, stateHash, violations);

        if (!violations.IsEmpty && Options.ThrowOnInvariantViolation)
        {
            throw new HarnessInvariantException(violations);
        }

        return result;
    }

    /// <summary>Runs a number of consecutive ticks.</summary>
    /// <param name="ticks">The number of ticks to simulate. Must not be negative.</param>
    /// <returns>The per-tick results of the run.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ticks"/> is negative.</exception>
    public HarnessRunResult Run(int ticks)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ticks);

        var results = ImmutableArray.CreateBuilder<HarnessTickResult>(ticks);

        for (var index = 0; index < ticks; index++)
        {
            results.Add(RunTick());
        }

        return new HarnessRunResult(results.MoveToImmutable());
    }

    /// <summary>Computes the canonical state fingerprint of the current state.</summary>
    /// <returns>The 64-bit fingerprint of the settled world.</returns>
    /// <remarks>
    /// The fingerprint pins everything that changes what a tick means: the world seed, the zone, the tick, the
    /// content revision and schema version, the tick rate, and both schema hashes. The component stream follows
    /// from <see cref="CanonicalStateHasher"/>.
    /// </remarks>
    public ulong ComputeStateHash() => ComputeStateHash(State.Tick);

    /// <summary>Finds the live handle of a durable identity.</summary>
    /// <param name="key">The durable identity.</param>
    /// <returns>The handle of the live entity that owns the key.</returns>
    /// <exception cref="InvalidOperationException">No live entity owns the key.</exception>
    public EntityHandle FindHandle(EntityKey key)
    {
        if (TryFindHandle(key, out var handle))
        {
            return handle;
        }

        throw new InvalidOperationException(
            string.Create(
                CultureInfo.InvariantCulture,
                $"No live entity owns the key {key} at tick {State.Tick.Value}."));
    }

    /// <summary>Tries to find the live handle of a durable identity.</summary>
    /// <param name="key">The durable identity.</param>
    /// <param name="handle">The live handle when one exists.</param>
    /// <returns><see langword="true"/> when a live entity owns the key.</returns>
    public bool TryFindHandle(EntityKey key, out EntityHandle handle)
    {
        foreach (var candidate in World.Entities.Alive())
        {
            if (World.Entities.Key(candidate).Equals(key))
            {
                handle = candidate;
                return true;
            }
        }

        handle = EntityHandle.None;
        return false;
    }

    /// <summary>Counts the quantity of one item across inventories, equipment, and the ground.</summary>
    /// <param name="item">The item definition to count.</param>
    /// <returns>The total quantity of the item in the world.</returns>
    /// <exception cref="ArgumentException"><paramref name="item"/> is empty.</exception>
    /// <remarks>
    /// The count is a conservation aid for a scenario: a trade, a drop, and a pickup move quantity between
    /// containers without changing the total, while loot and a shop change it deliberately.
    /// </remarks>
    public long TotalItemQuantity(ContentId<ItemDefinition> item)
    {
        if (item.IsEmpty)
        {
            throw new ArgumentException("The item identity must not be empty.", nameof(item));
        }

        long total = 0;

        foreach (var handle in World.Entities.Alive())
        {
            if (World.Components.TryGet<InventoryState>(out var inventories) && inventories.Has(handle))
            {
                total += QuantityOf(inventories.Read(handle).Slots, item);
            }

            if (World.Components.TryGet<EquipmentState>(out var equipment) && equipment.Has(handle))
            {
                total += QuantityOf(equipment.Read(handle).Slots, item);
            }

            if (World.Components.TryGet<GroundItem>(out var grounds) && grounds.Has(handle))
            {
                var ground = grounds.Read(handle);
                if (ground.Item.Equals(item))
                {
                    total += ground.Amount;
                }
            }
        }

        return total;
    }

    /// <summary>Creates the player entity of a scenario spawn.</summary>
    /// <param name="spawn">The spawn record.</param>
    /// <returns>The handle of the created player.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="spawn"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The spawn record is invalid.</exception>
    public EntityHandle SpawnPlayer(PlayerSpawn spawn)
    {
        ArgumentNullException.ThrowIfNull(spawn);

        if (spawn.Key.IsEmpty)
        {
            throw new ArgumentException("The player spawn key must not be empty.", nameof(spawn));
        }

        if (spawn.Name.Length == 0)
        {
            throw new ArgumentException("The player spawn must carry a character name.", nameof(spawn));
        }

        var handle = World.Create(spawn.Key);
        var tile = spawn.Tile;
        var position = new Position(spawn.Map, tile.ToWorldCenter(), Direction.Down);

        World.Add(handle, position);
        World.Add(handle, IdleMovement(Content.Rules.Movement.WalkUnitsPerTick));
        World.Add(handle, new Vitals(spawn.Hp, spawn.Mp, spawn.MaxHp, spawn.MaxMp));
        World.Add(handle, new Appearance(default, 0, 0, 0, 0));
        World.Add(handle, new PlayerProfile(FixedString64.From(spawn.Name), spawn.Class, 0));
        World.Add(handle, new Progression(spawn.Experience, spawn.Level, 0, 0, 0, 0, 0, 0));
        World.Add(handle, spawn.Inventory);
        World.Add(handle, spawn.Equipment);
        World.Add(handle, spawn.Hotbar);
        World.Add(handle, default(ShopSession));
        World.Add(handle, default(DialogueSession));
        World.Add(handle, default(QuestLog));
        World.Add(handle, new Combat(EntityHandle.None, 0, Content.Rules.Combat.AttackCooldownTicks));
        World.Add(handle, new Aggro(EntityHandle.None, 0, 0));
        World.Add(handle, PathFollow.Empty);
        World.Add(handle, default(ZoneTransfer));

        Spatial.Add(handle, position, collidable: false);
        return handle;
    }

    /// <summary>Creates the non-player character entity of a scenario spawn.</summary>
    /// <param name="spawn">The spawn record.</param>
    /// <returns>The handle of the created NPC.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="spawn"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The spawn record is invalid.</exception>
    public EntityHandle SpawnNpc(NpcSpawn spawn)
    {
        ArgumentNullException.ThrowIfNull(spawn);

        if (spawn.Key.IsEmpty)
        {
            throw new ArgumentException("The NPC spawn key must not be empty.", nameof(spawn));
        }

        if (spawn.Definition.IsEmpty)
        {
            throw new ArgumentException("The NPC spawn must name a definition.", nameof(spawn));
        }

        var handle = World.Create(spawn.Key);
        var tile = spawn.Tile;
        var position = new Position(spawn.Map, tile.ToWorldCenter(), Direction.Down);
        var speed = Content.Definitions.Npcs.TryGet(spawn.Definition, out var definition)
            ? Math.Max(definition.MovementSpeed, 0)
            : 0;

        World.Add(handle, position);
        World.Add(handle, new MovementComponent(0, MovementMode.Walk, speed, Moving: false));
        World.Add(handle, new Vitals(spawn.Hp, 0, spawn.MaxHp, 0));
        World.Add(handle, new NpcState(spawn.Definition, EntityHandle.None, -1, 0));
        World.Add(handle, new Combat(EntityHandle.None, 0, Content.Rules.Combat.AttackCooldownTicks));
        World.Add(handle, new Aggro(EntityHandle.None, 0, 0));
        World.Add(handle, PathFollow.Empty);
        World.Add(handle, new Spawn(spawn.Definition, tile, spawn.RespawnSeconds, 0, spawn.Map));
        World.Add(handle, InventoryState.Empty);
        World.Add(handle, EquipmentState.Empty);
        World.Add(handle, HotbarState.Empty);
        World.Add(handle, default(ShopSession));
        World.Add(handle, default(DialogueSession));
        World.Add(handle, default(QuestLog));

        Spatial.Add(handle, position, collidable: false);
        return handle;
    }

    /// <summary>Creates the ground-item entity of a scenario spawn.</summary>
    /// <param name="spawn">The spawn record.</param>
    /// <returns>The handle of the created ground stack.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="spawn"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The spawn record is invalid.</exception>
    public EntityHandle SpawnGroundItem(GroundItemSpawn spawn)
    {
        ArgumentNullException.ThrowIfNull(spawn);

        if (spawn.Key.IsEmpty)
        {
            throw new ArgumentException("The ground-item spawn key must not be empty.", nameof(spawn));
        }

        if (spawn.Item.IsEmpty || spawn.Amount <= 0)
        {
            throw new ArgumentException("The ground-item spawn must name an item and a positive amount.", nameof(spawn));
        }

        var handle = World.Create(spawn.Key);
        var tile = spawn.Tile;
        var position = new Position(spawn.Map, tile.ToWorldCenter(), Direction.Down);

        World.Add(handle, position);
        World.Add(handle, new GroundItem(spawn.Item, spawn.Amount, spawn.DespawnTick));

        Spatial.Add(handle, position, collidable: false);
        return handle;
    }

    /// <summary>Enqueues one command for the systems of the current tick.</summary>
    /// <typeparam name="T">The command struct type.</typeparam>
    /// <param name="command">The command value.</param>
    public void Enqueue<T>(in T command)
        where T : struct => Boundary.Commands.Add(in command);

    /// <summary>Stages one event fact so the next phase reads it as the previous generation.</summary>
    /// <typeparam name="T">The event struct type.</typeparam>
    /// <param name="fact">The event value.</param>
    public void InjectEvent<T>(in T fact)
        where T : struct
    {
        Boundary.Events.BeginPhase();
        Boundary.Events.Emit(in fact);
        Boundary.Events.EndPhase();
    }

    /// <summary>Builds the production system graph around a world.</summary>
    private static SystemGraph BuildGraph(
        HarnessOptions options,
        World world,
        BuffersPhaseBoundary boundary,
        PartyRegistry parties,
        TradeRegistry trades,
        ICharacterSnapshotSink sink)
    {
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
            new InventorySystem(trades),
            new EffectSystem(trades),
            new EquipmentSystem(trades),
            new ShopSystem(trades),
            new DialogueSystem(trades),
            new QuestSystem(parties),
            new ChatSystem(),
            new GroundItemSystem(trades, options.GroundItemDespawnTicks),
            new NpcSpawnSystem(),
            new NpcRespawnSystem(),
            new LevelingSystem(),
            new DeathSystem(parties),
            new PartySystem(parties),
            new TradeSystem(trades),
            new CharacterSnapshotSystem(sink, parties, options.SnapshotOptions),
        ];

        var descriptors = new SystemDescriptor[systems.Length];

        for (var index = 0; index < systems.Length; index++)
        {
            descriptors[index] = SystemDescriptor.FromInstance(systems[index]);
        }

        return SystemGraph.Build(world.Components, descriptors, boundary);
    }

    /// <summary>Creates a world with every published component registered.</summary>
    private static World CreateWorld()
    {
        var world = new World();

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

        return world;
    }

    /// <summary>Creates an idle movement component centred on a tile.</summary>
    private static MovementComponent IdleMovement(int speed) => new(0, MovementMode.Walk, speed, Moving: false);

    /// <summary>Counts one item across a collection of item stacks.</summary>
    private static long QuantityOf(ReadOnlySpan<ItemStack> slots, ContentId<ItemDefinition> item)
    {
        long total = 0;

        for (var index = 0; index < slots.Length; index++)
        {
            if (slots[index].Item.Equals(item))
            {
                total += slots[index].Amount;
            }
        }

        return total;
    }

    /// <summary>Applies the actions scheduled at a tick, in schedule order.</summary>
    private void ApplyActions(Tick tick)
    {
        if (_actions.IsDefaultOrEmpty)
        {
            return;
        }

        while (_actionIndex < _actions.Length && _actions[_actionIndex].Tick.Value < tick.Value)
        {
            _actionIndex++;
        }

        while (_actionIndex < _actions.Length && _actions[_actionIndex].Tick == tick)
        {
            _actions[_actionIndex].Apply(this);
            _actionIndex++;
        }
    }

    /// <summary>Computes the canonical state fingerprint after a tick settled.</summary>
    private ulong ComputeStateHash(Tick tick)
    {
        var hasher = new StateHasher();
        hasher.Append(Options.WorldSeed);
        CanonicalStateHasher.AppendGuid(ref hasher, Zone.Value);
        hasher.Append(tick.Value);
        CanonicalStateHasher.AppendGuid(ref hasher, Content.Revision.Value);
        hasher.Append(Content.SchemaVersion.Value);
        hasher.Append(Options.Rate.Hertz);

        Span<byte> schema = stackalloc byte[ContentHash.Size];
        _schemaHashes.Combined.WriteTo(schema);
        hasher.Append(schema);

        CanonicalStateHasher.Append(ref hasher, World, _partyRegistry, _tradeRegistry);
        return hasher.Value;
    }

    /// <summary>Rejects a configuration that cannot drive a deterministic tick.</summary>
    private static void Validate(HarnessOptions options)
    {
        if (options.Content is null)
        {
            throw new ArgumentException("The harness options must carry a content snapshot.", nameof(options));
        }

        if (options.Content.Revision.IsEmpty)
        {
            throw new ArgumentException(
                "The harness content snapshot must carry a non-empty revision; a tick is pinned to one published revision.",
                nameof(options));
        }

        if (options.Zone.IsEmpty)
        {
            throw new ArgumentException("The harness options must name a zone identity.", nameof(options));
        }

        if (options.Rate.Hertz < TickRate.MinHertz)
        {
            throw new ArgumentException("The harness options must carry an initialized tick rate.", nameof(options));
        }

        if (options.StartTick.Value < 0)
        {
            throw new ArgumentException("The harness start tick must not be negative.", nameof(options));
        }

        if (options.GroundItemDespawnTicks < 0)
        {
            throw new ArgumentException(
                "The ground-item lifetime must be zero (no expiry) or positive.",
                nameof(options));
        }

        if (options.JournalCapacity <= 0)
        {
            throw new ArgumentException("The replication journal capacity must be positive.", nameof(options));
        }
    }
}
