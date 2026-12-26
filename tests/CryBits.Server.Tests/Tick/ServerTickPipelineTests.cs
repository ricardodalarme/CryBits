using CryBits.Contracts.Characters;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Progression;
using CryBits.Contracts.Quests;
using CryBits.Simulation.Trade;
using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Persistence.Models;
using CryBits.Server.Characters;
using CryBits.Server.Ingress;
using CryBits.Server.Persistence;
using CryBits.Server.Snapshots;
using CryBits.Server.Tests.Replication;
using CryBits.Server.Ticking;
using CryBits.Server.World;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Tests.Ticking;

public sealed class ServerTickPipelineTests
{
    private static TickEventAccumulator Captured()
    {
        var batch = new TickEventAccumulator();
        new CryBits.Server.Replication.ModuleEventDispatcher(CryBits.Simulation.Modules.RpgServer.CreateDefaultGame())
            .RegisterCaptures(batch);
        return batch;
    }

    private static readonly TickRate ThirtyHertz = new(30);

    [Fact]
    public void Pipeline_RunsIngressZonesGlobalDomainPersistenceAndBaseline()
    {
        var order = new List<string>();
        var zone = TickTestKit.NewZone(TickTestKit.ZoneA);
        var plan = ZoneTickPlan.Create(zone, [SystemDescriptor.FromInstance(new RecordingSystem(order))]);
        var snapshots = new RecordingBaselineService();
        var persistence = new RecordingPersistenceStep(order);
        var pipeline = NewPipeline(
            new RecordingIngressStep(order),
            new ZoneTickRegistry([plan]),
            new RecordingGlobalDomainStep(order),
            snapshots,
            new FakeContentReadiness(TickTestKit.NewContent()),
            persistence);

        var result = pipeline.Execute(Tick.Zero);

        Assert.Equal(["persistence:tick", "ingress", "zone", "global", "persistence"], order);
        Assert.Equal(1, result.ZonesTicked);
        Assert.False(result.IsFaulted);
        Assert.True(snapshots.HasBaseline(zone.Id));
        Assert.Equal([zone.Id], snapshots.Marked);
        Assert.Equal(1, persistence.Pumps);
    }

    [Fact]
    public void Pipeline_AppliesIngressCommandsBeforeZonesRun()
    {
        var zone = TickTestKit.NewZone(TickTestKit.ZoneA);
        var counter = new CountingSystem();
        var plan = ZoneTickPlan.Create(zone, [SystemDescriptor.FromInstance(counter)]);
        var ingress = new RecordingIngressStep(new List<string>())
        {
            OnDrain = _ => plan.Boundary.Commands.Add(new TickProbe(42)),
        };

        var pipeline = NewPipeline(
            ingress,
            new ZoneTickRegistry([plan]),
            NoGlobalDomainStep.Instance,
            new RecordingBaselineService(),
            new FakeContentReadiness(TickTestKit.NewContent()),
            new RecordingPersistenceStep(new List<string>()));

        pipeline.Execute(Tick.Zero);

        Assert.Equal(1, counter.Executions);
        Assert.Equal(1, counter.SeenCommands);
        Assert.Equal(0, plan.Boundary.Commands.Get<TickProbe>().Length);
    }

    [Fact]
    public void Pipeline_ExecutesZonesInAscendingIdentityOrderRegardlessOfRegistration()
    {
        var order = new List<string>();
        var zoneB = TickTestKit.NewZone(TickTestKit.ZoneB);
        var zoneA = TickTestKit.NewZone(TickTestKit.ZoneA);

        // Registered in a deliberately non-ascending order.
        var plans = new ZoneTickRegistry(
        [
            ZoneTickPlan.Create(zoneB, [SystemDescriptor.FromInstance(new ZoneOrderSystem(order, "b"))]),
            ZoneTickPlan.Create(zoneA, [SystemDescriptor.FromInstance(new ZoneOrderSystem(order, "a"))]),
        ]);

        var pipeline = NewPipeline(
            new RecordingIngressStep(new List<string>()),
            plans,
            NoGlobalDomainStep.Instance,
            new RecordingBaselineService(),
            new FakeContentReadiness(TickTestKit.NewContent()),
            new RecordingPersistenceStep(new List<string>()));

        pipeline.Execute(Tick.Zero);

        Assert.Equal(["a", "b"], order);
    }

    [Fact]
    public void ZoneRegistry_RejectsADuplicateZone()
    {
        var zone = TickTestKit.NewZone(TickTestKit.ZoneA);
        var plan = ZoneTickPlan.Create(zone, Array.Empty<SystemDescriptor>());

        var error = Assert.Throws<ArgumentException>(() => new ZoneTickRegistry([plan, plan]));

        Assert.Contains("declared more than once", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Pipeline_AbortsAFaultedZoneAndKeepsTheOtherZonesRunning()
    {
        var faultedZone = TickTestKit.NewZone(TickTestKit.ZoneA);
        var healthyZone = TickTestKit.NewZone(TickTestKit.ZoneB);
        var healthySystem = new CountingSystem();

        var plans = new ZoneTickRegistry(
        [
            ZoneTickPlan.Create(faultedZone, [SystemDescriptor.FromInstance(new ThrowingSystem())]),
            ZoneTickPlan.Create(healthyZone, [SystemDescriptor.FromInstance(healthySystem)]),
        ]);

        var pipeline = NewPipeline(
            new RecordingIngressStep(new List<string>()),
            plans,
            NoGlobalDomainStep.Instance,
            new RecordingBaselineService(),
            new FakeContentReadiness(TickTestKit.NewContent()),
            new RecordingPersistenceStep(new List<string>()));

        var result = pipeline.Execute(Tick.Zero);

        Assert.True(result.IsFaulted);
        Assert.Equal(1, result.ZonesTicked);
        Assert.Equal(1, result.ZonesFaulted);
        Assert.Equal(1, healthySystem.Executions);
        Assert.False(faultedZone.IsTickOpen);
        Assert.Equal(Tick.Zero, faultedZone.Tick);
        Assert.Equal(Tick.Zero, healthyZone.Tick);

        // The aborted tick is consumed time, not a wedge: the next tick still runs for the zone.
        pipeline.Execute(Tick.Zero.Next);

        Assert.Equal(Tick.Zero.Next, faultedZone.Tick);
        Assert.False(faultedZone.IsTickOpen);
    }

    [Fact]
    public void Pipeline_StateHashExcludesAFaultedZone()
    {
        var faultedZone = TickTestKit.NewZone(TickTestKit.ZoneA);
        TickTestKit.AddPlayer(faultedZone, 1);
        var healthyZone = TickTestKit.NewZone(TickTestKit.ZoneB);

        var plans = new ZoneTickRegistry(
        [
            ZoneTickPlan.Create(faultedZone, [SystemDescriptor.FromInstance(new MutateThenThrowSystem())]),
            ZoneTickPlan.Create(healthyZone, Array.Empty<SystemDescriptor>()),
        ]);

        var pipeline = NewPipeline(
            new RecordingIngressStep(new List<string>()),
            plans,
            NoGlobalDomainStep.Instance,
            new RecordingBaselineService(),
            new FakeContentReadiness(TickTestKit.NewContent()),
            new RecordingPersistenceStep(new List<string>()));

        TickResult result = pipeline.Execute(Tick.Zero);

        var healthyOnlyZone = TickTestKit.NewZone(TickTestKit.ZoneB);
        var healthyOnlyPipeline = NewPipeline(
            new RecordingIngressStep(new List<string>()),
            new ZoneTickRegistry(
            [
                ZoneTickPlan.Create(healthyOnlyZone, Array.Empty<SystemDescriptor>()),
            ]),
            NoGlobalDomainStep.Instance,
            new RecordingBaselineService(),
            new FakeContentReadiness(TickTestKit.NewContent()),
            new RecordingPersistenceStep(new List<string>()));

        TickResult expected = healthyOnlyPipeline.Execute(Tick.Zero);

        Assert.Equal(1, result.ZonesFaulted);
        Assert.Equal(1, result.ZonesTicked);
        Assert.Equal(expected.StateHash, result.StateHash);
    }

    [Fact]
    public void Pipeline_AbortDiscardsStagedCommandsEventsAndStructuralChanges()
    {
        var zone = TickTestKit.NewZone(TickTestKit.ZoneA);
        var plan = ZoneTickPlan.Create(zone, [SystemDescriptor.FromInstance(new StagingThenThrowingSystem())]);

        var pipeline = NewPipeline(
            new RecordingIngressStep(new List<string>()),
            new ZoneTickRegistry([plan]),
            NoGlobalDomainStep.Instance,
            new RecordingBaselineService(),
            new FakeContentReadiness(TickTestKit.NewContent()),
            new RecordingPersistenceStep(new List<string>()));

        // Stage commands the system will not consume, like ingress just filled the buffer.
        plan.Boundary.Commands.Add(new TickProbe(1));

        var result = pipeline.Execute(Tick.Zero);

        Assert.Equal(1, result.ZonesFaulted);
        Assert.Equal(0, plan.Boundary.Commands.Count);
        Assert.Equal(0, plan.Boundary.Structural.Count);
        Assert.Equal(0, plan.Boundary.Events.PendingCount);
        Assert.Equal(-1, plan.Boundary.Events.Phase);
        Assert.Equal(0, zone.World.Entities.AliveCount);
        Assert.False(zone.IsTickOpen);
    }

    [Fact]
    public void Pipeline_FaultLogNamesZoneTickAndSystemAndOtherZonesContinue()
    {
        var logger = new RecordingLogger<ServerTickPipeline>();
        var faultedZone = TickTestKit.NewZone(TickTestKit.ZoneA);
        var healthyZone = TickTestKit.NewZone(TickTestKit.ZoneB);
        var healthySystem = new CountingSystem();

        var plans = new ZoneTickRegistry(
        [
            ZoneTickPlan.Create(faultedZone, [SystemDescriptor.FromInstance(new ThrowingSystem())]),
            ZoneTickPlan.Create(healthyZone, [SystemDescriptor.FromInstance(healthySystem)]),
        ]);

        var pipeline = NewPipeline(
            new RecordingIngressStep(new List<string>()),
            plans,
            NoGlobalDomainStep.Instance,
            new RecordingBaselineService(),
            new FakeContentReadiness(TickTestKit.NewContent()),
            new RecordingPersistenceStep(new List<string>()),
            logger: logger);

        TickResult result = pipeline.Execute(new Tick(42));

        Assert.Equal(1, result.ZonesFaulted);
        Assert.Equal(1, result.ZonesTicked);
        Assert.Equal(1, healthySystem.Executions);

        string message = Assert.Single(logger.Messages);
        Assert.Contains(new ZoneId(TickTestKit.ZoneA).ToString(), message, StringComparison.Ordinal);
        Assert.Contains("42", message, StringComparison.Ordinal);
        Assert.Contains(nameof(ThrowingSystem), message, StringComparison.Ordinal);
    }

    [Fact]
    public void Pipeline_DoesNotMarkTheBaselineOfAFaultedZone()
    {
        var faultedZone = TickTestKit.NewZone(TickTestKit.ZoneA);
        var healthyZone = TickTestKit.NewZone(TickTestKit.ZoneB);
        var snapshots = new RecordingBaselineService();

        var plans = new ZoneTickRegistry(
        [
            ZoneTickPlan.Create(faultedZone, [SystemDescriptor.FromInstance(new ThrowingSystem())]),
            ZoneTickPlan.Create(healthyZone, Array.Empty<SystemDescriptor>()),
        ]);

        var pipeline = NewPipeline(
            new RecordingIngressStep(new List<string>()),
            plans,
            NoGlobalDomainStep.Instance,
            snapshots,
            new FakeContentReadiness(TickTestKit.NewContent()),
            new RecordingPersistenceStep(new List<string>()));

        pipeline.Execute(Tick.Zero);

        Assert.Equal([healthyZone.Id], snapshots.Marked);
        Assert.True(snapshots.HasBaseline(healthyZone.Id));
        Assert.False(snapshots.HasBaseline(faultedZone.Id));
    }

    [Fact]
    public void Pipeline_BaselineFailureDoesNotAbortTheCompletedTick()
    {
        var zone = TickTestKit.NewZone(TickTestKit.ZoneA);
        var snapshots = new RecordingBaselineService { ThrowOnMark = true };
        var plan = ZoneTickPlan.Create(zone, Array.Empty<SystemDescriptor>());

        var pipeline = NewPipeline(
            new RecordingIngressStep(new List<string>()),
            new ZoneTickRegistry([plan]),
            NoGlobalDomainStep.Instance,
            snapshots,
            new FakeContentReadiness(TickTestKit.NewContent()),
            new RecordingPersistenceStep(new List<string>()));

        var result = pipeline.Execute(Tick.Zero);

        Assert.True(result.BaselineFaulted);
        Assert.Equal(0, result.ZonesFaulted);
        Assert.Equal(1, result.ZonesTicked);
        Assert.Equal(Tick.Zero, zone.Tick);
        Assert.False(zone.IsTickOpen);
    }

    [Fact]
    public void Pipeline_ReplicationFailureIsSurfacedWithoutAbortingTheCommittedZone()
    {
        var zone = TickTestKit.NewZone(TickTestKit.ZoneA);
        var snapshots = new RecordingBaselineService();
        var plan = ZoneTickPlan.Create(zone, Array.Empty<SystemDescriptor>());

        var pipeline = NewPipeline(
            new RecordingIngressStep(new List<string>()),
            new ZoneTickRegistry([plan]),
            NoGlobalDomainStep.Instance,
            snapshots,
            new FakeContentReadiness(TickTestKit.NewContent()),
            new RecordingPersistenceStep(new List<string>()),
            new ThrowingReplicationStep());

        var result = pipeline.Execute(Tick.Zero);

        // The zone committed its change frame before replication ran, so the tick is not aborted: the
        // encoder failure is reported, the baseline stays, and the next tick still runs.
        Assert.True(result.ReplicationFaulted);
        Assert.True(result.IsFaulted);
        Assert.Equal(0, result.ZonesFaulted);
        Assert.Equal(1, result.ZonesTicked);
        Assert.True(snapshots.HasBaseline(zone.Id));
        Assert.Equal(Tick.Zero, zone.Tick);
        Assert.False(zone.IsTickOpen);
    }

    [Fact]
    public void Pipeline_DoesNotTickZonesBeforeContentIsReady()
    {
        var zone = TickTestKit.NewZone(TickTestKit.ZoneA);
        var counter = new CountingSystem();
        var plan = ZoneTickPlan.Create(zone, [SystemDescriptor.FromInstance(counter)]);
        var ingress = new RecordingIngressStep(new List<string>())
        {
            OnDrain = _ => plan.Boundary.Commands.Add(new TickProbe(7)),
        };

        var pipeline = NewPipeline(
            ingress,
            new ZoneTickRegistry([plan]),
            NoGlobalDomainStep.Instance,
            new RecordingBaselineService(),
            new FakeContentReadiness(TickTestKit.NewContent()) { IsContentReady = false },
            new RecordingPersistenceStep(new List<string>()));

        var result = pipeline.Execute(Tick.Zero);

        Assert.Equal(0, result.ZonesTicked);
        Assert.Equal(0, counter.Executions);
        Assert.Equal(0, plan.Boundary.Commands.Get<TickProbe>().Length);
        Assert.False(zone.IsTickOpen);
    }

    [Fact]
    public void Pipeline_DoesNotTickWhenTheLiveRevisionDiffersFromTheSnapshot()
    {
        var zone = TickTestKit.NewZone(TickTestKit.ZoneA);
        var counter = new CountingSystem();
        var plan = ZoneTickPlan.Create(zone, [SystemDescriptor.FromInstance(counter)]);
        var content = TickTestKit.NewContent();

        var pipeline = NewPipeline(
            new RecordingIngressStep(new List<string>()),
            new ZoneTickRegistry([plan]),
            NoGlobalDomainStep.Instance,
            new RecordingBaselineService(),
            new FakeContentReadiness(content) { LiveRevision = new ContentRevision(Guid.CreateVersion7()) },
            new RecordingPersistenceStep(new List<string>()));

        var result = pipeline.Execute(Tick.Zero);

        Assert.Equal(0, result.ZonesTicked);
        Assert.Equal(0, counter.Executions);
    }

    [Fact]
    public void Pipeline_DiscardsAPersistenceSnapshotStagedBeforeAFault()
    {
        var worker = new RecordingPersistenceWorker();
        var persistence = new TickCharacterPersistence(
            worker,
            ThirtyHertz,
            new TickPersistenceOptions { DebounceSeconds = 1 });
        ContentSnapshot content = ReplicationTestKit.NewContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        EntityHandle player = AddSnapshotPlayer(zone, 10, 10, "Alice");

        EntityKey key = zone.World.Entities.Key(player);
        persistence.Roster.BindCharacter(key, TestData.Character());

        var plan = ZoneTickPlan.Create(
            zone,
            [
                SystemDescriptor.FromInstance(new CharacterSnapshotSystem(persistence)),
                SystemDescriptor.FromInstance(new ThrowingAfterSnapshotSystem()),
            ]);

        var pipeline = NewPipeline(
            new RecordingIngressStep(new List<string>()),
            new ZoneTickRegistry([plan]),
            NoGlobalDomainStep.Instance,
            new RecordingBaselineService(),
            new FakeContentReadiness(content),
            persistence);

        TickResult result = pipeline.Execute(Tick.Zero);

        Assert.Equal(1, result.ZonesFaulted);
        Assert.Empty(worker.Enqueued);
        Assert.Equal(0, persistence.Scheduler.Queue.Count);
    }

    [Fact]
    public void Pipeline_DiscardsATradeStagedBeforeAFault()
    {
        var worker = new RecordingPersistenceWorker();
        var persistence = new TickCharacterPersistence(
            worker,
            ThirtyHertz,
            new TickPersistenceOptions { DebounceSeconds = 1 });
        ContentSnapshot content = ReplicationTestKit.NewContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);

        EntityKey first = new(Guid.Parse("c1000000-0000-4000-8000-000000000001"));
        EntityKey second = new(Guid.Parse("c1000000-0000-4000-8000-000000000002"));
        persistence.Roster.BindCharacter(first, TestData.Character("Alice", characterId: Guid.Parse("d1000000-0000-4000-8000-000000000001")));
        persistence.Roster.BindCharacter(second, TestData.Character("Bruno", characterId: Guid.Parse("d1000000-0000-4000-8000-000000000002")));

        var entry = new TradeJournalEntry(
            new TradeId(1),
            Tick.Zero,
            first,
            second,
            InventoryState.Empty,
            InventoryState.Empty);

        var plan = ZoneTickPlan.Create(
            zone,
            [SystemDescriptor.FromInstance(new RecordTradeThenThrowSystem(persistence, entry))]);

        var pipeline = NewPipeline(
            new RecordingIngressStep(new List<string>()),
            new ZoneTickRegistry([plan]),
            NoGlobalDomainStep.Instance,
            new RecordingBaselineService(),
            new FakeContentReadiness(content),
            persistence);

        TickResult result = pipeline.Execute(Tick.Zero);

        Assert.Equal(1, result.ZonesFaulted);
        Assert.Empty(worker.Trades);
        Assert.Equal(0, persistence.Scheduler.Queue.Count);
    }

    [Fact]
    public void Pipeline_FailsTheTickBeforeReplicationWhenAStagedTradeCommitIsRefused()
    {
        var worker = new RecordingPersistenceWorker { AcceptTrades = false };
        var persistence = new TickCharacterPersistence(
            worker,
            ThirtyHertz,
            new TickPersistenceOptions { DebounceSeconds = 1 });
        ContentSnapshot content = ReplicationTestKit.NewContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);

        EntityKey first = new(Guid.Parse("e1000000-0000-4000-8000-000000000001"));
        EntityKey second = new(Guid.Parse("e1000000-0000-4000-8000-000000000002"));
        persistence.Roster.BindCharacter(first, TestData.Character("Alice", characterId: Guid.Parse("f1000000-0000-4000-8000-000000000001")));
        persistence.Roster.BindCharacter(second, TestData.Character("Bruno", characterId: Guid.Parse("f1000000-0000-4000-8000-000000000002")));

        var entry = new TradeJournalEntry(
            new TradeId(1),
            Tick.Zero,
            first,
            second,
            InventoryState.Empty,
            InventoryState.Empty);

        var order = new List<string>();
        var snapshots = new RecordingBaselineService();
        var logger = new RecordingLogger<ServerTickPipeline>();
        var plan = ZoneTickPlan.Create(
            zone,
            [SystemDescriptor.FromInstance(new RecordTradeSystem(persistence, entry))]);

        var pipeline = NewPipeline(
            new RecordingIngressStep(order),
            new ZoneTickRegistry([plan]),
            NoGlobalDomainStep.Instance,
            snapshots,
            new FakeContentReadiness(content),
            persistence,
            new RecordingReplicationStep(order),
            new RecordingFanOutStep(order),
            logger);

        TickResult result = pipeline.Execute(Tick.Zero);

        Assert.Equal(1, result.ZonesFaulted);
        Assert.Equal(0, result.ZonesTicked);
        Assert.Equal(0, worker.TradeAttempts);
        Assert.Empty(worker.Trades);
        Assert.False(snapshots.HasBaseline(zone.Id));
        Assert.DoesNotContain("replication", order);
        Assert.DoesNotContain("fanout", order);
        Assert.False(zone.IsTickOpen);
        Assert.Equal(Tick.Zero, zone.Tick);
        Assert.Null(zone.Changes.Latest);

        string message = Assert.Single(logger.Messages);
        Assert.Contains("PersistenceCommit", message, StringComparison.Ordinal);
        Assert.DoesNotContain("unknown", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Pipeline_SurfacesADeferredSnapshotRefusalToTheSnapshotSystemOnTheNextTick()
    {
        var worker = new RecordingPersistenceWorker();
        var persistence = new TickCharacterPersistence(
            worker,
            ThirtyHertz,
            new TickPersistenceOptions { Capacity = 1, DebounceSeconds = 1 });
        ContentSnapshot content = ReplicationTestKit.NewContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        EntityHandle player = AddSnapshotPlayer(zone, 10, 10, "Alice");

        EntityKey key = zone.World.Entities.Key(player);
        persistence.Roster.BindCharacter(key, TestData.Character());

        var otherRecord = TestData.Character("Other", characterId: Guid.Parse("f2000000-0000-4000-8000-000000000002"));
        persistence.Roster.BindCharacter(new EntityKey(Guid.Parse("e2000000-0000-4000-8000-000000000002")), otherRecord);

        // Fill the single queue slot with a disconnect save that drains after the zone's staged commit.
        Assert.True(persistence.RequestSave(otherRecord, CharacterSavePriority.Disconnect));

        var diagnostics = new RecordingSnapshotDiagnostics();
        var snapshotSystem = new CharacterSnapshotSystem(persistence, diagnostics: diagnostics);
        var plan = ZoneTickPlan.Create(zone, [SystemDescriptor.FromInstance(snapshotSystem)]);

        var pipeline = NewPipeline(
            new RecordingIngressStep(new List<string>()),
            new ZoneTickRegistry([plan]),
            NoGlobalDomainStep.Instance,
            new RecordingBaselineService(),
            new FakeContentReadiness(content),
            persistence);

        TickResult first = pipeline.Execute(Tick.Zero);

        // The queue was full at commit time: the staged snapshot was refused, not swallowed. The tick
        // itself still committed, and the boundary handed the queued disconnect save to the worker.
        Assert.Equal(1, first.ZonesTicked);
        Assert.Equal(0, first.ZonesFaulted);
        Assert.Equal(0, snapshotSystem.RejectedSnapshotCount);
        Assert.Equal(0, persistence.Scheduler.Queue.Count);

        TickResult second = pipeline.Execute(Tick.Zero.Next);

        // The refusal is surfaced to the snapshot system, reported, and retried in the same run.
        Assert.Equal(1, second.ZonesTicked);
        Assert.Equal(0, second.ZonesFaulted);
        Assert.Equal(1, snapshotSystem.RejectedSnapshotCount);
        Assert.Equal(1, diagnostics.Rejected);
        Assert.True(persistence.Scheduler.Queue.Contains(TestData.CharacterId));
    }

    [Fact]
    public void Pipeline_ScopesDeferredSnapshotRefusalsToTheirOwnZone()
    {
        var worker = new RecordingPersistenceWorker();
        var persistence = new TickCharacterPersistence(
            worker,
            ThirtyHertz,
            new TickPersistenceOptions { Capacity = 2, DebounceSeconds = 1 });
        ContentSnapshot content = ReplicationTestKit.NewContent();
        ZoneState zoneA = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        ZoneState zoneB = ReplicationTestKit.NewZone(
            content,
            zoneId: new ZoneId(Guid.Parse("22222222-2222-4222-8222-222222222222")));
        EntityHandle playerA = AddSnapshotPlayer(zoneA, 10, 10, "Alice");
        EntityHandle playerB = AddSnapshotPlayer(zoneB, 10, 10, "Bruno");

        EntityKey keyA = zoneA.World.Entities.Key(playerA);
        EntityKey keyB = zoneB.World.Entities.Key(playerB);
        persistence.Roster.BindCharacter(
            keyA,
            TestData.Character("Alice", characterId: Guid.Parse("a2000000-0000-4000-8000-000000000001")));
        persistence.Roster.BindCharacter(
            keyB,
            TestData.Character("Bruno", characterId: Guid.Parse("a2000000-0000-4000-8000-000000000002")));

        // Fill the two queue slots with disconnect saves that bypass the debounce and drain at the pump.
        var blockerA = TestData.Character("OtherA", characterId: Guid.Parse("a3000000-0000-4000-8000-000000000001"));
        var blockerB = TestData.Character("OtherB", characterId: Guid.Parse("a3000000-0000-4000-8000-000000000002"));
        Assert.True(persistence.RequestSave(blockerA, CharacterSavePriority.Disconnect));
        Assert.True(persistence.RequestSave(blockerB, CharacterSavePriority.Disconnect));
        Assert.Equal(2, persistence.Scheduler.Queue.Count);

        var diagnosticsA = new RecordingSnapshotDiagnostics();
        var diagnosticsB = new RecordingSnapshotDiagnostics();
        var snapshotA = new CharacterSnapshotSystem(persistence, diagnostics: diagnosticsA);
        var snapshotB = new CharacterSnapshotSystem(persistence, diagnostics: diagnosticsB);
        var plans = new ZoneTickRegistry(
        [
            ZoneTickPlan.Create(zoneA, [SystemDescriptor.FromInstance(snapshotA)]),
            ZoneTickPlan.Create(zoneB, [SystemDescriptor.FromInstance(snapshotB)]),
        ]);
        var pipeline = NewPipeline(
            new RecordingIngressStep(new List<string>()),
            plans,
            NoGlobalDomainStep.Instance,
            new RecordingBaselineService(),
            new FakeContentReadiness(content),
            persistence);

        TickResult first = pipeline.Execute(Tick.Zero);

        // Both staged snapshots were refused at commit because the queue was full, then the pump drained
        // the disconnect saves and left the refusals pending for the zones that produced them.
        Assert.Equal(2, first.ZonesTicked);
        Assert.Equal(0, first.ZonesFaulted);
        Assert.Equal(0, snapshotA.RejectedSnapshotCount);
        Assert.Equal(0, snapshotB.RejectedSnapshotCount);
        Assert.Equal(0, persistence.Scheduler.Queue.Count);
        Assert.Equal(2, worker.Enqueued.Count);

        TickResult second = pipeline.Execute(Tick.Zero.Next);

        // Each zone's system reports only its own refusal, marks its character degraded, and retries.
        Assert.Equal(2, second.ZonesTicked);
        Assert.Equal(0, second.ZonesFaulted);
        Assert.Equal(1, snapshotA.RejectedSnapshotCount);
        Assert.Equal(1, snapshotB.RejectedSnapshotCount);
        Assert.Equal(1, diagnosticsA.Rejected);
        Assert.Equal(1, diagnosticsB.Rejected);
        Assert.Equal(0, snapshotA.DegradedCount);
        Assert.Equal(0, snapshotB.DegradedCount);
        Assert.Equal(2, persistence.Scheduler.Queue.Count);
    }

    [Fact]
    public void Pipeline_RefusesAllStagedTradesBeforeApplyingAny()
    {
        var worker = new RecordingPersistenceWorker { MaxTrades = 1 };
        var persistence = new TickCharacterPersistence(
            worker,
            ThirtyHertz,
            new TickPersistenceOptions { DebounceSeconds = 1 });
        ContentSnapshot content = ReplicationTestKit.NewContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);

        EntityKey firstKey = new(Guid.Parse("c3000000-0000-4000-8000-000000000001"));
        EntityKey secondKey = new(Guid.Parse("c3000000-0000-4000-8000-000000000002"));
        CharacterRecord firstRecord = TestData.Character(
            "Alice",
            characterId: Guid.Parse("d3000000-0000-4000-8000-000000000001"));
        CharacterRecord secondRecord = TestData.Character(
            "Bruno",
            characterId: Guid.Parse("d3000000-0000-4000-8000-000000000002"));
        persistence.Roster.BindCharacter(firstKey, firstRecord);
        persistence.Roster.BindCharacter(secondKey, secondRecord);

        var swapped = InventoryState.Empty.WithSlot(0, new ItemStack(ReplicationTestKit.ItemId, 5));
        var firstEntry = new TradeJournalEntry(
            new TradeId(1),
            Tick.Zero,
            firstKey,
            secondKey,
            InventoryState.Empty,
            swapped);
        var secondEntry = new TradeJournalEntry(
            new TradeId(2),
            Tick.Zero,
            secondKey,
            firstKey,
            swapped,
            InventoryState.Empty);

        var order = new List<string>();
        var snapshots = new RecordingBaselineService();
        var plan = ZoneTickPlan.Create(
            zone,
            [SystemDescriptor.FromInstance(new RecordTradesSystem(persistence, firstEntry, secondEntry))]);
        var pipeline = NewPipeline(
            new RecordingIngressStep(order),
            new ZoneTickRegistry([plan]),
            NoGlobalDomainStep.Instance,
            snapshots,
            new FakeContentReadiness(content),
            persistence,
            new RecordingReplicationStep(order),
            new RecordingFanOutStep(order));

        TickResult result = pipeline.Execute(Tick.Zero);

        Assert.Equal(1, result.ZonesFaulted);
        Assert.Equal(0, result.ZonesTicked);
        Assert.Equal(0, worker.TradeAttempts);
        Assert.Empty(worker.Trades);
        Assert.Equal(0, persistence.Scheduler.Queue.Count);
        Assert.Null(zone.Changes.Latest);
        Assert.False(zone.IsTickOpen);
        Assert.False(snapshots.HasBaseline(zone.Id));
        Assert.DoesNotContain("replication", order);
        Assert.DoesNotContain("fanout", order);

        // The aborted tick left both characters' durable state untouched: a disconnect drain writes the
        // original inventory, not either staged trade.
        var spawn = CharacterStateMapper.ToSpawn(firstRecord, firstKey, accessLevel: 0);
        Assert.True(spawn.IsSuccess, spawn.IsFailure ? spawn.Error.Code : string.Empty);
        var session = CharacterStateMapper.ToSnapshot(spawn.Value);
        Assert.True(persistence.RequestSave(session, CharacterSavePriority.Disconnect));

        var pumped = persistence.Pump(Tick.Zero.Next);

        Assert.Equal(1, pumped.Enqueued);
        CharacterRecord written = Assert.Single(worker.Enqueued);
        Assert.Equal(firstRecord.State.Inventory.Length, written.State.Inventory.Length);
        Assert.Equal(firstRecord.State.Inventory[0], written.State.Inventory[0]);
    }

    [Fact]
    public void Pipeline_EndTickFailureLeavesNoDurableEffects()
    {
        var worker = new RecordingPersistenceWorker();
        var persistence = new TickCharacterPersistence(
            worker,
            ThirtyHertz,
            new TickPersistenceOptions { DebounceSeconds = 1 });
        ContentSnapshot content = ReplicationTestKit.NewContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        EntityHandle player = AddSnapshotPlayer(zone, 10, 10, "Alice");

        EntityKey firstKey = zone.World.Entities.Key(player);
        EntityKey secondKey = new(Guid.Parse("c4000000-0000-4000-8000-000000000002"));
        CharacterRecord firstRecord = TestData.Character(
            "Alice",
            characterId: Guid.Parse("d4000000-0000-4000-8000-000000000001"));
        CharacterRecord secondRecord = TestData.Character(
            "Bruno",
            characterId: Guid.Parse("d4000000-0000-4000-8000-000000000002"));
        persistence.Roster.BindCharacter(firstKey, firstRecord);
        persistence.Roster.BindCharacter(secondKey, secondRecord);

        var entry = new TradeJournalEntry(
            new TradeId(1),
            Tick.Zero,
            firstKey,
            secondKey,
            InventoryState.Empty,
            InventoryState.Empty);

        var order = new List<string>();
        var snapshots = new RecordingBaselineService();
        var logger = new RecordingLogger<ServerTickPipeline>();
        var plan = ZoneTickPlan.Create(
            zone,
            [
                SystemDescriptor.FromInstance(new RecordTradeSystem(persistence, entry)),
                SystemDescriptor.FromInstance(new CharacterSnapshotSystem(persistence)),
            ]);

        // The journal already consumed tick zero, so EndTick rejects the duplicate frame after both the
        // trade and the snapshot were staged.
        zone.Changes.Commit(new ReplicationFrame(Tick.Zero, [], []));

        var pipeline = NewPipeline(
            new RecordingIngressStep(order),
            new ZoneTickRegistry([plan]),
            NoGlobalDomainStep.Instance,
            snapshots,
            new FakeContentReadiness(content),
            persistence,
            new RecordingReplicationStep(order),
            new RecordingFanOutStep(order),
            logger);

        TickResult result = pipeline.Execute(Tick.Zero);

        Assert.Equal(1, result.ZonesFaulted);
        Assert.Equal(0, result.ZonesTicked);
        Assert.Empty(worker.Enqueued);
        Assert.Empty(worker.Trades);
        Assert.Equal(0, persistence.Scheduler.Queue.Count);
        Assert.False(snapshots.HasBaseline(zone.Id));
        Assert.DoesNotContain("replication", order);
        Assert.DoesNotContain("fanout", order);
        Assert.False(zone.IsTickOpen);

        string message = Assert.Single(logger.Messages);
        Assert.Contains(nameof(ZoneState.EndTick), message, StringComparison.Ordinal);
        Assert.DoesNotContain("unknown", message, StringComparison.Ordinal);

        // The staged snapshot's simulated vitals were discarded; the disconnect drain writes the original.
        var spawn = CharacterStateMapper.ToSpawn(firstRecord, firstKey, accessLevel: 0);
        Assert.True(spawn.IsSuccess, spawn.IsFailure ? spawn.Error.Code : string.Empty);
        var session = CharacterStateMapper.ToSnapshot(spawn.Value);
        Assert.True(persistence.RequestSave(session, CharacterSavePriority.Disconnect));

        var pumped = persistence.Pump(Tick.Zero.Next);

        Assert.Equal(1, pumped.Enqueued);
        CharacterRecord written = Assert.Single(worker.Enqueued);
        Assert.Equal(firstRecord.State.Vitals.Hp, written.State.Vitals.Hp);
    }

    [Fact]
    public void Pipeline_GlobalDomainFaultIsReportedWithoutStoppingPersistence()
    {
        var persistence = new RecordingPersistenceStep(new List<string>());

        var pipeline = NewPipeline(
            new RecordingIngressStep(new List<string>()),
            new ZoneTickRegistry([TickTestKit.NewPlan()]),
            new ThrowingGlobalDomainStep(),
            new RecordingBaselineService(),
            new FakeContentReadiness(TickTestKit.NewContent()),
            persistence);

        var result = pipeline.Execute(Tick.Zero);

        Assert.True(result.GlobalDomainFaulted);
        Assert.Equal(1, persistence.Pumps);
    }

    [Fact]
    public void Pipeline_PropagatesADegradedPersistenceBoundary()
    {
        var persistence = new RecordingPersistenceStep(new List<string>()) { Degraded = true };

        var pipeline = NewPipeline(
            new RecordingIngressStep(new List<string>()),
            new ZoneTickRegistry([TickTestKit.NewPlan()]),
            NoGlobalDomainStep.Instance,
            new RecordingBaselineService(),
            new FakeContentReadiness(TickTestKit.NewContent()),
            persistence);

        var result = pipeline.Execute(Tick.Zero);

        Assert.True(result.PersistenceDegraded);
        Assert.Equal(1, persistence.Pumps);
    }

    [Fact]
    public void Pipeline_StateHashIsStableAcrossIdenticalRuns()
    {
        var first = NewRunningPipeline();
        var second = NewRunningPipeline();

        var firstHashes = new List<ulong>();
        var secondHashes = new List<ulong>();

        for (var tick = 0; tick < 5; tick++)
        {
            firstHashes.Add(first.Execute(new Tick(tick)).StateHash);
            secondHashes.Add(second.Execute(new Tick(tick)).StateHash);
        }

        Assert.Equal(firstHashes, secondHashes);
        Assert.True(firstHashes.Distinct().Count() > 1);
    }

    private static ServerTickPipeline NewRunningPipeline()
    {
        var zone = TickTestKit.NewZone(TickTestKit.ZoneA);
        TickTestKit.AddPlayer(zone, 1);
        TickTestKit.AddPlayer(zone, 2);
        var plan = ZoneTickPlan.Create(zone, [SystemDescriptor.FromInstance(new MovingSystem())]);

        return NewPipeline(
            new RecordingIngressStep(new List<string>()),
            new ZoneTickRegistry([plan]),
            NoGlobalDomainStep.Instance,
            new RecordingBaselineService(),
            new FakeContentReadiness(TickTestKit.NewContent()),
            new RecordingPersistenceStep(new List<string>()));
    }

    private static ServerTickPipeline NewPipeline(
        ICommandIngressStep ingress,
        IZoneTickSource zones,
        IGlobalDomainStep global,
        ISnapshotService snapshots,
        IContentReadiness content,
        IPersistenceTickStep persistence,
        IReplicationTickStep? replication = null,
        IEventFanOutStep? fanOut = null,
        ILogger<ServerTickPipeline>? logger = null) =>
        new(
            ingress,
            zones,
            global,
            snapshots,
            content,
            persistence,
            ThirtyHertz,
            logger,
            replication: replication,
            fanOut: fanOut);

    private static EntityHandle AddSnapshotPlayer(ZoneState zone, int x, int y, string name)
    {
        EntityHandle player = ReplicationTestKit.NewPlayer(zone, x, y, name);
        _ = zone.World.Add(player, default(QuestLog));
        using (var write = zone.World.Write<PlayerProfile>(player))
        {
            write.Value = write.Value with { Class = TestData.ClassId };
        }

        return player;
    }

    [System(Phase = SystemPhase.Simulation)]
    private sealed class RecordingSystem : ISystem
    {
        private readonly List<string> _order;

        public RecordingSystem(List<string> order) => _order = order;

        public void Execute(in SystemContext context) => _order.Add("zone");
    }

    [System(Phase = SystemPhase.Simulation)]
    private sealed class ZoneOrderSystem : ISystem
    {
        private readonly List<string> _order;
        private readonly string _name;

        public ZoneOrderSystem(List<string> order, string name)
        {
            _order = order;
            _name = name;
        }

        public void Execute(in SystemContext context) => _order.Add(_name);
    }

    [System(Phase = SystemPhase.Simulation)]
    private sealed class StagingThenThrowingSystem : ISystem
    {
        public void Execute(in SystemContext context)
        {
            context.Commands?.Add(new TickProbe(2));
            context.Events?.Emit(new TickProbe(3));
            context.Structural?.Spawn(new SpawnEntityCommand(TickTestKit.Key(9)));

            throw new InvalidOperationException("The staging test system failed on purpose.");
        }
    }

    private sealed class RecordingIngressStep : ICommandIngressStep
    {
        private readonly List<string> _order;

        public RecordingIngressStep(List<string> order) => _order = order;

        public Action<Tick>? OnDrain { get; init; }

        public IngressResult Drain(Tick tick)
        {
            _order.Add("ingress");
            OnDrain?.Invoke(tick);
            return new IngressResult(tick, 0, 0, 0, 0, 0);
        }
    }

    private sealed class RecordingGlobalDomainStep : IGlobalDomainStep
    {
        private readonly List<string> _order;

        public RecordingGlobalDomainStep(List<string> order) => _order = order;

        public void Execute(in GlobalDomainContext context) => _order.Add("global");
    }

    private sealed class ThrowingGlobalDomainStep : IGlobalDomainStep
    {
        public void Execute(in GlobalDomainContext context) =>
            throw new InvalidOperationException("The global domain failed on purpose.");
    }

    [Fact]
    public void Pipeline_FansFactsOutAfterReplicationAndBeforeThePersistencePump()
    {
        var order = new List<string>();
        var zone = TickTestKit.NewZone(TickTestKit.ZoneA);
        var plan = ZoneTickPlan.Create(
            zone,
            [SystemDescriptor.FromInstance(new FactEmittingSystem(order))],
            Captured());

        var pipeline = NewPipeline(
            new RecordingIngressStep(order),
            new ZoneTickRegistry([plan]),
            new RecordingGlobalDomainStep(order),
            new RecordingBaselineService(),
            new FakeContentReadiness(TickTestKit.NewContent()),
            new RecordingPersistenceStep(order),
            new RecordingReplicationStep(order),
            new RecordingFanOutStep(order));

        TickResult result = pipeline.Execute(Tick.Zero);

        // The facts are drained after the replication pass refreshed the observer state, and before the
        // global domain and the persistence pump run.
        Assert.Equal(
            ["persistence:tick", "ingress", "zone", "replication", "fanout", "global", "persistence"],
            order);
        Assert.Equal(1, result.EventsConsumed);
        Assert.Equal(0, result.EventsDropped);
        Assert.False(result.FanOutFaulted);
    }

    /// <summary>Records that replication ran, in order.</summary>
    private sealed class RecordingReplicationStep(List<string> order) : IReplicationTickStep
    {
        public void Replicate(ZoneTickPlan plan, Tick tick) => order.Add("replication");
    }

    /// <summary>Records that the fan-out ran and reports the batch it drained.</summary>
    private sealed class RecordingFanOutStep(List<string> order) : IEventFanOutStep
    {
        public EventFanOutResult FanOut(ZoneTickPlan plan, Tick tick)
        {
            order.Add("fanout");

            TickEventAccumulator? batch = plan.EventBatch;
            return new EventFanOutResult(batch?.Count ?? 0, batch?.DroppedCount ?? 0, false);
        }
    }

    /// <summary>Emits one event fact in the simulation phase and records that it ran.</summary>
    [System(Phase = SystemPhase.Simulation)]
    private sealed class FactEmittingSystem(List<string> order) : ISystem
    {
        public void Execute(in SystemContext context)
        {
            order.Add("zone");

            context.Events?.Emit(new LevelUpEvent(EntityHandle.None, 2, context.Tick.Tick));
        }
    }

    private sealed class ThrowingReplicationStep : IReplicationTickStep
    {
        public void Replicate(ZoneTickPlan plan, Tick tick) =>
            throw new InvalidOperationException("The replication encoder failed on purpose.");
    }

    /// <summary>Throws after the snapshot system of the persistence phase staged its snapshot.</summary>
    [System(Phase = SystemPhase.Persistence, After = [typeof(CharacterSnapshotSystem)])]
    private sealed class ThrowingAfterSnapshotSystem : ISystem
    {
        public void Execute(in SystemContext context) =>
            throw new InvalidOperationException("The persistence phase failed after staging a snapshot.");
    }

    /// <summary>Changes the world and then throws, leaving a half-applied faulted tick.</summary>
    [System(Phase = SystemPhase.Simulation, Writes = [typeof(Position)])]
    private sealed class MutateThenThrowSystem : ISystem
    {
        public void Execute(in SystemContext context)
        {
            foreach (var handle in context.World.Query<Position>())
            {
                using var writer = context.World.Write<Position>(handle);
                writer.Value = writer.Value with { Facing = Direction.Up };
            }

            throw new InvalidOperationException("The test system failed after mutating the world on purpose.");
        }
    }

    /// <summary>Stages a trade record that is committed when the zone tick commits.</summary>
    [System(Phase = SystemPhase.Simulation)]
    private sealed class RecordTradeSystem(
        TickCharacterPersistence persistence,
        TradeJournalEntry entry) : ISystem
    {
        public void Execute(in SystemContext context)
        {
            if (!persistence.Trades.TryRecord(entry))
            {
                throw new InvalidOperationException("The trade record was not staged.");
            }
        }
    }

    /// <summary>Stages two trade records in one tick.</summary>
    [System(Phase = SystemPhase.Simulation)]
    private sealed class RecordTradesSystem(
        TickCharacterPersistence persistence,
        TradeJournalEntry first,
        TradeJournalEntry second) : ISystem
    {
        public void Execute(in SystemContext context)
        {
            if (!persistence.Trades.TryRecord(first) || !persistence.Trades.TryRecord(second))
            {
                throw new InvalidOperationException("A trade record was not staged.");
            }
        }
    }

    /// <summary>Stages a trade record and then throws, so the zone tick faults after the journal call.</summary>
    [System(Phase = SystemPhase.Simulation)]
    private sealed class RecordTradeThenThrowSystem(
        TickCharacterPersistence persistence,
        TradeJournalEntry entry) : ISystem
    {
        public void Execute(in SystemContext context)
        {
            if (!persistence.Trades.TryRecord(entry))
            {
                throw new InvalidOperationException("The trade record was not staged.");
            }

            throw new InvalidOperationException("The zone faulted after staging a trade record.");
        }
    }

    /// <summary>Records the durable handovers the persistence boundary makes.</summary>
    private sealed class RecordingPersistenceWorker : ICharacterPersistenceWorker
    {
        public List<CharacterRecord> Enqueued { get; } = [];

        public List<(CharacterRecord First, CharacterRecord Second, string Json)> Trades { get; } = [];

        public bool AcceptTrades { get; set; } = true;

        public int MaxTrades { get; init; } = int.MaxValue;

        public int TradeAttempts { get; private set; }

        public int SavedCount => Enqueued.Count;

        public int FailedCount { get; private set; }

        public Task RunAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public bool TryEnqueue(CharacterRecord record, bool disconnectPriority)
        {
            Enqueued.Add(record);
            return true;
        }

        public bool HasPending(Guid characterId) => false;

        public bool CanEnqueueTrades(int count) => AcceptTrades && count <= MaxTrades;

        public bool TryEnqueueJointSave(
            CharacterRecord first,
            CharacterRecord second,
            string changeType,
            string changeJson,
            Guid changeId,
        System.Collections.Immutable.ImmutableArray<CryBits.Persistence.Models.ItemHistoryRecord> history = default)
        {
            TradeAttempts++;

            if (!AcceptTrades)
            {
                return false;
            }

            Trades.Add((first, second, changeJson));
            return true;
        }

        public bool IsJointSavePending(Guid changeId) => false;

        public Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }

    /// <summary>Captures the formatted log messages of one category.</summary>
    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }
    }

    private sealed class RecordingPersistenceStep : IPersistenceTickStep
    {
        private readonly List<string> _order;

        public RecordingPersistenceStep(List<string> order) => _order = order;

        public int Pumps { get; private set; }

        public Tick LastBeginTick { get; private set; } = new(-1);

        public bool Degraded { get; init; }

        public bool IsDegraded => Degraded;

        public void BeginTick(Tick tick)
        {
            LastBeginTick = tick;
            if (tick.Value == 0)
            {
                _order.Add("persistence:tick");
            }
        }

        public PersistencePumpResult Pump(Tick tick)
        {
            _order.Add("persistence");
            Pumps++;
            return new PersistencePumpResult(0, 0, 0, Degraded);
        }
    }

    private sealed class RecordingBaselineService : ISnapshotService
    {
        public bool ThrowOnMark { get; init; }

        public List<ZoneId> Marked { get; } = [];

        public bool HasBaseline(ZoneId zone) => Marked.Contains(zone);

        public void MarkBaseline(ZoneId zone)
        {
            if (ThrowOnMark)
            {
                throw new InvalidOperationException("The baseline seam failed on purpose.");
            }

            Marked.Add(zone);
        }

        public ValueTask DrainAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public void Release(ZoneId zone) => Marked.Remove(zone);
    }

    private sealed class RecordingSnapshotDiagnostics : ICharacterSnapshotDiagnostics
    {
        public int Rejected { get; private set; }

        public void MissingRequiredComponent(EntityKey key, EntityHandle handle, ZoneId zone, ushort componentId)
        {
        }

        public void SnapshotRejected(EntityKey key, EntityHandle handle, ZoneId zone) => Rejected++;

        public void TrackingExhausted(EntityKey key, EntityHandle handle, ZoneId zone)
        {
        }
    }

    private sealed class FakeContentReadiness : IContentReadiness
    {
        public FakeContentReadiness(ContentSnapshot? snapshot) => Snapshot = snapshot;

        public bool IsContentReady { get; init; } = true;

        public ContentRevision LiveRevision { get; init; }

        public ContentRevision ContentRevision => LiveRevision.IsEmpty
            ? Snapshot?.Revision ?? ContentRevision.Empty
            : LiveRevision;

        public ContentSnapshot? Snapshot { get; }
    }
}
