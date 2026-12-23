using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Buffers;
using CryBits.Contracts.Components;
using CryBits.Simulation.Domain.History;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Domain.Trade;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Systems.Combat;
using CryBits.Simulation.Systems.Death;
using CryBits.Simulation.Systems.Equipment;
using CryBits.Simulation.Systems.GroundItems;
using CryBits.Simulation.Systems.Hotbar;
using CryBits.Simulation.Systems.Inventory;
using CryBits.Simulation.Systems.Movement;
using CryBits.Simulation.Systems.Progression;
using CryBits.Simulation.Systems.Shops;
using CryBits.Simulation.Systems.Spawning;
using CryBits.Simulation.Systems.Vitals;
using CryBits.Simulation.Tests.Domain.History;
using CryBits.Simulation.Tests.Systems.Core;
using CryBits.Simulation.Tests.Systems.Inventory;
using CryBits.Simulation.Zones;
using CombatComponent = CryBits.Contracts.Components.Combat;
using MovementComponent = CryBits.Contracts.Components.Movement;
using ProgressionComponent = CryBits.Contracts.Components.Progression;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Tests.Domain;

/// <summary>
/// One domain fixture: the real zone systems plus the party, trade, and snapshot systems, sharing one
/// trade registry as the inventory reservation query.
/// </summary>
internal sealed class DomainZone
{
    /// <summary>Initializes the fixture.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="snapshotSink">The snapshot sink, or <see langword="null"/> for a recording sink.</param>
    internal DomainZone(ContentSnapshot content, ICharacterSnapshotSink? snapshotSink = null)
    {
        Content = content;
        History = new RecordingItemHistoryJournal();
        World = DomainTestKit.NewWorld(content);
        Spatial = new ZoneSpatialIndex();
        Journal = new ReplicationJournal(8);
        Boundary = new BuffersPhaseBoundary(World);
        Random = new ZoneRandomStreams(CoreSystemTestKit.WorldSeed, CoreSystemTestKit.Zone);
        Party = new PartyRegistry(PartyRules.Default, new RecordingPartyStore());
        JournalPort = new RecordingTradeJournal();
        Trade = new TradeRegistry(TradeRules.Default, CoreSystemTestKit.Zone, JournalPort);
        TradeSystem = new TradeSystem(Trade, History);
        Sink = snapshotSink ?? new RecordingSnapshotSink();

        ISystem[] systems =
        [
            new MovementSystem(),
            new CombatSystem(),
            new VitalsRegenSystem(),
            new HotbarSystem(),
            new InventorySystem(Trade, History),
            new EquipmentSystem(Trade),
            new ShopSystem(Trade, History),
            new GroundItemSystem(Trade, history: History),
            new NpcSpawnSystem(),
            new LevelingSystem(),
            new DeathSystem(),
            new PartySystem(Party),
            TradeSystem,
            new CharacterSnapshotSystem(Sink, Party),
        ];

        var descriptors = new SystemDescriptor[systems.Length];
        for (var index = 0; index < systems.Length; index++)
        {
            descriptors[index] = SystemDescriptor.FromInstance(systems[index]);
        }

        Graph = SystemGraph.Build(World.Components, descriptors, Boundary);
    }

    /// <summary>Gets the pinned content snapshot.</summary>
    internal ContentSnapshot Content { get; }

    /// <summary>Gets the world the systems mutate.</summary>
    internal World World { get; }

    /// <summary>Gets the zone spatial index.</summary>
    internal ZoneSpatialIndex Spatial { get; }

    /// <summary>Gets the replication journal.</summary>
    internal ReplicationJournal Journal { get; }

    /// <summary>Gets the phase boundary that owns the buffers.</summary>
    internal BuffersPhaseBoundary Boundary { get; }

    /// <summary>Gets the deterministic random streams.</summary>
    internal ZoneRandomStreams Random { get; }

    /// <summary>Gets the party registry.</summary>
    internal PartyRegistry Party { get; }

    /// <summary>Gets the trade registry.</summary>
    internal TradeRegistry Trade { get; }

    /// <summary>Gets the trade system instance the graph runs.</summary>
    internal TradeSystem TradeSystem { get; }

    /// <summary>Gets the trade journal the registry writes through.</summary>
    internal RecordingTradeJournal JournalPort { get; }

    /// <summary>Gets the item history journal the systems report to.</summary>
    internal RecordingItemHistoryJournal History { get; }

    /// <summary>Gets the snapshot sink the snapshot system enqueues to.</summary>
    internal ICharacterSnapshotSink Sink { get; }

    /// <summary>Gets the validated scheduler graph.</summary>
    internal SystemGraph Graph { get; }

    /// <summary>Adds a fully specified player entity and indexes it.</summary>
    /// <param name="key">The entity key value.</param>
    /// <param name="inventory">The inventory, or <see langword="null"/> for empty.</param>
    /// <param name="equipment">The equipment, or <see langword="null"/> for empty.</param>
    /// <param name="hotbar">The hotbar, or <see langword="null"/> for empty.</param>
    /// <param name="session">The shop session, or <see langword="null"/> for closed.</param>
    /// <param name="hp">The current hit points.</param>
    /// <returns>The player handle.</returns>
    internal EntityHandle AddPlayer(
        int key,
        InventoryState? inventory = null,
        EquipmentState? equipment = null,
        HotbarState? hotbar = null,
        ShopSession? session = null,
        int hp = 100)
    {
        var handle = World.Create(DomainTestKit.Key(key));
        var tile = new TilePosition(1 + (key % 6), 1);
        var position = new Position(DomainTestKit.Map, tile.ToWorldCenter(), Direction.Down);
        var rules = Content.Rules;

        World.Add(handle, position);
        World.Add(handle, new MovementComponent(0, MovementMode.Walk, 140, Moving: false));
        World.Add(handle, new VitalsComponent(hp, 50, 100, 50));
        World.Add(handle, new Appearance(default, 0, 0, 0, 0));
        World.Add(handle, new PlayerProfile(CryBits.Core.Collections.FixedString64.From("Hero"), InventoryTestKit.HeroClass, 0));
        World.Add(handle, new ProgressionComponent(0, 1, 0, 0, 0, 0, 0, 0));
        World.Add(handle, inventory ?? InventoryState.Empty);
        World.Add(handle, equipment ?? EquipmentState.Empty);
        World.Add(handle, hotbar ?? HotbarState.Empty);
        World.Add(handle, session ?? default(ShopSession));
        World.Add(handle, new CombatComponent(EntityHandle.None, 0, rules.Combat.AttackCooldownTicks));
        World.Add(handle, new Aggro(EntityHandle.None, 0, 0));
        World.Add(handle, PathFollow.Empty);
        World.Add(handle, default(ZoneTransfer));

        Spatial.Add(handle, position, collidable: false);
        return handle;
    }

    /// <summary>Adds a command to the buffer the systems consume.</summary>
    /// <typeparam name="T">The command type.</typeparam>
    /// <param name="command">The command value.</param>
    internal void AddCommand<T>(in T command)
        where T : struct => Boundary.Commands.Add(in command);

    /// <summary>Runs one phase and clears the commands the phase consumed.</summary>
    /// <param name="phase">The phase to run.</param>
    /// <param name="tick">The tick number.</param>
    internal void RunPhase(SystemPhase phase, long tick)
    {
        var context = Context(tick);
        Graph.ExecutePhase(phase, in context);
        Boundary.Commands.Clear();
    }

    /// <summary>Runs every phase of one tick.</summary>
    /// <param name="tick">The tick number.</param>
    internal void RunTick(long tick)
    {
        var context = Context(tick);
        Graph.Execute(in context);
        Boundary.Commands.Clear();
    }

    /// <summary>Reads the events the last completed phase emitted.</summary>
    /// <typeparam name="T">The event type.</typeparam>
    /// <returns>The readable events of that type.</returns>
    internal ReadOnlySpan<T> Events<T>()
        where T : struct => Boundary.Events.Read<T>();

    /// <summary>Builds the tick context shared by the systems of one tick.</summary>
    /// <param name="tick">The tick number.</param>
    /// <returns>The context.</returns>
    private SystemContext Context(long tick) =>
        new(
            World,
            Content,
            new TickContext(new Tick(tick), new TickRate(30), DomainTestKit.Revision, CoreSystemTestKit.WorldSeed),
            Spatial,
            Journal,
            Random,
            Boundary.Commands,
            Boundary.Events,
            Boundary.Structural);
}
