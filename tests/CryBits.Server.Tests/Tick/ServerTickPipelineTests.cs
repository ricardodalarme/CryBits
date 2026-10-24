using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Server.Ingress;
using CryBits.Server.Snapshots;
using CryBits.Server.Ticking;
using CryBits.Server.World;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Tests.Ticking;

public sealed class ServerTickPipelineTests
{
    private static readonly TickRate ThirtyHertz = new(30);

    [Fact]
    public void Pipeline_RunsIngressZonesGlobalDomainPersistenceAndBaseline()
    {
        var order = new List<string>();
        var zone = TickTestKit.NewZone(TickTestKit.ZoneA);
        var plan = ZoneTickPlan.Create(zone, [SystemDescriptor.FromInstance(new RecordingSystem(order))]);
        var snapshots = new RecordingSnapshotService();
        var persistence = new RecordingPersistenceStep(order);
        var pipeline = NewPipeline(
            new RecordingIngressStep(order),
            new ZoneTickRegistry([plan]),
            new RecordingGlobalDomainStep(order),
            snapshots,
            new FakeContentReadiness(TickTestKit.NewContent()),
            persistence);

        var result = pipeline.Execute(Tick.Zero);

        Assert.Equal(["ingress", "zone", "global", "persistence"], order);
        Assert.Equal(1, result.ZonesTicked);
        Assert.False(result.IsFaulted);
        Assert.True(snapshots.HasBaseline(zone.Id));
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
            new RecordingSnapshotService(),
            new FakeContentReadiness(TickTestKit.NewContent()),
            new RecordingPersistenceStep(new List<string>()));

        pipeline.Execute(Tick.Zero);

        Assert.Equal(1, counter.Executions);
        Assert.Equal(1, counter.SeenCommands);
        Assert.Equal(0, plan.Boundary.Commands.Get<TickProbe>().Length);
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
            new RecordingSnapshotService(),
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
            new RecordingSnapshotService(),
            new FakeContentReadiness(null),
            new RecordingPersistenceStep(new List<string>()));

        var result = pipeline.Execute(Tick.Zero);

        Assert.Equal(0, result.ZonesTicked);
        Assert.Equal(0, counter.Executions);
        Assert.Equal(0, plan.Boundary.Commands.Get<TickProbe>().Length);
        Assert.False(zone.IsTickOpen);
    }

    [Fact]
    public void Pipeline_GlobalDomainFaultIsReportedWithoutStoppingPersistence()
    {
        var persistence = new RecordingPersistenceStep(new List<string>());

        var pipeline = NewPipeline(
            new RecordingIngressStep(new List<string>()),
            new ZoneTickRegistry([TickTestKit.NewPlan()]),
            new ThrowingGlobalDomainStep(),
            new RecordingSnapshotService(),
            new FakeContentReadiness(TickTestKit.NewContent()),
            persistence);

        var result = pipeline.Execute(Tick.Zero);

        Assert.True(result.GlobalDomainFaulted);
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
            new RecordingSnapshotService(),
            new FakeContentReadiness(TickTestKit.NewContent()),
            new RecordingPersistenceStep(new List<string>()));
    }

    private static ServerTickPipeline NewPipeline(
        ICommandIngressStep ingress,
        IZoneTickSource zones,
        IGlobalDomainStep global,
        ISnapshotService snapshots,
        IContentReadiness content,
        IPersistenceTickStep persistence) =>
        new(ingress, zones, global, snapshots, content, persistence, ThirtyHertz);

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

    [System(Phase = SystemPhase.Simulation)]
    private sealed class RecordingSystem : ISystem
    {
        private readonly List<string> _order;

        public RecordingSystem(List<string> order) => _order = order;

        public void Execute(in SystemContext context) => _order.Add("zone");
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

    private sealed class RecordingPersistenceStep : IPersistenceTickStep
    {
        private readonly List<string> _order;

        public RecordingPersistenceStep(List<string> order) => _order = order;

        public int Pumps { get; private set; }

        public bool IsDegraded => false;

        public PersistencePumpResult Pump(Tick tick)
        {
            _order.Add("persistence");
            Pumps++;
            return new PersistencePumpResult(0, 0, 0, false);
        }
    }

    private sealed class FakeContentReadiness : IContentReadiness
    {
        public FakeContentReadiness(ContentSnapshot? snapshot) => Snapshot = snapshot;

        public bool IsContentReady => Snapshot is not null;

        public ContentRevision ContentRevision => Snapshot?.Revision ?? ContentRevision.Empty;

        public ContentSnapshot? Snapshot { get; }
    }
}
