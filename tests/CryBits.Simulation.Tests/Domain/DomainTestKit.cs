using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Contracts.Components;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Domain.Trade;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Systems.Inventory;
using CryBits.Simulation.Tests.Systems.Core;
using CryBits.Simulation.Tests.Systems.Inventory;
using CryBits.Simulation.Zones;
using MovementComponent = CryBits.Contracts.Components.Movement;
using ProgressionComponent = CryBits.Contracts.Components.Progression;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Tests.Domain;

/// <summary>
/// Shared fixtures for the W4-J and W4-K domain and snapshot tests.
/// </summary>
internal static class DomainTestKit
{
    /// <summary>The content snapshot the domain fixtures run against.</summary>
    internal static ContentSnapshot Content() => InventoryTestKit.NewContent();

    /// <summary>The primary map identity of the fixture content.</summary>
    internal static MapId Map => CoreSystemTestKit.Map;

    /// <summary>The content revision every fixture pins.</summary>
    internal static ContentRevision Revision => CoreSystemTestKit.Revision;

    /// <summary>Creates a deterministic, non-empty entity key.</summary>
    /// <param name="value">The value that identifies the key.</param>
    /// <returns>A non-empty key.</returns>
    internal static EntityKey Key(int value) => CoreSystemTestKit.Key(value);

    /// <summary>Creates a tick value.</summary>
    /// <param name="value">The tick number.</param>
    /// <returns>The tick.</returns>
    internal static Tick At(long value) => new(value);

    /// <summary>Builds an inventory whose slots hold the supplied stacks, from slot zero.</summary>
    /// <param name="stacks">The stacks to place, in slot order.</param>
    /// <returns>The inventory value.</returns>
    internal static InventoryState Inventory(params (ContentId<ItemDefinition> Item, int Amount)[] stacks) =>
        InventoryTestKit.Inventory(stacks);

    /// <summary>Creates a party registry with a recording store.</summary>
    /// <param name="rules">The party rules, or <see langword="null"/> for the defaults.</param>
    /// <param name="store">The recording store, or <see langword="null"/> for a new one.</param>
    /// <param name="idSeed">The first party identity value.</param>
    /// <returns>The registry and its store.</returns>
    internal static (PartyRegistry Registry, RecordingPartyStore Store) NewPartyRegistry(
        PartyRules? rules = null,
        RecordingPartyStore? store = null,
        ulong idSeed = PartyRegistry.DefaultIdSeed)
    {
        var recording = store ?? new RecordingPartyStore();
        return (new PartyRegistry(rules ?? PartyRules.Default, recording, idSeed), recording);
    }

    /// <summary>Creates a trade registry with a recording journal.</summary>
    /// <param name="rules">The trade rules, or <see langword="null"/> for the defaults.</param>
    /// <param name="journal">The recording journal, or <see langword="null"/> for a new one.</param>
    /// <param name="zone">The zone the registry serves, or <see langword="null"/> for the fixture zone.</param>
    /// <param name="idSeed">The first trade identity value.</param>
    /// <returns>The registry and its journal.</returns>
    internal static (TradeRegistry Registry, RecordingTradeJournal Journal) NewTradeRegistry(
        TradeRules? rules = null,
        RecordingTradeJournal? journal = null,
        ZoneId? zone = null,
        ulong idSeed = TradeRegistry.DefaultIdSeed)
    {
        var recording = journal ?? new RecordingTradeJournal();
        return (
            new TradeRegistry(rules ?? TradeRules.Default, zone ?? CoreSystemTestKit.Zone, recording, idSeed),
            recording);
    }

    /// <summary>Creates one empty world with every published component registered.</summary>
    /// <param name="content">The content the world is pinned to; unused, kept for symmetry.</param>
    /// <returns>The world.</returns>
    internal static World NewWorld(ContentSnapshot content)
    {
        _ = content;
        var world = new World();
        world.Components.Register<Position>(ComponentId.Position);
        world.Components.Register<MovementComponent>(ComponentId.Movement);
        world.Components.Register<VitalsComponent>(ComponentId.Vitals);
        world.Components.Register<Appearance>(ComponentId.Appearance);
        world.Components.Register<PlayerProfile>(ComponentId.PlayerProfile);
        world.Components.Register<NpcState>(ComponentId.NpcState);
        world.Components.Register<PathFollow>(ComponentId.PathFollow);
        world.Components.Register<Aggro>(ComponentId.Aggro);
        world.Components.Register<Combat>(ComponentId.Combat);
        world.Components.Register<ProgressionComponent>(ComponentId.Progression);
        world.Components.Register<Spawn>(ComponentId.Spawn);
        world.Components.Register<ZoneTransfer>(ComponentId.ZoneTransfer);
        world.Components.Register<InventoryState>(ComponentId.Inventory);
        world.Components.Register<EquipmentState>(ComponentId.Equipment);
        world.Components.Register<HotbarState>(ComponentId.Hotbar);
        world.Components.Register<ShopSession>(ComponentId.ShopSession);
        world.Components.Register<GroundItem>(ComponentId.GroundItem);
        world.Components.Register<QuestLog>(ComponentId.QuestLog);
        world.Components.Register<CustomVitals>(ComponentId.CustomVitals);
        return world;
    }

    /// <summary>Builds a tick context for one fixture tick.</summary>
    /// <param name="tick">The tick number.</param>
    /// <returns>The context.</returns>
    internal static TickContext TickContext(long tick) =>
        new(At(tick), new TickRate(30), Revision, CoreSystemTestKit.WorldSeed);

    /// <summary>Builds a system context without phase-boundary buffers.</summary>
    /// <param name="world">The world the system mutates.</param>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="tick">The tick number.</param>
    /// <param name="zone">The zone the context represents, or the fixture zone when omitted.</param>
    /// <returns>The context.</returns>
    internal static SystemContext Context(World world, ContentSnapshot content, long tick, ZoneId? zone = null) =>
        new(
            world,
            content,
            TickContext(tick),
            new ZoneSpatialIndex(),
            new ReplicationJournal(8),
            new ZoneRandomStreams(CoreSystemTestKit.WorldSeed, zone ?? CoreSystemTestKit.Zone));

    /// <summary>Adds a player entity with the complete character component set.</summary>
    /// <param name="world">The world to add to.</param>
    /// <param name="key">The entity key value.</param>
    /// <param name="inventory">The inventory, or <see langword="null"/> for empty.</param>
    /// <param name="equipment">The equipment, or <see langword="null"/> for empty.</param>
    /// <param name="hotbar">The hotbar, or <see langword="null"/> for empty.</param>
    /// <returns>The player handle.</returns>
    internal static EntityHandle AddPlayer(
        World world,
        int key,
        InventoryState? inventory = null,
        EquipmentState? equipment = null,
        HotbarState? hotbar = null)
    {
        var handle = world.Create(Key(key));
        var tile = new TilePosition(1, 1);

        world.Add(handle, new Position(Map, tile.ToWorldCenter(), Direction.Down));
        world.Add(handle, new VitalsComponent(100, 50, 100, 50));
        world.Add(handle, new Appearance(default, 0, 0, 0, 0));
        world.Add(handle, new PlayerProfile(FixedString64.From("Hero"), InventoryTestKit.HeroClass, 0));
        world.Add(handle, new ProgressionComponent(0, 1, 0, 0, 0, 0, 0, 0));
        world.Add(handle, inventory ?? InventoryState.Empty);
        world.Add(handle, equipment ?? EquipmentState.Empty);
        world.Add(handle, hotbar ?? HotbarState.Empty);
        world.Add(handle, default(QuestLog));
        world.Add(handle, default(ZoneTransfer));
        return handle;
    }
}

/// <summary>A party store that records every durable write and can refuse them.</summary>
internal sealed class RecordingPartyStore : IPartyStore
{
    /// <summary>Gets or sets a value indicating whether the store accepts writes.</summary>
    internal bool Accept { get; set; } = true;

    /// <summary>Gets the accepted writes, in queue order.</summary>
    internal List<PartyMembershipWrite> Writes { get; } = [];

    /// <summary>Gets the number of refused writes.</summary>
    internal int Rejected { get; private set; }

    /// <inheritdoc />
    public bool TryQueue(in PartyMembershipWrite write)
    {
        if (!Accept)
        {
            Rejected++;
            return false;
        }

        Writes.Add(write);
        return true;
    }
}

/// <summary>A trade journal that records entries and can reject them on demand.</summary>
internal sealed class RecordingTradeJournal : ITradeJournal
{
    /// <summary>Gets or sets a value indicating whether the journal accepts a record.</summary>
    internal bool Accept { get; set; } = true;

    /// <summary>Gets the entries the journal accepted or rejected, in attempt order.</summary>
    internal List<TradeJournalEntry> Entries { get; } = [];

    /// <summary>Gets the number of record attempts.</summary>
    internal int Attempts { get; private set; }

    /// <summary>Gets or sets a value indicating whether accepted records are stored immediately.</summary>
    internal bool StoreImmediately { get; set; } = true;

    private readonly HashSet<TradeId> _stored = [];

    /// <summary>Marks an accepted trade as durably stored.</summary>
    /// <param name="trade">The trade identity.</param>
    internal void MarkStored(TradeId trade) => _stored.Add(trade);

    /// <inheritdoc />
    public bool TryRecord(in TradeJournalEntry entry)
    {
        Attempts++;

        if (!Accept)
        {
            return false;
        }

        Entries.Add(entry);
        if (StoreImmediately)
        {
            _stored.Add(entry.Trade);
        }

        return true;
    }

    /// <inheritdoc />
    public bool IsStored(TradeId trade) => StoreImmediately || _stored.Contains(trade);
}

/// <summary>A snapshot sink that records every accepted snapshot and can refuse enqueues by zone.</summary>
internal sealed class RecordingSnapshotSink : ICharacterSnapshotSink, ICharacterSnapshotRefusalSource
{
    private readonly Dictionary<ZoneId, Queue<(EntityKey Key, EntityHandle Handle)>> _refusals = [];

    /// <summary>Gets or sets a value indicating whether the sink accepts snapshots.</summary>
    internal bool Accept { get; set; } = true;

    /// <summary>Gets the accepted snapshots, in enqueue order.</summary>
    internal List<CharacterSnapshot> Snapshots { get; } = [];

    /// <summary>Gets the number of refused snapshots.</summary>
    internal int Rejected { get; private set; }

    /// <summary>Gets the number of enqueue attempts, accepted or refused.</summary>
    internal int Attempts { get; private set; }

    /// <summary>Records a deferred refusal for one zone of a snapshot the sink already reported as accepted.</summary>
    /// <param name="key">The durable character identity.</param>
    /// <param name="handle">The zone-local handle.</param>
    /// <param name="zone">The zone whose commit refused the snapshot.</param>
    internal void Refuse(EntityKey key, EntityHandle handle, ZoneId zone)
    {
        if (!_refusals.TryGetValue(zone, out var queue))
        {
            queue = new Queue<(EntityKey Key, EntityHandle Handle)>();
            _refusals.Add(zone, queue);
        }

        queue.Enqueue((key, handle));
    }

    /// <inheritdoc />
    public bool TryEnqueue(in CharacterSnapshot snapshot)
    {
        Attempts++;

        if (!Accept)
        {
            Rejected++;
            return false;
        }

        Snapshots.Add(snapshot);
        return true;
    }

    /// <inheritdoc />
    public bool TryTakeRefusal(ZoneId zone, out EntityKey key, out EntityHandle handle)
    {
        if (!_refusals.TryGetValue(zone, out var queue) || queue.Count == 0)
        {
            if (queue is not null)
            {
                _refusals.Remove(zone);
            }

            key = EntityKey.Empty;
            handle = EntityHandle.None;
            return false;
        }

        (key, handle) = queue.Dequeue();
        if (queue.Count == 0)
        {
            _refusals.Remove(zone);
        }

        return true;
    }
}

/// <summary>A snapshot diagnostics sink that records every reported violation.</summary>
internal sealed class RecordingSnapshotDiagnostics : ICharacterSnapshotDiagnostics
{
    /// <summary>Gets the missing component identities, in report order.</summary>
    internal List<ushort> Missing { get; } = [];

    /// <summary>Gets the number of rejected-snapshot reports.</summary>
    internal int Rejected { get; private set; }

    /// <summary>Gets the number of exhausted-tracking reports.</summary>
    internal int TrackingExhaustedReports { get; private set; }

    /// <inheritdoc />
    public void MissingRequiredComponent(EntityKey key, EntityHandle handle, ZoneId zone, ushort componentId) =>
        Missing.Add(componentId);

    /// <inheritdoc />
    public void SnapshotRejected(EntityKey key, EntityHandle handle, ZoneId zone) => Rejected++;

    /// <inheritdoc />
    public void TrackingExhausted(EntityKey key, EntityHandle handle, ZoneId zone) => TrackingExhaustedReports++;
}

/// <summary>A reservation query that marks a fixed set of slots, including empty ones.</summary>
internal sealed class FixedReservationQuery : IInventoryReservationQuery
{
    private readonly int[] _slots;

    /// <summary>Creates the query.</summary>
    /// <param name="slots">The inventory slots that report as reserved.</param>
    internal FixedReservationQuery(params int[] slots) => _slots = slots;

    /// <inheritdoc />
    public bool IsSlotReserved(EntityKey owner, int inventorySlot)
    {
        for (var index = 0; index < _slots.Length; index++)
        {
            if (_slots[index] == inventorySlot)
            {
                return true;
            }
        }

        return false;
    }
}
