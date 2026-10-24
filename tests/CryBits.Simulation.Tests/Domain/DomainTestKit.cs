using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Domain.Trade;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Movement.Steps;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Systems.Inventory;
using CryBits.Simulation.Tests.Systems.Core;
using CryBits.Simulation.Tests.Systems.Inventory;
using CryBits.Simulation.Zones;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;
using ProgressionComponent = CryBits.Simulation.Contracts.Components.Progression;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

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
    /// <returns>The registry and its store.</returns>
    internal static (PartyRegistry Registry, RecordingPartyStore Store) NewPartyRegistry(
        PartyRules? rules = null,
        RecordingPartyStore? store = null)
    {
        var recording = store ?? new RecordingPartyStore();
        return (new PartyRegistry(rules ?? PartyRules.Default, recording), recording);
    }

    /// <summary>Creates a trade registry with a recording journal.</summary>
    /// <param name="rules">The trade rules, or <see langword="null"/> for the defaults.</param>
    /// <param name="journal">The recording journal, or <see langword="null"/> for a new one.</param>
    /// <returns>The registry and its journal.</returns>
    internal static (TradeRegistry Registry, RecordingTradeJournal Journal) NewTradeRegistry(
        TradeRules? rules = null,
        RecordingTradeJournal? journal = null)
    {
        var recording = journal ?? new RecordingTradeJournal();
        return (new TradeRegistry(rules ?? TradeRules.Default, recording), recording);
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
    /// <returns>The context.</returns>
    internal static SystemContext Context(World world, ContentSnapshot content, long tick) =>
        new(
            world,
            content,
            TickContext(tick),
            new ZoneSpatialIndex(),
            new ReplicationJournal(8),
            new ZoneRandomStreams(CoreSystemTestKit.WorldSeed, CoreSystemTestKit.Zone));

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

        world.Add(handle, new Position(Map, tile, MovementKernel.TileCenter(tile), Direction.Down));
        world.Add(handle, new VitalsComponent(100, 50, 100, 50));
        world.Add(handle, new Appearance(default, 0, 0, 0, 0));
        world.Add(handle, new PlayerProfile(FixedString64.From("Hero"), InventoryTestKit.HeroClass, 0));
        world.Add(handle, new ProgressionComponent(0, 1, 0, 0, 0, 0, 0, 0));
        world.Add(handle, inventory ?? InventoryState.Empty);
        world.Add(handle, equipment ?? EquipmentState.Empty);
        world.Add(handle, hotbar ?? HotbarState.Empty);
        world.Add(handle, default(ZoneTransfer));
        return handle;
    }
}

/// <summary>A party store that records every durable write.</summary>
internal sealed class RecordingPartyStore : IPartyStore
{
    /// <summary>Gets the recorded writes, in queue order.</summary>
    internal List<PartyMembershipWrite> Writes { get; } = [];

    /// <inheritdoc />
    public void Queue(in PartyMembershipWrite write) => Writes.Add(write);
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

    /// <inheritdoc />
    public bool TryRecord(in TradeJournalEntry entry)
    {
        Attempts++;

        if (!Accept)
        {
            return false;
        }

        Entries.Add(entry);
        return true;
    }
}

/// <summary>A snapshot sink that records every enqueued snapshot.</summary>
internal sealed class RecordingSnapshotSink : ICharacterSnapshotSink
{
    /// <summary>Gets the enqueued snapshots, in enqueue order.</summary>
    internal List<CharacterSnapshot> Snapshots { get; } = [];

    /// <inheritdoc />
    public void Enqueue(in CharacterSnapshot snapshot) => Snapshots.Add(snapshot);
}
