using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Server.GroundItems;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Server.Saving;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Game;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.State;
using CryBits.Simulation.Zones;
using CryBits.Testing.Fakes;
using CryBits.Testing.Hashing;
using CryBits.Testing.Invariants;
using CryBits.Testing.Scenarios;

namespace CryBits.Testing;

/// <summary>
/// A headless, deterministic simulation world built from the real systems and a fixture content snapshot.
/// </summary>
/// <remarks>
/// <para>
/// The harness owns one <see cref="ZoneState"/> with its real world, spatial index, change table, and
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
    private ImmutableArray<ScenarioAction> _actions = [];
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
        SchemaHashes = HarnessSchemaHashes.Capture(options.Content);

        var server = (options.Model ?? RpgServer.CreateDefaultGame()).Server();
        var world = server.CreateWorld();
        World = world;
        Spatial = new ZoneSpatialIndex();
        Boundary = new BuffersPhaseBoundary(world);
        State = new ZoneState(options.Zone, world, options.Content, Spatial, options.WorldSeed);
        Clock = new HarnessClock(options.StartTick, options.Rate);

        Party = new PartyRegistry(PartyRules.Default, options.PartyIdSeed);
        TradeJournal = options.TradeJournal ?? new InMemoryTradeJournal();
        Trade = new TradeRegistry(TradeRules.Default, options.Zone, TradeJournal, options.TradeIdSeed);
        SnapshotSink = options.SnapshotSink ?? new RecordingCharacterSaveSink();

        var zoneServices = new ZoneServiceProvider(
            Trade,
            Party,
            SnapshotSink,
            server.EffectHandlers,
            groundItemOptions: new GroundItemOptions(options.GroundItemDespawnTicks),
            saveOptions: options.SnapshotOptions
        );

        Graph = server.CreateSystems(world, zoneServices, Boundary);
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

    /// <summary>Gets the phase boundary that owns the command, event, and structural buffers.</summary>
    public BuffersPhaseBoundary Boundary { get; }

    /// <summary>Gets the validated execution plan of the production systems.</summary>
    public SystemGraph Graph { get; }

    /// <summary>Gets the virtual clock of the run.</summary>
    public HarnessClock Clock { get; }

    /// <summary>Gets the world coordinator's party registry.</summary>
    public PartyRegistry Party { get; }

    /// <summary>Gets the world coordinator's trade registry.</summary>
    public TradeRegistry Trade { get; }

    /// <summary>Gets the trade journal port the registry writes through.</summary>
    public ITradeJournal TradeJournal { get; }

    /// <summary>Gets the character snapshot sink the extraction system enqueues to.</summary>
    public ICharacterSaveSink SnapshotSink { get; }

    /// <summary>Gets the tick the zone currently represents.</summary>
    public Tick Tick => State.Tick;

    /// <summary>Gets the schema identity of the run.</summary>
    public HarnessSchemaHashes SchemaHashes { get; }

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
                nameof(scenario)
            );
        }

        if (!scenario.Zone.Equals(Zone))
        {
            throw new ArgumentException(
                $"The scheduled scenario is zone {scenario.Zone} but the world simulates zone {Zone}.",
                nameof(scenario)
            );
        }

        if (scenario.WorldSeed != Options.WorldSeed)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The scheduled scenario uses seed {scenario.WorldSeed} but the world uses {Options.WorldSeed}."
                ),
                nameof(scenario)
            );
        }

        if (scenario.Rate.Hertz != Options.Rate.Hertz)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The scheduled scenario uses {scenario.Rate.Hertz} Hz but the world uses {Options.Rate.Hertz} Hz."
                ),
                nameof(scenario)
            );
        }

        if (scenario.StartTick != Options.StartTick)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The scheduled scenario starts at tick {scenario.StartTick.Value} but the world starts at {Options.StartTick.Value}."
                ),
                nameof(scenario)
            );
        }

        if (scenario.GroundItemDespawnTicks != Options.GroundItemDespawnTicks)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The scheduled scenario expires ground stacks after {scenario.GroundItemDespawnTicks} tick(s) but the world uses {Options.GroundItemDespawnTicks}."
                ),
                nameof(scenario)
            );
        }

        if (scenario.PartyIdSeed != Options.PartyIdSeed)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The scheduled scenario seeds party identities at {scenario.PartyIdSeed} but the world uses {Options.PartyIdSeed}."
                ),
                nameof(scenario)
            );
        }

        if (scenario.TradeIdSeed != Options.TradeIdSeed)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The scheduled scenario seeds trade identities at {scenario.TradeIdSeed} but the world uses {Options.TradeIdSeed}."
                ),
                nameof(scenario)
            );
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
                State.Random,
                Boundary.Commands,
                Boundary.Events,
                Boundary.Structural
            );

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
    /// from <see cref="ZoneStateHash"/>.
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
                $"No live entity owns the key {key} at tick {State.Tick.Value}."
            )
        );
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
        World.Add(handle, new VitalPools(spawn.Hp, spawn.Mp, spawn.MaxHp, spawn.MaxMp));
        World.Add(handle, new Appearance(default, 0, 0, 0, 0));
        World.Add(handle, new PlayerProfile(FixedString64.From(spawn.Name), spawn.Class, 0));
        World.Add(handle, new ProgressionState(spawn.Experience, spawn.Level, 0, 0, 0, 0, 0, 0));
        World.Add(handle, spawn.Inventory);
        World.Add(handle, spawn.Equipment);
        World.Add(handle, spawn.Hotbar);
        World.Add(handle, default(ShopSession));
        World.Add(handle, default(DialogueSession));
        World.Add(handle, default(QuestLog));
        World.Add(handle, new AttackState(EntityHandle.None, 0, Content.Rules.Combat.AttackCycleTicks));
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
        World.Add(handle, new MovementState(0, MovementMode.Walk, speed, Moving: false));
        World.Add(handle, new VitalPools(spawn.Hp, 0, spawn.MaxHp, 0));
        World.Add(handle, new NpcState(spawn.Definition, EntityHandle.None, -1, 0));
        World.Add(handle, new AttackState(EntityHandle.None, 0, Content.Rules.Combat.AttackCycleTicks));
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
            throw new ArgumentException(
                "The ground-item spawn must name an item and a positive amount.",
                nameof(spawn)
            );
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

    /// <summary>Creates an idle movement component centred on a tile.</summary>
    private static MovementState IdleMovement(int speed) => new(0, MovementMode.Walk, speed, Moving: false);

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
        hasher.Append(tick.Value);
        AppendGuid(ref hasher, Content.Revision.Value);
        hasher.Append(Content.SchemaVersion.Value);
        hasher.Append(Options.Rate.Hertz);

        Span<byte> schema = stackalloc byte[ContentHash.Size];
        SchemaHashes.Combined.WriteTo(schema);
        hasher.Append(schema);

        var states = new SavedStates([Party]);
        states.Capture();
        hasher.Append(ZoneStateHash.Compute(State));
        states.AppendTo(ref hasher);
        AppendTrades(ref hasher, Trade);
        return hasher.Value;
    }

    private static void AppendGuid(ref StateHasher hasher, Guid value)
    {
        Span<byte> buffer = stackalloc byte[16];
        _ = value.TryWriteBytes(buffer);
        hasher.Append(buffer);
    }

    // Trade sessions belong to no entity and are not saved, so the zone hash does not see them.
    private static void AppendTrades(ref StateHasher hasher, TradeRegistry trades)
    {
        var buffer = new TradeSessionView[TradeRegistry.SessionCapacity];
        var count = trades.CollectSessions(buffer);
        var sessions = new List<TradeSessionView>(count);

        for (var index = 0; index < count; index++)
        {
            sessions.Add(buffer[index]);
        }

        sessions.Sort(static (left, right) => left.Id.CompareTo(right.Id));

        foreach (var session in sessions)
        {
            hasher.Append(session.Id.Value);
            AppendGuid(ref hasher, session.ParticipantA.Value);
            AppendGuid(ref hasher, session.ParticipantB.Value);
            hasher.Append((int)session.State);
            hasher.Append((int)session.Failure);
            hasher.Append((int)session.CancelReason);
            hasher.Append(session.OfferCountA);
            hasher.Append(session.OfferCountB);
            hasher.Append(session.Version);
            hasher.Append(session.ConfirmedA ? (byte)1 : (byte)0);
            hasher.Append(session.ConfirmedB ? (byte)1 : (byte)0);
            hasher.Append(session.CreatedTick);
            hasher.Append(session.InviteExpiryTick);
            AppendOffers(ref hasher, trades.OffersOf(session.Id, session.ParticipantA));
            AppendOffers(ref hasher, trades.OffersOf(session.Id, session.ParticipantB));
        }
    }

    private static void AppendOffers(ref StateHasher hasher, ReadOnlySpan<TradeOffer> offers)
    {
        hasher.Append(offers.Length);

        for (var index = 0; index < offers.Length; index++)
        {
            hasher.Append(offers[index].Slot);
            AppendGuid(ref hasher, offers[index].Item.Value);
            hasher.Append(offers[index].Amount);
        }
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
                nameof(options)
            );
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
                nameof(options)
            );
        }
    }
}
