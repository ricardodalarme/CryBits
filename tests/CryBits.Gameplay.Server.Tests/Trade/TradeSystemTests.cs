using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.GroundItems;
using CryBits.Gameplay.Server.Spawning;
using CryBits.Gameplay.Server.Tests.Inventory;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Tests.Trade;

/// <summary>
/// Covers the trade domain through the real scheduler graph: reservations block the inventory domain,
/// a both-confirmed commit emits exactly one fact after both inventories moved, a journal failure is not a
/// commit, and a lifecycle change cancels the session.
/// </summary>
public sealed class TradeSystemTests
{
    /// <summary>A reserved slot cannot be dropped, sold, equipped, or consumed.</summary>
    [Fact]
    public void Reserved_slots_block_drop_sell_equip_and_use()
    {
        var content = DomainTestKit.Content();
        var zone = new DomainZone(content);
        var inventory = DomainTestKit.Inventory(
            (InventoryTestKit.Sword, 1),
            (InventoryTestKit.Elixir, 3),
            (InventoryTestKit.Rock, 5)
        );
        var actor = zone.AddPlayer(1, inventory);
        var partner = zone.AddPlayer(2);
        Reserve(zone, actor, partner, slot: 0, amount: 1, inventory);

        zone.AddCommand(new PlayerCommand<DropItem>(actor, 1, new DropItem(0, 1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Equal(CommandRejectionReason.ReservationConflict, SingleRejection(zone));
        Assert.Equal(1, zone.World.Read<InventoryState>(actor).GetSlot(0).Amount);

        // Selling the reserved stack is rejected, and the item stays in the inventory.
        using (var write = zone.World.Write<ShopSession>(actor))
        {
            write.Value = new ShopSession(InventoryTestKit.Market, Open: true);
        }

        var keeper = zone.World.Create(CoreSystemTestKit.Key(900));
        zone.World.Add(keeper, zone.World.Read<Position>(actor));
        zone.World.Add(keeper, new NpcState(InventoryTestKit.Merchant, EntityHandle.None, -1, 0));

        zone.AddCommand(
            new PlayerCommand<SellItem>(actor, 2, new SellItem(InventoryTestKit.Market, InventoryTestKit.Sword, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 2);

        Assert.Equal(CommandRejectionReason.ReservationConflict, SingleRejection(zone));
        Assert.Equal(1, zone.World.Read<InventoryState>(actor).GetSlot(0).Amount);

        zone.AddCommand(new PlayerCommand<EquipItem>(actor, 3, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 3);

        Assert.Equal(CommandRejectionReason.ReservationConflict, SingleRejection(zone));
        Assert.Equal(1, zone.World.Read<InventoryState>(actor).GetSlot(0).Amount);
        Assert.True(zone.World.Read<EquipmentState>(actor).Get(EquipmentSlot.Weapon).IsEmpty);

        ReserveSlot(zone, actor, partner, slot: 1, amount: 1);
        zone.AddCommand(new PlayerCommand<UseItem>(actor, 4, new UseItem(1)));
        zone.RunPhase(SystemPhase.Simulation, 4);

        Assert.Equal(CommandRejectionReason.ReservationConflict, SingleRejection(zone));
        Assert.Equal(3, zone.World.Read<InventoryState>(actor).GetSlot(1).Amount);
    }

    /// <summary>A both-confirmed trade moves both stacks and emits one commit fact.</summary>
    [Fact]
    public void Both_confirmed_commit_moves_both_stacks_and_emits_one_fact()
    {
        var zone = new DomainZone(DomainTestKit.Content());
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1));
        var a = zone.AddPlayer(1, inventoryA);
        var b = zone.AddPlayer(2, inventoryB);

        zone.AddCommand(new PlayerCommand<InviteToTrade>(a, 1, new InviteToTrade(b)));
        zone.AddCommand(new PlayerCommand<AcceptTrade>(b, 1, new AcceptTrade(a)));
        zone.AddCommand(new PlayerCommand<OfferTrade>(a, 2, new OfferTrade(b, 0, 10)));
        zone.AddCommand(new PlayerCommand<OfferTrade>(b, 3, new OfferTrade(a, 0, 1)));
        zone.AddCommand(new PlayerCommand<ConfirmTrade>(a, 4, new ConfirmTrade(b, -1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        // One confirmation is not enough.
        Assert.Equal(TradeState.Offering, SessionState(zone, a));
        Assert.Empty(zone.Events<TradeCommittedEvent>().ToArray());
        Assert.Equal(10, zone.World.Read<InventoryState>(a).GetSlot(0).Amount);

        zone.AddCommand(new PlayerCommand<ConfirmTrade>(b, 5, new ConfirmTrade(a, -1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        var committed = zone.Events<TradeCommittedEvent>().ToArray();
        Assert.Single(committed);
        Assert.Equal(a, committed[0].A);
        Assert.Equal(b, committed[0].B);
        Assert.Empty(zone.Events<CommandRejectedEvent>().ToArray());

        // The inventories are already written when the fact is readable.
        Assert.Equal(InventoryTestKit.Sword, zone.World.Read<InventoryState>(a).GetSlot(0).Item);
        Assert.Equal(10, zone.World.Read<InventoryState>(b).GetSlot(0).Amount);
        Assert.Equal(TradeState.Committed, SessionState(zone, a));
        Assert.False(zone.Trade.IsSlotReserved(zone.World.Entities.Key(a), 0));
        Assert.Single(zone.JournalPort.Entries);
    }

    /// <summary>A commit fact is withheld until the durability port reports the pair stored.</summary>
    [Fact]
    public void A_commit_fact_is_held_until_the_pair_is_stored()
    {
        var zone = new DomainZone(DomainTestKit.Content());
        zone.JournalPort.StoreImmediately = false;
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1));
        var a = zone.AddPlayer(1, inventoryA);
        var b = zone.AddPlayer(2, inventoryB);

        zone.AddCommand(new PlayerCommand<InviteToTrade>(a, 1, new InviteToTrade(b)));
        zone.AddCommand(new PlayerCommand<AcceptTrade>(b, 1, new AcceptTrade(a)));
        zone.AddCommand(new PlayerCommand<OfferTrade>(a, 2, new OfferTrade(b, 0, 10)));
        zone.AddCommand(new PlayerCommand<OfferTrade>(b, 3, new OfferTrade(a, 0, 1)));
        zone.AddCommand(new PlayerCommand<ConfirmTrade>(a, 4, new ConfirmTrade(b, -1)));
        zone.AddCommand(new PlayerCommand<ConfirmTrade>(b, 5, new ConfirmTrade(a, -1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Empty(zone.Events<TradeCommittedEvent>().ToArray());
        Assert.Equal(1, zone.TradeSystem.PendingEventCount);
        var trade = Assert.Single(zone.JournalPort.Entries).Trade;

        // The pending event is still withheld on the next tick while storage retries.
        zone.RunPhase(SystemPhase.GlobalDomain, 2);
        Assert.Empty(zone.Events<TradeCommittedEvent>().ToArray());

        zone.JournalPort.MarkStored(trade);
        zone.RunPhase(SystemPhase.GlobalDomain, 3);

        var committed = Assert.Single(zone.Events<TradeCommittedEvent>().ToArray());
        Assert.Equal(a, committed.A);
        Assert.Equal(b, committed.B);
        Assert.Equal(0, zone.TradeSystem.PendingEventCount);

        zone.RunPhase(SystemPhase.GlobalDomain, 4);
        Assert.Empty(zone.Events<TradeCommittedEvent>().ToArray());
    }

    /// <summary>Invite, offer, and confirmation each emit a visible state transition.</summary>
    [Fact]
    public void Trade_transitions_emit_visible_updates_for_both_sides()
    {
        var zone = new DomainZone(DomainTestKit.Content());
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1));
        var a = zone.AddPlayer(1, inventoryA);
        var b = zone.AddPlayer(2, inventoryB);

        zone.AddCommand(new PlayerCommand<InviteToTrade>(a, 1, new InviteToTrade(b)));
        zone.AddCommand(new PlayerCommand<AcceptTrade>(b, 1, new AcceptTrade(a)));
        zone.AddCommand(new PlayerCommand<OfferTrade>(a, 2, new OfferTrade(b, 0, 5)));
        zone.AddCommand(new PlayerCommand<OfferTrade>(b, 3, new OfferTrade(a, 0, 1)));
        zone.AddCommand(new PlayerCommand<ConfirmTrade>(a, 4, new ConfirmTrade(b, -1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        var updates = zone.Events<TradeUpdatedEvent>().ToArray();
        Assert.Equal(
            [
                TradeChangeKind.Invited,
                TradeChangeKind.Accepted,
                TradeChangeKind.OfferChanged,
                TradeChangeKind.OfferChanged,
                TradeChangeKind.Confirmed,
            ],
            updates.Select(update => update.Change).ToArray()
        );
        // An intermediate offer update carries the offers as they stood when it was recorded, not the
        // offers a later command in the same tick added.
        Assert.Equal(1, updates[2].Version);
        Assert.Equal(1, updates[2].OfferCountA);
        Assert.Equal(0, updates[2].OfferCountB);
        Assert.Equal(5, updates[2].OffersA[0].Amount);
        Assert.Equal(2, updates[3].Version);
        Assert.Equal(1, updates[3].OfferCountA);
        Assert.Equal(1, updates[3].OfferCountB);
        Assert.Equal(zone.World.Entities.Key(a), updates[^1].ParticipantA);
        Assert.Equal(zone.World.Entities.Key(b), updates[^1].ParticipantB);
        Assert.Equal(2, updates[^1].Version);
        Assert.True(updates[^1].ConfirmedA);
        Assert.False(updates[^1].ConfirmedB);
        Assert.Equal(1, updates[^1].OfferCountA);
        Assert.Equal(1, updates[^1].OfferCountB);

        zone.AddCommand(new PlayerCommand<CancelTrade>(a, 5, new CancelTrade(b)));
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        var cancelled = Assert.Single(zone.Events<TradeUpdatedEvent>().ToArray());
        Assert.Equal(TradeChangeKind.Cancelled, cancelled.Change);
        Assert.Equal(0, cancelled.OfferCountA);
        Assert.Equal(0, cancelled.OfferCountB);
    }

    /// <summary>An expired invite and a zone transfer both emit a terminal update.</summary>
    [Fact]
    public void Trade_expiry_and_zone_transfer_emit_terminal_updates()
    {
        var zone = new DomainZone(DomainTestKit.Content());
        var a = zone.AddPlayer(1, DomainTestKit.Inventory((InventoryTestKit.Gold, 10)));
        var b = zone.AddPlayer(2);

        zone.AddCommand(new PlayerCommand<InviteToTrade>(a, 1, new InviteToTrade(b)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        Assert.Equal(TradeChangeKind.Invited, Assert.Single(zone.Events<TradeUpdatedEvent>().ToArray()).Change);

        zone.RunPhase(SystemPhase.GlobalDomain, 1 + TradeRules.Default.InviteExpiryTicks);
        var expired = Assert.Single(zone.Events<TradeUpdatedEvent>().ToArray());
        Assert.Equal(TradeChangeKind.Expired, expired.Change);
        Assert.Equal(TradeState.Cancelled, SessionState(zone, a));

        zone.AddCommand(new PlayerCommand<InviteToTrade>(a, 2, new InviteToTrade(b)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1000);
        Assert.Equal(TradeChangeKind.Invited, Assert.Single(zone.Events<TradeUpdatedEvent>().ToArray()).Change);

        using (var write = zone.World.Write<ZoneTransfer>(b))
        {
            write.Value = new ZoneTransfer(
                new ZoneId(Guid.Parse("11111111-1111-1111-1111-111111111111")),
                DomainTestKit.Map,
                new TilePosition(2, 2),
                TransferState.Requested
            );
        }

        zone.RunPhase(SystemPhase.GlobalDomain, 1001);
        var closed = Assert.Single(zone.Events<TradeUpdatedEvent>().ToArray());
        Assert.Equal(TradeChangeKind.Closed, closed.Change);
        Assert.Equal(TradeState.Cancelled, SessionState(zone, a));
    }

    /// <summary>
    /// A same-tick confirmation naming an older offer version is refused once the other side offers.
    /// </summary>
    [Fact]
    public void A_same_tick_confirmation_of_an_older_offer_version_is_refused()
    {
        var zone = new DomainZone(DomainTestKit.Content());
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1), (InventoryTestKit.Plate, 1));
        var a = zone.AddPlayer(1, inventoryA);
        var b = zone.AddPlayer(2, inventoryB);

        zone.AddCommand(new PlayerCommand<InviteToTrade>(a, 1, new InviteToTrade(b)));
        zone.AddCommand(new PlayerCommand<AcceptTrade>(b, 1, new AcceptTrade(a)));
        zone.AddCommand(new PlayerCommand<OfferTrade>(a, 2, new OfferTrade(b, 0, 5)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        // The confirm is queued before the newer offer in the same tick, but the system applies offers
        // first. The confirmation names the version it saw (1), so it cannot confirm the new version (2).
        zone.AddCommand(new PlayerCommand<ConfirmTrade>(a, 3, new ConfirmTrade(b, 1)));
        zone.AddCommand(new PlayerCommand<OfferTrade>(b, 4, new OfferTrade(a, 1, 1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        Assert.Equal(CommandRejectionReason.InvalidState, SingleRejection(zone));
        Assert.True(zone.Trade.TryGetSession(zone.World.Entities.Key(a), out var view));
        Assert.Equal(2, view.Version);
        Assert.False(view.ConfirmedA);
        Assert.False(view.ConfirmedB);
        Assert.Equal(TradeState.Offering, view.State);
    }

    /// <summary>A confirmation naming the current offer version completes the trade.</summary>
    [Fact]
    public void A_confirmation_naming_the_current_offer_version_completes_the_trade()
    {
        var zone = new DomainZone(DomainTestKit.Content());
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1));
        var a = zone.AddPlayer(1, inventoryA);
        var b = zone.AddPlayer(2, inventoryB);

        zone.AddCommand(new PlayerCommand<InviteToTrade>(a, 1, new InviteToTrade(b)));
        zone.AddCommand(new PlayerCommand<AcceptTrade>(b, 1, new AcceptTrade(a)));
        zone.AddCommand(new PlayerCommand<OfferTrade>(a, 2, new OfferTrade(b, 0, 10)));
        zone.AddCommand(new PlayerCommand<OfferTrade>(b, 3, new OfferTrade(a, 0, 1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        Assert.True(zone.Trade.TryGetSession(zone.World.Entities.Key(a), out var offered));
        Assert.Equal(2, offered.Version);

        zone.AddCommand(new PlayerCommand<ConfirmTrade>(a, 4, new ConfirmTrade(b, offered.Version)));
        zone.AddCommand(new PlayerCommand<ConfirmTrade>(b, 5, new ConfirmTrade(a, offered.Version)));
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        Assert.Empty(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Single(zone.Events<TradeCommittedEvent>().ToArray());
        Assert.Equal(TradeState.Committed, SessionState(zone, a));
        Assert.Equal(1, zone.World.Read<InventoryState>(a).GetSlot(0).Amount);
        Assert.Equal(InventoryTestKit.Sword, zone.World.Read<InventoryState>(a).GetSlot(0).Item);
        Assert.Equal(10, zone.World.Read<InventoryState>(b).GetSlot(0).Amount);
    }

    /// <summary>A journal rejection is reported to the confirming client and moves nothing.</summary>
    [Fact]
    public void Journal_failure_is_reported_and_leaves_both_inventories_untouched()
    {
        var zone = new DomainZone(DomainTestKit.Content());
        zone.JournalPort.Accept = false;
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1));
        var a = zone.AddPlayer(1, inventoryA);
        var b = zone.AddPlayer(2, inventoryB);

        zone.AddCommand(new PlayerCommand<InviteToTrade>(a, 1, new InviteToTrade(b)));
        zone.AddCommand(new PlayerCommand<AcceptTrade>(b, 1, new AcceptTrade(a)));
        zone.AddCommand(new PlayerCommand<OfferTrade>(a, 2, new OfferTrade(b, 0, 10)));
        zone.AddCommand(new PlayerCommand<OfferTrade>(b, 3, new OfferTrade(a, 0, 1)));
        zone.AddCommand(new PlayerCommand<ConfirmTrade>(a, 4, new ConfirmTrade(b, -1)));
        zone.AddCommand(new PlayerCommand<ConfirmTrade>(b, 5, new ConfirmTrade(a, -1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Equal(CommandRejectionReason.InvalidState, SingleRejection(zone));
        Assert.Empty(zone.Events<TradeCommittedEvent>().ToArray());
        Assert.Equal(10, zone.World.Read<InventoryState>(a).GetSlot(0).Amount);
        Assert.Equal(InventoryTestKit.Sword, zone.World.Read<InventoryState>(b).GetSlot(0).Item);
        Assert.Equal(TradeState.Cancelled, SessionState(zone, a));
        Assert.True(zone.Trade.TryGetSession(zone.World.Entities.Key(a), out var session));
        Assert.Equal(TradeFailure.JournalRejected, session.Failure);
        Assert.Empty(zone.JournalPort.Entries);
    }

    /// <summary>A death cancels the session and releases the reservations before any commit.</summary>
    [Fact]
    public void Death_cancels_the_session_and_releases_reservations()
    {
        var zone = new DomainZone(DomainTestKit.Content());
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var a = zone.AddPlayer(1, inventoryA);
        var b = zone.AddPlayer(2);
        Reserve(zone, a, b, slot: 0, amount: 10, inventoryA);

        Assert.True(zone.Trade.IsSlotReserved(zone.World.Entities.Key(a), 0));

        using (var write = zone.World.Write<VitalPools>(a))
        {
            write.Value = write.Value with { Hp = 0 };
        }

        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.True(zone.Trade.TryGetSession(zone.World.Entities.Key(a), out var session));
        Assert.Equal(TradeState.Cancelled, session.State);
        Assert.Equal(TradeCancelReason.Death, session.CancelReason);
        Assert.False(zone.Trade.IsSlotReserved(zone.World.Entities.Key(a), 0));
        Assert.Equal(10, zone.World.Read<InventoryState>(a).GetSlot(0).Amount);
    }

    /// <summary>A participant already trading cannot open a second trade.</summary>
    [Fact]
    public void A_second_trade_invite_is_rejected()
    {
        var zone = new DomainZone(DomainTestKit.Content());
        var a = zone.AddPlayer(1);
        var b = zone.AddPlayer(2);
        var c = zone.AddPlayer(3);

        zone.AddCommand(new PlayerCommand<InviteToTrade>(a, 1, new InviteToTrade(b)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        Assert.Equal(TradeState.Inviting, SessionState(zone, a));

        zone.AddCommand(new PlayerCommand<InviteToTrade>(a, 2, new InviteToTrade(c)));
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        Assert.Equal(CommandRejectionReason.InvalidState, SingleRejection(zone));
        Assert.Equal(TradeState.Inviting, SessionState(zone, a));
        Assert.False(zone.Trade.TryGetSession(zone.World.Entities.Key(c), out _));
    }

    /// <summary>The ground-item system and the trade system share the inventory writer with a declared order.</summary>
    [Fact]
    public void The_plan_orders_the_shared_inventory_writer_before_the_trade_system()
    {
        var zone = new DomainZone(DomainTestKit.Content());

        var groundItems = IndexOf(zone, typeof(GroundItemSystem));
        var trade = IndexOf(zone, typeof(TradeSystem));

        Assert.True(groundItems < trade);
        Assert.Equal(SystemPhase.GlobalDomain, zone.Graph.Systems[groundItems].Phase);
        Assert.Equal(SystemPhase.GlobalDomain, zone.Graph.Systems[trade].Phase);
        Assert.Empty(zone.Graph.ReadWriteHazards);
    }

    /// <summary>A pickup skips a reserved empty slot and rejects the move instead of overwriting it.</summary>
    [Fact]
    public void A_pickup_cannot_use_a_reserved_empty_slot()
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        var boundary = new BuffersPhaseBoundary(world);
        var reservedSlot = InventoryState.Capacity - 1;
        var reservations = new FixedReservationQuery(reservedSlot);
        var graph = SystemGraph.Build(
            world.Components,
            [SystemDescriptor.FromInstance(new GroundItemSystem(reservations))],
            boundary
        );

        var inventory = InventoryTestKit.Full(InventoryTestKit.Plate, reservedSlot);
        var player = DomainTestKit.AddPlayer(world, 1, inventory);

        var tile = new TilePosition(1, 1);
        var ground = world.Create(DomainTestKit.Key(900));
        world.Add(ground, new Position(DomainTestKit.Map, tile.ToWorldCenter(), Direction.Down));
        world.Add(ground, new GroundItem(InventoryTestKit.Gold, 1, 0));

        boundary.Commands.Add(new PlayerCommand<PickUpItem>(player, 1, new PickUpItem(ground)));

        var context = new SystemContext(
            world,
            content,
            DomainTestKit.TickContext(1),
            new ZoneSpatialIndex(),
            new ZoneRandomStreams(CoreSystemTestKit.WorldSeed, CoreSystemTestKit.Zone),
            boundary.Commands,
            boundary.Events,
            boundary.Structural
        );

        graph.ExecutePhase(SystemPhase.GlobalDomain, in context);

        var rejections = boundary.Events.Read<CommandRejectedEvent>().ToArray();
        Assert.Single(rejections);
        Assert.Equal(CommandRejectionReason.InventoryFull, rejections[0].Reason);
        Assert.True(world.Entities.IsAlive(ground));
        Assert.Equal(inventory, world.Read<InventoryState>(player));
    }

    /// <summary>No event sink leaves trade facts pending for a later tick that has one.</summary>
    [Fact]
    public void Pending_changes_survive_a_tick_with_no_event_sink_and_drain_later()
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        var (registry, journal) = DomainTestKit.NewTradeRegistry();
        var system = new TradeSystem(registry);
        var a = DomainTestKit.AddPlayer(world, 1);
        var b = DomainTestKit.AddPlayer(world, 2);
        var spatial = new ZoneSpatialIndex();
        var random = new ZoneRandomStreams(CoreSystemTestKit.WorldSeed, CoreSystemTestKit.Zone);
        ISystem[] systems = [new GroundItemSystem(registry), new NpcSpawnSystem(), system];
        var descriptors = systems.Select(SystemDescriptor.FromInstance).ToArray();

        // A context without an event sink must not drain the registry into nothing.
        var sinkless = SystemGraph.Build(world.Components, descriptors);
        var commands = new CommandBuffer();
        commands.Add(new PlayerCommand<InviteToTrade>(a, 1, new InviteToTrade(b)));
        var sinklessContext = new SystemContext(
            world,
            content,
            DomainTestKit.TickContext(1),
            spatial,
            random,
            commands,
            events: null,
            structural: null
        );
        sinkless.ExecutePhase(SystemPhase.GlobalDomain, in sinklessContext);

        Assert.Equal(1, registry.PendingChangeCount);
        var pending = registry.PendingChanges[0];
        Assert.Equal(TradeChangeKind.Invited, pending.Kind);
        Assert.Equal(1, pending.Tick.Value);
        Assert.Empty(journal.Entries);

        // The next tick with a real event buffer drains the retained fact at its recorded tick.
        var boundary = new BuffersPhaseBoundary(world);
        var withEvents = SystemGraph.Build(world.Components, descriptors, boundary);
        var drainContext = new SystemContext(
            world,
            content,
            DomainTestKit.TickContext(2),
            spatial,
            random,
            boundary.Commands,
            boundary.Events,
            boundary.Structural
        );
        withEvents.ExecutePhase(SystemPhase.GlobalDomain, in drainContext);

        var emitted = Assert.Single(boundary.Events.Read<TradeUpdatedEvent>().ToArray());
        Assert.Equal(TradeChangeKind.Invited, emitted.Change);
        Assert.Equal(1, emitted.Tick.Value);
        Assert.Equal(0, registry.PendingChangeCount);
    }

    /// <summary>Reserves one slot of the actor's inventory through a real session.</summary>
    private static void Reserve(
        DomainZone zone,
        EntityHandle actor,
        EntityHandle partner,
        int slot,
        int amount,
        in InventoryState inventory
    )
    {
        var actorKey = zone.World.Entities.Key(actor);
        var partnerKey = zone.World.Entities.Key(partner);

        Assert.True(zone.Trade.TryInvite(DomainTestKit.At(0), actorKey, actor, partnerKey, partner, out _));
        Assert.True(zone.Trade.TryAccept(DomainTestKit.At(0), partnerKey, actorKey, out _));
        Assert.True(
            zone.Trade.TryOffer(DomainTestKit.At(0), actorKey, partnerKey, inventory, slot, amount, out var failure)
        );
        Assert.Equal(TradeFailure.None, failure);
    }

    /// <summary>Reserves one more slot on the session the actor already has.</summary>
    private static void ReserveSlot(DomainZone zone, EntityHandle actor, EntityHandle partner, int slot, int amount)
    {
        var actorKey = zone.World.Entities.Key(actor);
        var partnerKey = zone.World.Entities.Key(partner);
        var inventory = zone.World.Read<InventoryState>(actor);

        Assert.True(
            zone.Trade.TryOffer(DomainTestKit.At(0), actorKey, partnerKey, inventory, slot, amount, out var failure)
        );
        Assert.Equal(TradeFailure.None, failure);
    }

    /// <summary>Reads the state of the session the handle participates in.</summary>
    private static TradeState SessionState(DomainZone zone, EntityHandle handle)
    {
        Assert.True(zone.Trade.TryGetSession(zone.World.Entities.Key(handle), out var session));
        return session.State;
    }

    /// <summary>Reads the single rejection the last phase emitted.</summary>
    private static CommandRejectionReason SingleRejection(DomainZone zone)
    {
        var rejections = zone.Events<CommandRejectedEvent>().ToArray();
        Assert.Single(rejections);
        return rejections[0].Reason;
    }

    /// <summary>Finds a system type in the flat plan order.</summary>
    private static int IndexOf(DomainZone zone, Type type)
    {
        for (var index = 0; index < zone.Graph.Systems.Count; index++)
        {
            if (zone.Graph.Systems[index].SystemType == type)
            {
                return index;
            }
        }

        throw new InvalidOperationException($"The system {type.Name} is not part of the plan.");
    }
}
