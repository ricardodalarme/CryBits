using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Contracts.Components;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Hashing;
using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Areas;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Server.Combat;
using CryBits.Gameplay.Server.Death;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Server.Equipment;
using CryBits.Gameplay.Server.GroundItems;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Progression;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Server.Saving;
using CryBits.Gameplay.Server.Spawning;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.History;
using CryBits.Persistence.Models;
using CryBits.Server.Accounts;
using CryBits.Server.Saving;
using CryBits.Server.Sessions;
using CryBits.Server.Setup;
using CryBits.Server.Tests.Replication;
using CryBits.Server.Tests.Setup;
using CryBits.Server.Ticking;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Game;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Collections.Immutable;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Covers the production gameplay layout: the full component registry, the validated W4 system graph, a real
/// zone that admits a player and simulates movement, combat, and regeneration, and a session that becomes
/// active through the composed host.
/// </summary>
public sealed class ProductionZoneLayoutTests
{
    private static TickEventAccumulator Captured()
    {
        var batch = new TickEventAccumulator();
        new CryBits.Server.Replication.ModuleEventDispatcher(CryBits.Gameplay.Server.Registration.RpgServer.CreateDefaultGame())
            .RegisterCaptures(batch);
        return batch;
    }

    private static readonly EntityKey MoverKey = new(Guid.Parse("a1000000-0000-4000-8000-000000000001"));
    private static readonly EntityKey AttackerKey = new(Guid.Parse("a1000000-0000-4000-8000-000000000002"));
    private static readonly EntityKey VictimKey = new(Guid.Parse("a1000000-0000-4000-8000-000000000003"));

    /// <summary>Every published component id is registered and the declared graph validates.</summary>
    [Fact]
    public void The_layout_registers_every_component_and_builds_a_validated_graph()
    {
        ProductionServerZoneLayout layout = NewLayout();
        ZoneDefinition definition = Assert.Single(layout.Zones);

        ZoneState zone = definition.Factory!(ReplicationTestKit.NewContent());

        ushort[] registered = [.. zone.World.Components.All.Select(column => column.Id)];
        Assert.Equal(PublishedComponentIds().Order(), registered.Order());

        ZoneTickPlan plan = ZoneTickPlan.Create(zone, definition.ScheduledSystems);
        Type[] scheduled = [.. plan.Graph.Systems.Select(system => system.SystemType)];

        Assert.Contains(typeof(MovementSystem), scheduled);
        Assert.Contains(typeof(CombatSystem), scheduled);
        Assert.Contains(typeof(VitalsRegenSystem), scheduled);
        Assert.Contains(typeof(ChatSystem), scheduled);
        Assert.Contains(typeof(GroundItemSystem), scheduled);
        Assert.Contains(typeof(NpcSpawnSystem), scheduled);
        Assert.Contains(typeof(NpcRespawnSystem), scheduled);
        Assert.Contains(typeof(LevelingSystem), scheduled);
        Assert.Contains(typeof(DeathSystem), scheduled);
        Assert.Contains(typeof(PartySystem), scheduled);
        Assert.Contains(typeof(TradeSystem), scheduled);
        Assert.Contains(typeof(CharacterSaveSystem), scheduled);
        Assert.Contains(typeof(CryBits.Gameplay.Server.Summons.SummonSystem), scheduled);

        // The shared writers are ordered, not left to the phase plan's incidental order.
        Assert.True(IndexOf(plan, typeof(MovementSystem)) < IndexOf(plan, typeof(CombatSystem)));
        Assert.True(IndexOf(plan, typeof(CombatSystem)) < IndexOf(plan, typeof(VitalsRegenSystem)));
        Assert.True(IndexOf(plan, typeof(ChatSystem)) > IndexOf(plan, typeof(EquipmentSystem)));
        Assert.True(IndexOf(plan, typeof(LevelingSystem)) < IndexOf(plan, typeof(DeathSystem)));
        Assert.True(IndexOf(plan, typeof(PartySystem)) > IndexOf(plan, typeof(GroundItemSystem)));
        Assert.True(IndexOf(plan, typeof(TradeSystem)) > IndexOf(plan, typeof(NpcSpawnSystem)));
        Assert.True(IndexOf(plan, typeof(AreaSystem)) < IndexOf(plan, typeof(EffectSystem)));

        Assert.All(
            plan.Graph.Systems,
            system => Assert.Equal(1, system.Cadence));

        Assert.Empty(plan.Graph.ReadWriteHazards);
    }

    /// <summary>A real zone admits a player and the composed host brings its session to Active.</summary>
    [Fact]
    public async Task A_real_zone_admits_a_player_and_a_session_becomes_active()
    {
        ProductionServerZoneLayout layout = NewLayout();
        using var harness = new RuntimeHarness(layout: layout);

        // The first tick creates the zone from the layout's factory and marks its baseline.
        harness.Tick();

        ZoneState zone = harness.LiveZone;
        Assert.Equal(TestData.Zone, zone.Id);

        EntityHandle player = harness.SpawnPlayer(10, 10);
        JoinedSession session = await harness.JoinAsync();

        TickResult result = harness.Tick();

        Assert.Equal(1, result.ZonesTicked);
        Assert.Equal(0, result.ZonesFaulted);
        Assert.True(harness.World.CanEnter(TestData.Zone));
        Assert.Equal(SessionState.Active, session.Actor.State);
        Assert.Equal(1, harness.Host.ObserverCount);
        Assert.True(zone.World.Entities.IsAlive(player));
        Assert.Single(session.Snapshots);
    }

    /// <summary>The production graph simulates movement, combat damage, and vital regeneration.</summary>
    [Fact]
    public void The_production_graph_ticks_movement_combat_and_regeneration()
    {
        var sink = new RecordingSnapshotSink();
        var layout = new ProductionServerZoneLayout([TestData.Zone], sink);
        ContentSnapshot content = WalkableContent();
        ZoneState zone = layout.Zones[0].Factory!(content);
        ZoneTickPlan plan = ZoneTickPlan.Create(
            zone,
            layout.Zones[0].ScheduledSystems,
            Captured());

        EntityHandle mover = AddPlayer(zone, content, 10, 10, MoverKey, hp: 40);
        EntityHandle attacker = AddPlayer(zone, content, 20, 20, AttackerKey);
        EntityHandle victim = AddPlayer(zone, content, 21, 20, VictimKey);

        // Held for enough ticks for the 64-unit step to cross a 1024-unit tile.
        plan.Boundary.Commands.Add(new MoveCommand(mover, 1, (byte)1, MovementMode.Walk));

        var clock = new TestClock(content);
        clock.Run(plan, zone, 1);

        Assert.True(zone.World.Read<MovementState>(mover).Moving);
        Assert.Equal(new TilePosition(10, 10), zone.World.Read<Position>(mover).Tile);

        for (uint sequence = 2; sequence <= 21; sequence++)
        {
            plan.Boundary.Commands.Add(new MoveCommand(mover, sequence, (byte)1, MovementMode.Walk));
            clock.Run(plan, zone, 1);
        }

        Assert.Equal(new TilePosition(11, 10), zone.World.Read<Position>(mover).Tile);

        // The attack lands in one tick; both players are adjacent, so the range check accepts it.
        int before = zone.World.Read<VitalPools>(victim).Hp;
        plan.Boundary.Commands.Add(new PlayerCommand<Attack>(attacker, 2, new Attack(victim)));
        var damage = new List<int>();
        clock.Run(plan, zone, 1, plan.EventBatch!, damage);

        int after = zone.World.Read<VitalPools>(victim).Hp;

        Assert.True(after < before);
        Assert.Equal(before - after, Assert.Single(damage));

        // Regeneration is due on tick 30 (the default interval), so the wounded mover heals.
        int wounded = zone.World.Read<VitalPools>(mover).Hp;
        clock.Run(plan, zone, 40);

        Assert.True(zone.World.Read<VitalPools>(mover).Hp > wounded);

        // The persistence phase extracted at least one character snapshot for the durable path.
        Assert.True(sink.Accepted > 0);
    }

    /// <summary>The composed graph binds the production layout, not the empty one.</summary>
    [Fact]
    public async Task Composition_binds_the_production_layout()
    {
        await using var provider = ServerCompositionTests.BuildProvider();

        var layout = Assert.IsType<ProductionServerZoneLayout>(provider.GetRequiredService<IZoneLayout>());

        Assert.Single(layout.Zones);
        Assert.False(layout.Zones[0].Zone.IsEmpty);
        Assert.NotNull(layout.Zones[0].Factory);
        Assert.NotEmpty(layout.Zones[0].ScheduledSystems);
    }

    /// <summary>Two zones share one party registry and get distinct trade identities and seeds.</summary>
    [Fact]
    public void A_multi_zone_layout_shares_parties_and_separates_trade_identities()
    {
        var second = new ZoneId(Guid.Parse("9f1c2a4e-0000-4000-8000-aaaaaaaaaaaa"));
        var layout = new ProductionServerZoneLayout(
            [second, TestData.Zone],
            new RecordingSnapshotSink(),
            worldSeed: 42);

        Assert.Equal(2, layout.Zones.Count);
        Assert.Equal(2, layout.ValidatedZoneCount);
        Assert.Equal(2, layout.Trades.Count);

        // One registry per zone, each bound to its own zone; two registries never share state.
        Assert.NotSame(layout.Trades[0], layout.Trades[1]);
        Assert.Equal(layout.Zones[0].Zone, layout.Trades[0].Zone);
        Assert.Equal(layout.Zones[1].Zone, layout.Trades[1].Zone);

        // The identity seed is a function of the zone and the world seed, so journal identities cannot
        // collide just because both zones started at the default seed.
        ulong firstSeed = ProductionServerZoneLayout.TradeIdentitySeed(layout.Zones[0].Zone, layout.WorldSeed);
        ulong secondSeed = ProductionServerZoneLayout.TradeIdentitySeed(layout.Zones[1].Zone, layout.WorldSeed);

        Assert.NotEqual(0UL, firstSeed);
        Assert.NotEqual(0UL, secondSeed);
        Assert.NotEqual(firstSeed, secondSeed);
        Assert.NotEqual(
            firstSeed,
            ProductionServerZoneLayout.TradeIdentitySeed(layout.Zones[0].Zone, layout.WorldSeed + 1));

        // The registries must actually mint those identities, not merely be constructed with the seeds: the
        // first trade of each registry takes its zone's derived seed.
        var tick = new Tick(1);
        var firstParticipant = new EntityKey(Guid.Parse("7a000000-0000-4000-8000-000000000001"));
        var firstCounterpart = new EntityKey(Guid.Parse("7a000000-0000-4000-8000-000000000002"));
        var secondParticipant = new EntityKey(Guid.Parse("7a000000-0000-4000-8000-000000000003"));
        var secondCounterpart = new EntityKey(Guid.Parse("7a000000-0000-4000-8000-000000000004"));

        Assert.True(
            layout.Trades[0].TryInvite(
                tick,
                firstParticipant,
                new EntityHandle(1, 1),
                firstCounterpart,
                new EntityHandle(2, 1),
                out var firstFailure),
            firstFailure.ToString());

        Assert.True(
            layout.Trades[1].TryInvite(
                tick,
                secondParticipant,
                new EntityHandle(1, 1),
                secondCounterpart,
                new EntityHandle(2, 1),
                out var secondFailure),
            secondFailure.ToString());

        Assert.True(layout.Trades[0].TryGetSession(firstParticipant, out TradeSessionView firstTrade));
        Assert.True(layout.Trades[1].TryGetSession(secondParticipant, out TradeSessionView secondTrade));

        Assert.Equal(firstSeed, firstTrade.Id.Value);
        Assert.Equal(secondSeed, secondTrade.Id.Value);
        Assert.NotEqual(firstTrade.Id, secondTrade.Id);

        // Party membership is world-scoped: both zones' party systems drive the one shared registry.
        foreach (ZoneDefinition definition in layout.Zones)
        {
            var party = Assert.IsType<PartySystem>(
                definition.ScheduledSystems.Single(system => system.SystemType == typeof(PartySystem)).Instance);

            Assert.Same(layout.Parties, party.Registry);
        }

        // The tick registry orders the zones by identity, never by declaration order.
        var plans = layout.Zones
            .Select(definition => ZoneTickPlan.Create(definition.Factory!(ReplicationTestKit.NewContent()), definition.ScheduledSystems))
            .ToList();
        var registry = new ZoneTickRegistry(plans);

        ZoneId[] expected = [.. new[] { TestData.Zone, second }.OrderBy(zone => zone)];

        Assert.Equal(expected, registry.Zones.Select(plan => plan.Zone.Id));
    }

    /// <summary>A rebuild replaces the zone's systems and trade registry, leaving other zones alone.</summary>
    [Fact]
    public void Rebuild_replaces_the_systems_and_trade_registry()
    {
        var second = new ZoneId(Guid.Parse("9f1c2a4e-0000-4000-8000-eeeeeeeeeeee"));
        var layout = new ProductionServerZoneLayout(
            [TestData.Zone, second],
            new RecordingSnapshotSink(),
            worldSeed: 42);

        ZoneDefinition original = layout.Zones[0];
        TradeRegistry originalTrades = layout.Trades[0];
        TradeSystem originalTradeSystem = Assert.IsType<TradeSystem>(
            original.ScheduledSystems.Single(system => system.SystemType == typeof(TradeSystem)).Instance);
        TradeRegistry secondTrades = layout.Trades[1];

        ZoneDefinition rebuilt = layout.Rebuild(original, 1);

        Assert.Equal(TestData.Zone, rebuilt.Zone);
        Assert.Equal(layout.WorldSeed, rebuilt.WorldSeed);
        Assert.Equal(rebuilt, layout.Zones[0]);
        Assert.NotSame(original.ScheduledSystems, rebuilt.ScheduledSystems);
        Assert.NotSame(originalTrades, layout.Trades[0]);

        TradeSystem rebuiltTradeSystem = Assert.IsType<TradeSystem>(
            rebuilt.ScheduledSystems.Single(system => system.SystemType == typeof(TradeSystem)).Instance);
        Assert.NotSame(originalTradeSystem, rebuiltTradeSystem);

        // The other zone's registry is untouched.
        Assert.Same(secondTrades, layout.Trades[1]);

        // The rebuilt registry starts from the restart's derived seed, not the original one.
        var tick = new Tick(1);
        var first = new EntityKey(Guid.Parse("7b000000-0000-4000-8000-000000000001"));
        var counterpart = new EntityKey(Guid.Parse("7b000000-0000-4000-8000-000000000002"));
        Assert.True(
            layout.Trades[0].TryInvite(tick, first, new EntityHandle(1, 1), counterpart, new EntityHandle(2, 1), out var failure),
            failure.ToString());
        Assert.True(layout.Trades[0].TryGetSession(first, out TradeSessionView session));
        Assert.Equal(
            ProductionServerZoneLayout.TradeIdentitySeed(TestData.Zone, layout.WorldSeed + (1UL << 32)),
            session.Id.Value);
    }

    /// <summary>A rebuild of a zone the layout does not declare leaves the layout unchanged.</summary>
    [Fact]
    public void Rebuild_of_an_unknown_zone_is_refused_without_mutating_the_layout()
    {
        var layout = new ProductionServerZoneLayout([TestData.Zone], new RecordingSnapshotSink());
        ZoneDefinition original = layout.Zones[0];
        TradeRegistry trades = layout.Trades[0];
        ZoneDefinition unknown = ZoneDefinition.Create(
            new ZoneId(Guid.CreateVersion7()),
            1,
            systems: null,
            _ => ReplicationTestKit.NewZone(ReplicationTestKit.NewContent()));

        _ = Assert.Throws<ArgumentException>(() => layout.Rebuild(unknown, 1));

        Assert.Equal(original, layout.Zones[0]);
        Assert.Same(trades, layout.Trades[0]);
    }

    /// <summary>A zone the layout does not declare is refused by the entry gate.</summary>
    [Fact]
    public void An_undeclared_zone_is_refused()
    {
        using var harness = new RuntimeHarness(layout: NewLayout());
        harness.Tick();

        var declared = new ZoneId(Guid.Parse("9f1c2a4e-0000-4000-8000-bbbbbbbbbbbb"));

        Assert.True(harness.World.CanEnter(TestData.Zone));
        Assert.False(harness.World.CanEnter(declared));
        Assert.False(harness.World.IsZoneReady(declared));
    }

    /// <summary>A layout with a trade journal refuses to silently lose item custody.</summary>
    [Fact]
    public void A_layout_with_a_trade_journal_requires_an_explicit_item_custody_port()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => new ProductionServerZoneLayout(
            [TestData.Zone],
            new RecordingSnapshotSink(),
            tradeJournal: new BoundedTradeJournal()));

        Assert.Contains("custody", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A layout with no custody port warns loudly instead of silently skipping durable drops.</summary>
    [Fact]
    public void A_layout_without_an_item_custody_port_logs_a_warning()
    {
        var loggerFactory = new ListLoggerFactory();

        _ = new ProductionServerZoneLayout(
            [TestData.Zone],
            new RecordingSnapshotSink(),
            loggerFactory: loggerFactory);

        Assert.Contains(
            loggerFactory.Messages,
            message => message.Contains("item custody", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The explicit custody port reaches the ground-item system.</summary>
    [Fact]
    public void An_explicit_item_custody_port_is_wired_into_the_ground_item_system()
    {
        var custody = new RecordingCustody();
        var layout = new ProductionServerZoneLayout(
            [TestData.Zone],
            new RecordingSnapshotSink(),
            itemCustody: custody);
        ContentSnapshot content = ReplicationTestKit.NewContent();
        ZoneState zone = layout.Zones[0].Factory!(content);
        var ground = Assert.IsType<GroundItemSystem>(
            layout.Zones[0].ScheduledSystems.Single(system => system.SystemType == typeof(GroundItemSystem)).Instance);
        EntityHandle player = AddPlayer(zone, content, 5, 5, MoverKey);
        using (var write = zone.World.Write<InventoryState>(player))
        {
            write.Value = InventoryState.Empty.WithSlot(
                0,
                new ItemStack(ReplicationTestKit.ItemId, 2));
        }

        var boundary = new BuffersPhaseBoundary(zone.World);
        boundary.Commands.Add(new PlayerCommand<DropItem>(player, 1, new DropItem(0, 1)));
        zone.BeginTick(new Tick(1), content);
        var context = new SystemContext(
            zone.World,
            content,
            new TickContext(new Tick(1), new TickRate(30), content.Revision, zone.WorldSeed),
            zone.Spatial,
            zone.Random,
            boundary.Commands,
            boundary.Events,
            boundary.Structural);
        ground.Execute(in context);
        boundary.Commands.Clear();
        boundary.Events.EndPhase();
        zone.EndTick();

        var drop = Assert.Single(custody.Drops);
        Assert.Equal(ReplicationTestKit.ItemId, drop.Item);
    }

    /// <summary>The composed chat system gates the party and trade audiences on the real aggregates.</summary>
    [Fact]
    public void The_composed_chat_system_routes_party_and_trade_audiences()
    {
        var layout = new ProductionServerZoneLayout([TestData.Zone], new RecordingSnapshotSink());
        ContentSnapshot content = ReplicationTestKit.NewContent();
        ZoneState zone = layout.Zones[0].Factory!(content);
        var chat = Assert.IsType<ChatSystem>(
            layout.Zones[0].ScheduledSystems.Single(system => system.SystemType == typeof(ChatSystem)).Instance);

        EntityHandle leader = AddPlayer(zone, content, 10, 10, MoverKey);
        EntityHandle member = AddPlayer(zone, content, 11, 10, AttackerKey);
        EntityHandle outsider = AddPlayer(zone, content, 12, 10, VictimKey);

        EntityKey leaderKey = zone.World.Entities.Key(leader);
        EntityKey memberKey = zone.World.Entities.Key(member);
        EntityKey outsiderKey = zone.World.Entities.Key(outsider);

        var tick = new Tick(1);
        Assert.True(layout.Parties.TryInvite(tick, leaderKey, memberKey, out var inviteFailure), inviteFailure.ToString());
        Assert.True(layout.Parties.TryAccept(tick, leaderKey, memberKey, out var acceptFailure), acceptFailure.ToString());
        Assert.True(layout.Trades[0].TryInvite(tick, leaderKey, leader, memberKey, member, out var tradeFailure), tradeFailure.ToString());

        // A party line is one fact for each member; a trade line one for each of the two.
        Assert.Equal(2, ExecuteChat(zone, content, chat, new PlayerCommand<SendChat>(leader, 1, new SendChat(CryBits.Gameplay.Shared.Chat.ChatChannel.Party, CryBits.Core.Collections.FixedString256.From("party up").ToString(), string.Empty))).Length);

        Assert.Equal(2, ExecuteChat(zone, content, chat, new PlayerCommand<SendChat>(leader, 2, new SendChat(CryBits.Gameplay.Shared.Chat.ChatChannel.Trade, CryBits.Core.Collections.FixedString256.From("deal?").ToString(), string.Empty))).Length);

        // An outsider addresses neither audience: the command is rejected, not emitted.
        Assert.Empty(ExecuteChat(zone, content, chat, new PlayerCommand<SendChat>(outsider, 3, new SendChat(CryBits.Gameplay.Shared.Chat.ChatChannel.Party, CryBits.Core.Collections.FixedString256.From("let me in").ToString(), string.Empty))));

        Assert.True(outsiderKey.IsEmpty == false);
    }

    /// <summary>Every zone declaration is validated at construction, not only the first.</summary>
    [Fact]
    public void Every_zone_definition_is_validated()
    {
        var second = new ZoneId(Guid.Parse("9f1c2a4e-0000-4000-8000-cccccccccccc"));
        var third = new ZoneId(Guid.Parse("9f1c2a4e-0000-4000-8000-dddddddddddd"));

        // A later declaration that repeats an earlier zone fails construction: validation does not stop after
        // the first, valid entry.
        var duplicate = Assert.Throws<ArgumentException>(() => new ProductionServerZoneLayout(
            [TestData.Zone, second, TestData.Zone],
            new RecordingSnapshotSink()));

        Assert.Contains("declared more than once", duplicate.Message, StringComparison.Ordinal);
        Assert.Contains(TestData.Zone.ToString(), duplicate.Message, StringComparison.Ordinal);

        // An empty identity in a later position is refused for the same reason, not only when it is first.
        var empty = Assert.Throws<ArgumentException>(() => new ProductionServerZoneLayout(
            [TestData.Zone, second, ZoneId.Empty],
            new RecordingSnapshotSink()));

        Assert.Contains("name a zone identity", empty.Message, StringComparison.Ordinal);

        // The valid multi-zone case reports that every definition passed construction validation.
        var layout = new ProductionServerZoneLayout(
            [TestData.Zone, second, third],
            new RecordingSnapshotSink());

        Assert.Equal(3, layout.Zones.Count);
        Assert.Equal(layout.Zones.Count, layout.ValidatedZoneCount);
    }

    /// <summary>A released character is marked offline in the world-scoped party registry.</summary>
    [Fact]
    public async Task A_released_character_leaves_the_party_registry_online()
    {
        ProductionServerZoneLayout layout = NewLayout();
        var presence = new PartySessionPresence(layout.Parties);
        using var harness = new RuntimeHarness(layout: layout, presence: presence);

        harness.Tick();

        _ = harness.SpawnPlayer(10, 10, MoverKey, "Leader");
        _ = harness.SpawnPlayer(11, 10, AttackerKey, "Member");

        var tick = new Tick(1);
        Assert.True(layout.Parties.TryInvite(tick, MoverKey, AttackerKey, out var inviteFailure), inviteFailure.ToString());
        Assert.True(layout.Parties.TryAccept(tick, MoverKey, AttackerKey, out var acceptFailure), acceptFailure.ToString());

        JoinedSession leaderSession = await harness.JoinAsync(key: MoverKey);
        _ = await harness.JoinAsync(key: AttackerKey);
        harness.Tick();

        Assert.Equal(1, layout.Parties.ActivePartyCount);

        // While the leader is connected, the grace timer never dissolves the party.
        Assert.Equal(
            0,
            layout.Parties.Advance(new Tick(harness.CurrentTick.Value + PartyRules.DefaultLeaderOfflineGraceTicks)));
        Assert.Equal(1, layout.Parties.ActivePartyCount);

        // The leader disconnects: the release path reports it, so the grace timer starts and the party is
        // dissolved once it expires. Without the presence seam the registry keeps the member online forever.
        await leaderSession.Actor.DrainAsync(SessionCloseReason.ClientRequest, TestContext.Current.CancellationToken);
        harness.Sessions.Live.Remove(leaderSession.Actor);
        harness.Tick();

        Assert.Equal(
            1,
            layout.Parties.Advance(new Tick(harness.CurrentTick.Value + PartyRules.DefaultLeaderOfflineGraceTicks)));
        Assert.Equal(0, layout.Parties.ActivePartyCount);
    }

    /// <summary>
    /// A production zone that faults during its persistence phase is discarded and rebuilt with fresh
    /// systems and trades, and the change the failed tick applied is gone (ADR-069).
    /// </summary>
    [Fact]
    public void A_production_zone_faults_during_persistence_and_restarts_without_the_half_applied_change()
    {
        var sink = new ThrowingSnapshotSink();
        var layout = new ProductionServerZoneLayout([TestData.Zone], sink);
        using var harness = new RuntimeHarness(layout: layout);

        // The first tick creates the production zone; the sink only fails once a character exists.
        harness.Tick();
        sink.Armed = true;

        EntityHandle player = harness.SpawnPlayer(10, 10, MoverKey);
        ZoneState broken = harness.LiveZone;
        TradeRegistry tradesBefore = layout.Trades[0];
        MovementState before = broken.World.Read<MovementState>(player);
        harness.Host.Directory.Zones[0].Boundary.Commands.Add(new MoveCommand(player, 1, 16, MovementMode.Walk));

        TickResult result = harness.Tick();

        Assert.Equal(1, result.ZonesFaulted);
        Assert.NotSame(broken, harness.LiveZone);
        Assert.NotSame(tradesBefore, layout.Trades[0]);

        // The movement the failed tick applied stayed in the discarded world, never in the rebuilt one.
        Assert.NotEqual(before, broken.World.Read<MovementState>(player));
        Assert.Equal(0, harness.LiveZone.World.Entities.AliveCount);
    }

    /// <summary>
    /// Money and its change: both sides offer the same item in a real trade, and undoing it restores both
    /// balances.
    /// </summary>
    [Fact]
    public async Task Undoing_a_live_trade_of_the_same_item_both_ways_restores_both_balances()
    {
        var folder = Directory.CreateTempSubdirectory("crybits-undo-").FullName;
        try
        {
            var options = new ServerOptions
            {
                ConnectionString = $"Data Source={Path.Combine(folder, "server.db")};Pooling=False",
                Persistence = new ServerPersistenceOptions { Provider = ServerPersistenceProvider.Sqlite },
                Backup = new ServerBackupOptions { Enabled = false },
            };
            await PersistenceBootstrapper.ApplyMigrationsAsync(options, TestContext.Current.CancellationToken);

            var item = ReplicationTestKit.ItemId;
            var journal = new ServerItemHistoryJournal();
            var layout = new ProductionServerZoneLayout([TestData.Zone], new RecordingSnapshotSink(), itemHistory: journal);
            ContentSnapshot content = WalkableContent();
            ZoneState zone = layout.Zones[0].Factory!(content);
            ZoneTickPlan plan = ZoneTickPlan.Create(zone, layout.Zones[0].ScheduledSystems, Captured());
            EntityHandle a = AddPlayer(zone, content, 20, 20, AttackerKey);
            EntityHandle b = AddPlayer(zone, content, 21, 20, VictimKey);
            SetInventory(zone, a, item, 8);
            SetInventory(zone, b, item, 8);

            var clock = new TestClock(content);
            plan.Boundary.Commands.Add(new PlayerCommand<InviteToTrade>(a, 1, new InviteToTrade(b)));
            clock.Run(plan, zone, 1);
            plan.Boundary.Commands.Add(new PlayerCommand<OfferTrade>(a, 2, new OfferTrade(b, 0, 3)));
            plan.Boundary.Commands.Add(new PlayerCommand<OfferTrade>(b, 3, new OfferTrade(a, 0, 1)));
            clock.Run(plan, zone, 1);
            plan.Boundary.Commands.Add(new PlayerCommand<ConfirmTrade>(a, 4, new ConfirmTrade(b, -1)));
            plan.Boundary.Commands.Add(new PlayerCommand<ConfirmTrade>(b, 5, new ConfirmTrade(a, -1)));
            clock.Run(plan, zone, 1);
            Assert.Equal(6, ItemHistoryFacts.Total(zone.World.Read<InventoryState>(a), item));
            Assert.Equal(10, ItemHistoryFacts.Total(zone.World.Read<InventoryState>(b), item));

            await using (var store = EfPersistenceStore.CreateSqlite(options.ConnectionString))
            {
                await CreateCharacterAsync(store, AttackerKey.Value, "Aria", item, 6);
                await CreateCharacterAsync(store, VictimKey.Value, "Bruna", item, 10);
            }

            var writer = new ItemHistoryWriter(journal, EfPersistenceStoreFactory.FromOptions(options));
            await writer.DrainOnceAsync(TestContext.Current.CancellationToken);
            long reference;
            await using (var store = EfPersistenceStore.CreateSqlite(options.ConnectionString))
            {
                var rows = await store.History.ListAllAsync(null, null, TestContext.Current.CancellationToken);
                reference = rows.Value.First(row => row.Reason == ItemHistoryReason.Trade).Reference;
            }

            var service = new HistoryService();
            var undone = await service.UndoTradeAsync(
                options.ConnectionString, PersistenceProvider.Sqlite, reference, apply: true, "reviewer", TestContext.Current.CancellationToken);
            Assert.True(undone.IsSuccess, undone.IsFailure ? undone.Error.Message : null);

            // Both still hold enough to move again, so only the recorded repair can stop a second run.
            var again = await service.UndoTradeAsync(
                options.ConnectionString, PersistenceProvider.Sqlite, reference, apply: true, "reviewer", TestContext.Current.CancellationToken);
            Assert.Equal(HistoryErrors.Conflict, again.Error.Code);

            await using (var store = EfPersistenceStore.CreateSqlite(options.ConnectionString))
            {
                foreach (var id in new[] { AttackerKey.Value, VictimKey.Value })
                {
                    var record = (await store.Characters.GetAsync(id, TestContext.Current.CancellationToken)).Value;
                    Assert.Equal(8, record.State.Inventory.Sum(slot => slot.Amount));
                }
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void SetInventory(ZoneState zone, EntityHandle handle, ContentId<ItemDefinition> item, int amount)
    {
        using var write = zone.World.Write<InventoryState>(handle);
        write.Value = InventoryState.Empty.WithSlot(0, new ItemStack(item, amount));
    }

    private static async Task CreateCharacterAsync(
        EfPersistenceStore store,
        Guid id,
        string name,
        ContentId<ItemDefinition> item,
        int amount)
    {
        var accountId = Guid.NewGuid();
        var account = TestData.Account(name.ToLowerInvariant(), id: accountId);
        Assert.True((await store.Accounts.CreateAsync(account, TestContext.Current.CancellationToken)).IsSuccess);
        var character = TestData.Character(name, accountId, id);
        character = character.WithState(
            character.State with { Inventory = [new InventorySlotState(0, item, amount)] },
            character.ContentRevision,
            character.UpdatedAt,
            character.LastSeenAt);
        var created = await store.Characters.CreateAsync(character, TestContext.Current.CancellationToken);
        Assert.True(created.IsSuccess, created.IsFailure ? created.Error.Message : null);
    }

    /// <summary>An unequipped content-defined slot is saved empty, so the item exists only once.</summary>
    [Fact]
    public void Unequipping_a_content_defined_slot_removes_it_from_the_saved_character()
    {
        var slotId = new ContentId<EquipmentSlotDefinition>(Guid.Parse("90000000-0000-4000-8000-000000000001"));
        var categoryId = new ContentId<ItemCategoryDefinition>(Guid.Parse("90000000-0000-4000-8000-000000000002"));
        var ring = new ContentId<ItemDefinition>(Guid.Parse("90000000-0000-4000-8000-000000000003"));
        ContentSnapshot walkable = WalkableContent();
        var custom = new DefinitionSet(
            walkable.Definitions.Classes,
            new DefinitionCatalog<ItemDefinition>(
            [
                walkable.Definitions.Items.Items[0] with
                {
                    Id = ring,
                    Kind = ItemKind.Equipment,
                    Stackable = false,
                    MaxStack = 1,
                    EquipSlotId = slotId,
                    Category = categoryId,
                },
            ]),
            walkable.Definitions.Npcs,
            walkable.Definitions.Shops,
            walkable.Definitions.Tilesets);
        var definitions = custom with
        {
            EquipmentSlots = new DefinitionCatalog<EquipmentSlotDefinition>(
            [
                new EquipmentSlotDefinition
                {
                    Id = slotId,
                    Key = "ring",
                    Name = new LocalizationKey("slot.ring.name"),
                    Categories = [categoryId],
                    Copies = 1,
                    Position = 60,
                },
            ]),
            ItemCategories = new DefinitionCatalog<ItemCategoryDefinition>(
                [new ItemCategoryDefinition { Id = categoryId, Key = "ring", Name = new LocalizationKey("category.ring.name") }]),
        };
        var content = new ContentSnapshot(
            walkable.Revision,
            walkable.SchemaVersion,
            definitions,
            walkable.Maps,
            walkable.Assets,
            walkable.Rules,
            walkable.Localization);
        var sink = new LastSnapshotSink();
        var layout = new ProductionServerZoneLayout([TestData.Zone], sink);
        ZoneState zone = layout.Zones[0].Factory!(content);
        ZoneTickPlan plan = ZoneTickPlan.Create(zone, layout.Zones[0].ScheduledSystems, Captured());
        EntityHandle player = AddPlayer(zone, content, 20, 20, AttackerKey);
        SetInventory(zone, player, ring, 1);
        var clock = new TestClock(content);
        CharacterRecord loaded = TestData.Character("Aria", Guid.NewGuid(), AttackerKey.Value);
        using (var profile = zone.World.Write<PlayerProfile>(player))
        {
            profile.Value = new PlayerProfile(FixedString64.From("Aria"), loaded.State.ClassId, 0);
        }

        plan.Boundary.Commands.Add(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        clock.Run(plan, zone, 1);
        CharacterRecord worn = Project(loaded, sink.Last);
        Assert.Equal(ring, Assert.Single(worn.State.CustomEquipment).Item);

        plan.Boundary.Commands.Add(new PlayerCommand<UnequipItem>(player, 2, new UnequipItem(EquipmentSlot.Weapon, EquipmentSlotCatalog.BuiltInCapacity)));
        clock.Run(plan, zone, 1);
        CharacterRecord removed = Project(worn, sink.Last);

        Assert.Empty(removed.State.CustomEquipment);
        Assert.Equal(ring, Assert.Single(removed.State.Inventory).Item);

        static CharacterRecord Project(CharacterRecord baseline, in CryBits.Gameplay.Server.Saving.CharacterSave snapshot)
        {
            Assert.True(
                CharacterSaves.TryApply(baseline, in snapshot, DateTimeOffset.UnixEpoch.AddDays(2), baseline.State.PlayedTicks, out var record, out var error),
                error);
            return record;
        }
    }

    private sealed class LastSnapshotSink : ICharacterSaveSink
    {
        public CryBits.Gameplay.Server.Saving.CharacterSave Last { get; private set; }

        public bool TryEnqueue(in CryBits.Gameplay.Server.Saving.CharacterSave snapshot)
        {
            Last = snapshot;
            return true;
        }
    }

    /// <summary>Runs the chat system for one command and returns the chat facts it emitted.</summary>
    private static ChatMessageEvent[] ExecuteChat(
        ZoneState zone,
        ContentSnapshot content,
        ChatSystem chat,
        PlayerCommand<SendChat> command)
    {
        var boundary = new BuffersPhaseBoundary(zone.World);
        boundary.Commands.Add(command);

        zone.BeginTick(new Tick(zone.Tick.Value + 1), content);

        var context = new SystemContext(
            zone.World,
            content,
            new TickContext(new Tick(zone.Tick.Value), new TickRate(30), content.Revision, zone.WorldSeed),
            zone.Spatial,
            zone.Random,
            boundary.Commands,
            boundary.Events,
            boundary.Structural);

        chat.Execute(in context);
        boundary.Events.EndPhase();
        zone.EndTick();

        return [.. boundary.Events.Read<ChatMessageEvent>()];
    }

    [Fact]
    public void Layout_uses_supplied_effect_handlers_and_registers_module_components()
    {
        var handlers = EffectHandlerRegistry.BuiltIn.Register<PulseEffect>(
            new PulseHandler(),
            writes: [typeof(Pulse)]);
        var layout = new ProductionServerZoneLayout(
            [TestData.Zone],
            new RecordingSnapshotSink(),
            effectHandlers: handlers,
            registerComponents: world => world.Components.Register<Pulse>(200));
        ZoneDefinition definition = Assert.Single(layout.Zones);
        SystemDescriptor effectDescriptor = Assert.Single(
            definition.ScheduledSystems,
            system => system.SystemType == typeof(EffectSystem));

        Assert.Contains(typeof(Pulse), effectDescriptor.Writes);

        ContentSnapshot content = ReplicationTestKit.NewContent();
        ZoneState zone = definition.Factory!(content);
        Assert.True(zone.World.Components.TryGet<Pulse>(out _));
        EntityHandle target = zone.World.Create(new EntityKey(Guid.Parse("a2000000-0000-4000-8000-000000000001")));
        zone.World.Add(target, new Position(default, new TilePosition(0, 0).ToWorldCenter(), Direction.Down));
        zone.World.Add(target, new Pulse(0));
        var boundary = new BuffersPhaseBoundary(zone.World);
        boundary.Commands.Add(new EffectRequest(target, target, new PulseEffect(7)));
        var context = new SystemContext(
            zone.World,
            content,
            TickContext.Create(new Tick(1), new TickRate(30), content.Revision, 7),
            zone.Spatial,
            new ZoneRandomStreams(7, TestData.Zone),
            boundary.Commands,
            boundary.Events,
            boundary.Structural);
        var effectSystem = Assert.IsType<EffectSystem>(effectDescriptor.Instance);

        effectSystem.Execute(in context);

        Assert.Equal(new Pulse(7), zone.World.Read<Pulse>(target));
    }

    private readonly record struct Pulse(int Amount);

    private sealed record PulseEffect(int Amount) : Effect
    {
        public override string Type => "test.pulse";
    }

    private sealed class PulseHandler : IEffectHandler<PulseEffect>
    {
        public bool Apply(EffectContext context, PulseEffect effect)
        {
            using var write = context.World.Write<Pulse>(context.Target);
            write.Value = new Pulse(effect.Amount);
            return true;
        }
    }

    /// <summary>Creates the production layout over the shared test zone.</summary>
    private static ProductionServerZoneLayout NewLayout() =>
        new([TestData.Zone], new RecordingSnapshotSink());

    private sealed class ZoneService(int value)
    {
        public int Value => value;
    }

    [System(Name = "test.services")]
    private sealed class ServiceSystem(ZoneService service) : ISystem
    {
        public int Value => service.Value;

        public void Execute(in SystemContext context)
        {
        }
    }

    private sealed class ServiceModule : IServerModule
    {
        public void Configure(ServerBuilder server) =>
            server.AddSystem<ServiceSystem>(
                services => new ServiceSystem((ZoneService)services.GetService(typeof(ZoneService))!));
    }

    private sealed class ServiceProvider(ZoneService service) : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            serviceType == typeof(ZoneService) ? service : null;
    }

    [Fact]
    public void A_module_system_receives_the_zone_service_provider()
    {
        GameModel model = new GameBuilder().Add<RpgShared>().AddServer<ServiceModule>().Build();

        var layout = new ProductionServerZoneLayout(
            [TestData.Zone],
            new RecordingSnapshotSink(),
            modules: model.Server(),
            services: new ServiceProvider(new ZoneService(4)));

        ZoneDefinition definition = Assert.Single(layout.Zones);
        SystemDescriptor descriptor = Assert.Single(
            definition.ScheduledSystems,
            candidate => candidate.SystemType == typeof(ServiceSystem));
        Assert.Equal(4, Assert.IsType<ServiceSystem>(descriptor.Instance).Value);
    }

    /// <summary>Returns the index of a system type in the plan's flat execution order.</summary>
    private static int IndexOf(ZoneTickPlan plan, Type systemType)
    {
        for (var index = 0; index < plan.Graph.Systems.Count; index++)
        {
            if (plan.Graph.Systems[index].SystemType == systemType)
            {
                return index;
            }
        }

        throw new Xunit.Sdk.XunitException($"The production graph does not schedule {systemType.Name}.");
    }

    /// <summary>Lists the nineteen published component ids.</summary>
    private static ushort[] PublishedComponentIds() =>
    [
        ComponentId.Position,
        ComponentId.Movement,
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>(),
        ComponentId.Appearance,
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Characters.PlayerProfile>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Ai.NpcState>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Ai.PathFollow>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Ai.Aggro>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Combat.AttackState>(),
        ComponentId.Progression,
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Spawning.Spawn>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Maps.ZoneTransfer>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Cutscenes.CutsceneWatch>(),
        ComponentId.Inventory,
        ComponentId.Equipment,
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Hotbar.HotbarState>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Shops.ShopSession>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Bank.BankSession>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Crafting.CraftingSession>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Crafting.CraftingJob>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Crafting.RecipeBook>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Gathering.GatheringJob>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Gathering.GatheringNode>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Professions.ProfessionBook>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.GroundItems.GroundItem>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Dialogues.DialogueSession>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Quests.QuestLog>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Social.ProfileCard>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.CustomVitals>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Maps.MapAreaContact>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Statuses.ActiveStatuses>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Statuses.StatusImmunity>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Progression.PendingLevelReward>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Spells.Spellbook>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Spells.Casting>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Events.EventViews>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Ai.NpcMind>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Chat.Emote>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Spawning.HiddenNpcs>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Characters.NameStyle>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Characters.TextValues>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Areas.AreaState>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Areas.AreaContact>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Areas.AreaView>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Areas.AreaFriends>(),
        CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Summons.SummonState>(),
    ];

    /// <summary>Creates a player with every component the production systems read.</summary>
    private static EntityHandle AddPlayer(
        ZoneState zone,
        ContentSnapshot content,
        int x,
        int y,
        EntityKey key,
        int hp = 100)
    {
        var tile = new TilePosition(x, y);
        var center = tile.ToWorldCenter();
        var position = new Position(ReplicationTestKit.Map, center, Direction.Down);

        EntityHandle handle = zone.World.Create(key);
        _ = zone.World.Add(handle, position);
        _ = zone.World.Add(
            handle,
            new MovementState(0, MovementMode.Walk, content.Rules.Movement.WalkUnitsPerTick, false));
        _ = zone.World.Add(handle, new VitalPools(hp, 50, 100, 50));
        _ = zone.World.Add(handle, new Appearance(default, 0, 0, 0, 0));
        _ = zone.World.Add(handle, new PlayerProfile(FixedString64.From("Hero"), default, 0));
        _ = zone.World.Add(handle, new ProgressionState(0, 1, 0, 0, 0, 0, 0, 0));
        _ = zone.World.Add(handle, InventoryState.Empty);
        _ = zone.World.Add(handle, EquipmentState.Empty);
        _ = zone.World.Add(handle, HotbarState.Empty);
        _ = zone.World.Add(handle, default(ShopSession));
        _ = zone.World.Add(handle, default(DialogueSession));
        _ = zone.World.Add(handle, default(QuestLog));
        _ = zone.World.Add(handle, new AttackState(EntityHandle.None, 0, content.Rules.Combat.AttackCycleTicks));
        _ = zone.World.Add(handle, new Aggro(EntityHandle.None, 0, 0));
        _ = zone.World.Add(handle, PathFollow.Empty);
        _ = zone.World.Add(handle, default(ZoneTransfer));

        zone.Spatial.Add(handle, position, collidable: false);
        return handle;
    }

    /// <summary>Builds content with one walkable map and one chunk covering the test tiles.</summary>
    private static ContentSnapshot WalkableContent()
    {
        var chunk = new MapChunk(
            new ChunkCoord(0, 0),
            1,
            ContentHash.FromUtf8("w7j.chunk.0.0"),
            TileLayer.Empty,
            TileLayer.Empty,
            CollisionMask.Empty);

        var definition = new MapDefinition
        {
            Id = ReplicationTestKit.Map,
            Zone = TestData.Zone,
            Name = new LocalizationKey("map.w7j.name"),
            Bounds = new TileRect(0, 0, 64, 64),
            Environment = MapEnvironment.Default,
            Revision = 1,
        };

        var map = new MapContent(
            definition,
            ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(new ChunkCoord(0, 0), chunk));

        ContentSnapshot content = ReplicationTestKit.NewContent();

        return new ContentSnapshot(
            content.Revision,
            content.SchemaVersion,
            content.Definitions,
            new MapCatalog([map]),
            content.Assets,
            content.Rules,
            content.Localization);
    }

    /// <summary>Drives the production graph one tick at a time with an explicit clock.</summary>
    private sealed class TestClock(ContentSnapshot content)
    {
        private long _tick;

        /// <summary>Runs a number of ticks, optionally collecting the damage facts of the run.</summary>
        /// <param name="plan">The zone plan to execute.</param>
        /// <param name="zone">The zone the plan belongs to.</param>
        /// <param name="ticks">The number of ticks to run.</param>
        /// <param name="batch">The tick event batch to drain, or <see langword="null"/> to ignore facts.</param>
        /// <param name="damage">The damage amounts to append to, or <see langword="null"/> to ignore them.</param>
        public void Run(
            ZoneTickPlan plan,
            ZoneState zone,
            int ticks,
            TickEventAccumulator? batch = null,
            List<int>? damage = null)
        {
            var rate = new TickRate(30);

            for (var index = 0; index < ticks; index++)
            {
                _tick++;
                var tick = new Tick(_tick);

                zone.BeginTick(tick, content);

                var context = new SystemContext(
                    zone.World,
                    content,
                    new TickContext(tick, rate, content.Revision, zone.WorldSeed),
                    zone.Spatial,
                    zone.Random,
                    plan.Boundary.Commands,
                    plan.Boundary.Events,
                    plan.Boundary.Structural);

                plan.Graph.Execute(in context);
                plan.Boundary.Commands.Clear();
                zone.EndTick();

                if (batch is not null && damage is not null)
                {
                    foreach (var fact in batch.Read<CryBits.Gameplay.Shared.Combat.DamageDealtEvent>())
                    {
                        damage.Add(fact.Amount);
                    }
                }
            }
        }
    }

    /// <summary>Records the item custody events the ground-item system reports.</summary>
    private sealed class RecordingCustody : IItemCustodyJournal
    {
        public List<CryBits.Gameplay.Server.GroundItems.ItemDropCustody> Drops { get; } = [];

        public bool TryRecordDrop(in CryBits.Gameplay.Server.GroundItems.ItemDropCustody drop)
        {
            Drops.Add(drop);
            return true;
        }

        public bool TryRecordPickup(in CryBits.Gameplay.Server.GroundItems.ItemPickupCustody pickup) => true;

        public void DiscardGround(ZoneId zone, EntityKey groundItem)
        {
        }
    }

    /// <summary>Captures every formatted log line from any logger created by the factory.</summary>
    private sealed class ListLoggerFactory : ILoggerFactory
    {
        public List<string> Messages { get; } = [];

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => new ListLogger(Messages);

        public void Dispose()
        {
        }

        private sealed class ListLogger(List<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter) => messages.Add(formatter(state, exception));
        }
    }

    /// <summary>Records the character snapshots the persistence phase extracted.</summary>
    private sealed class RecordingSnapshotSink : ICharacterSaveSink
    {
        /// <summary>The number of snapshots the sink accepted.</summary>
        public int Accepted { get; private set; }

        /// <inheritdoc />
        public bool TryEnqueue(in CryBits.Gameplay.Server.Saving.CharacterSave snapshot)
        {
            Accepted++;
            return true;
        }
    }

    /// <summary>A snapshot sink that fails the zone's persistence phase while armed.</summary>
    private sealed class ThrowingSnapshotSink : ICharacterSaveSink
    {
        /// <summary>Whether the next snapshot throws instead of being accepted.</summary>
        public bool Armed { get; set; }

        /// <inheritdoc />
        public bool TryEnqueue(in CryBits.Gameplay.Server.Saving.CharacterSave snapshot)
        {
            if (Armed)
            {
                throw new InvalidOperationException("The production snapshot sink failed on purpose.");
            }

            return true;
        }
    }
}
