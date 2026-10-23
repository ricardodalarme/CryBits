using CryBits.Content.Catalogs;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Simulation.Tests.Scheduling;

/// <summary>
/// Verifies the scheduler: fixed phase order, plan order, cadence, and single-phase execution.
/// </summary>
public sealed class SystemSchedulerTests
{
    /// <summary>The base of a system that records its own type name on every run.</summary>
    private abstract class RecordingSystem(List<string> log) : ISystem
    {
        /// <summary>The shared execution log.</summary>
        protected List<string> Log { get; } = log;

        /// <inheritdoc />
        public void Execute(in SystemContext context) => Log.Add(GetType().Name);
    }

    /// <summary>The ingress-phase recorder.</summary>
    [System(Phase = SystemPhase.Ingress)]
    private sealed class ZuluIngress(List<string> log) : RecordingSystem(log)
    {
    }

    /// <summary>The pre-simulation-phase recorder.</summary>
    [System(Phase = SystemPhase.PreSimulation)]
    private sealed class YankeePre(List<string> log) : RecordingSystem(log)
    {
    }

    /// <summary>The simulation-phase recorder.</summary>
    [System(Phase = SystemPhase.Simulation)]
    private sealed class XraySim(List<string> log) : RecordingSystem(log)
    {
    }

    /// <summary>The post-simulation-phase recorder.</summary>
    [System(Phase = SystemPhase.PostSimulation)]
    private sealed class WhiskeyPost(List<string> log) : RecordingSystem(log)
    {
    }

    /// <summary>The global-domain-phase recorder.</summary>
    [System(Phase = SystemPhase.GlobalDomain)]
    private sealed class VictorGlobal(List<string> log) : RecordingSystem(log)
    {
    }

    /// <summary>The replication-phase recorder.</summary>
    [System(Phase = SystemPhase.Replication)]
    private sealed class UniformReplication(List<string> log) : RecordingSystem(log)
    {
    }

    /// <summary>The persistence-phase recorder.</summary>
    [System(Phase = SystemPhase.Persistence)]
    private sealed class TangoPersistence(List<string> log) : RecordingSystem(log)
    {
    }

    /// <summary>A simulation system named so that name order would run it after the replication stub.</summary>
    [System(Phase = SystemPhase.Simulation)]
    private sealed class ZuluSimulation(List<string> log) : RecordingSystem(log)
    {
    }

    /// <summary>A simulation system declared to run after another system of the same phase.</summary>
    [System(Phase = SystemPhase.Simulation, After = [typeof(ZuluSimulation)])]
    private sealed class MikeSecond(List<string> log) : RecordingSystem(log)
    {
    }

    /// <summary>A replication system named so that name order would run it before the simulation system.</summary>
    [System(Phase = SystemPhase.Replication)]
    private sealed class AlphaReplication(List<string> log) : RecordingSystem(log)
    {
    }

    /// <summary>A system that records which tick it was called with.</summary>
    [System(Phase = SystemPhase.Simulation)]
    private sealed class TickRecorder : ISystem
    {
        private readonly List<long> _ticks;

        internal TickRecorder(List<long> ticks) => _ticks = ticks;

        /// <inheritdoc />
        public void Execute(in SystemContext context) => _ticks.Add(context.Tick.Tick.Value);
    }

    /// <summary>A system that captures the context it received.</summary>
    [System(Phase = SystemPhase.Simulation)]
    private sealed class ContextProbe : ISystem
    {
        /// <summary>The tick number of the last run.</summary>
        internal long Tick { get; private set; } = -1;

        /// <summary>The world of the last run.</summary>
        internal World? World { get; private set; }

        /// <summary>The content snapshot of the last run.</summary>
        internal ContentSnapshot? Content { get; private set; }

        /// <inheritdoc />
        public void Execute(in SystemContext context)
        {
            Tick = context.Tick.Tick.Value;
            World = context.World;
            Content = context.Content;
        }
    }

    /// <summary>An every-two-ticks recorder.</summary>
    [System(Phase = SystemPhase.Simulation, Cadence = 2)]
    private sealed class EvenTicks(List<long> ticks) : ISystem
    {
        /// <inheritdoc />
        public void Execute(in SystemContext context) => ticks.Add(context.Tick.Tick.Value);
    }

    /// <summary>An every-three-ticks recorder.</summary>
    [System(Phase = SystemPhase.Simulation, Cadence = 3)]
    private sealed class ThirdTicks(List<long> ticks) : ISystem
    {
        /// <inheritdoc />
        public void Execute(in SystemContext context) => ticks.Add(context.Tick.Tick.Value);
    }

    /// <summary>The world every graph of one test is bound to.</summary>
    private readonly World _world = SchedulingTestKit.NewWorld();

    /// <summary>Builds a graph over the world this test owns.</summary>
    private SystemGraph Build(params SystemDescriptor[] descriptors) =>
        SystemGraph.Build(_world.Components, descriptors);

    /// <summary>Runs one tick of a graph against the world it was built for.</summary>
    private void Run(SystemGraph graph, long tick) =>
        graph.Execute(SchedulingTestKit.NewContext(_world, tick));

    /// <summary>Records the boundary callbacks of one execute.</summary>
    private sealed class RecordingBoundary : ISystemPhaseBoundary
    {
        /// <summary>The entering and completed callbacks, in invocation order.</summary>
        internal List<string> Events { get; } = [];

        /// <inheritdoc />
        public void OnPhaseEntering(SystemPhase phase) => Events.Add($"enter:{phase}");

        /// <inheritdoc />
        public void OnPhaseCompleted(SystemPhase phase, in SystemContext context) =>
            Events.Add($"complete:{phase}");
    }

    /// <summary>All seven phases run, once each, in the fixed phase order.</summary>
    [Fact]
    public void Execute_runs_phases_in_the_fixed_order()
    {
        var log = new List<string>();
        var graph = Build(
            SystemDescriptor.FromInstance(new TangoPersistence(log)),
            SystemDescriptor.FromInstance(new UniformReplication(log)),
            SystemDescriptor.FromInstance(new VictorGlobal(log)),
            SystemDescriptor.FromInstance(new WhiskeyPost(log)),
            SystemDescriptor.FromInstance(new XraySim(log)),
            SystemDescriptor.FromInstance(new YankeePre(log)),
            SystemDescriptor.FromInstance(new ZuluIngress(log)));

        Run(graph, 0);

        Assert.Equal(
            [
                nameof(ZuluIngress),
                nameof(YankeePre),
                nameof(XraySim),
                nameof(WhiskeyPost),
                nameof(VictorGlobal),
                nameof(UniformReplication),
                nameof(TangoPersistence),
            ],
            log);
    }

    /// <summary>
    /// A later phase runs after an earlier one even when the later system sorts first by name, so the
    /// scheduler never reorders across a phase boundary.
    /// </summary>
    [Fact]
    public void The_phase_boundary_is_never_reordered()
    {
        var log = new List<string>();
        var graph = Build(
            SystemDescriptor.FromInstance(new AlphaReplication(log)),
            SystemDescriptor.FromInstance(new ZuluSimulation(log)));

        Run(graph, 0);

        Assert.Equal([nameof(ZuluSimulation), nameof(AlphaReplication)], log);
    }

    /// <summary>A chain inside one phase executes in constraint order, not registration order.</summary>
    [Fact]
    public void Within_a_phase_the_plan_order_is_the_execution_order()
    {
        var log = new List<string>();
        var graph = Build(
            new SystemDescriptor(new MikeSecond(log), after: [typeof(ZuluSimulation)]),
            SystemDescriptor.FromInstance(new ZuluSimulation(log)));

        Run(graph, 0);

        Assert.Equal([nameof(ZuluSimulation), nameof(MikeSecond)], log);
    }
    /// <summary>The every-tick cadence runs on every tick, including tick zero.</summary>
    [Fact]
    public void EveryTick_runs_on_every_tick()
    {
        var ticks = new List<long>();
        var graph = Build(SystemDescriptor.FromInstance(new TickRecorder(ticks)));

        for (var tick = 0; tick <= 3; tick++)
        {
            Run(graph, tick);
        }

        Assert.Equal([0L, 1L, 2L, 3L], ticks);
    }

    /// <summary>An every-two cadence runs on ticks 0, 2, 4, and 6.</summary>
    [Fact]
    public void Every_two_ticks_runs_including_tick_zero()
    {
        var ticks = new List<long>();
        var graph = Build(SystemDescriptor.FromInstance(new EvenTicks(ticks)));

        for (var tick = 0; tick <= 6; tick++)
        {
            Run(graph, tick);
        }

        Assert.Equal([0L, 2L, 4L, 6L], ticks);
    }

    /// <summary>An every-three cadence runs on ticks 0, 3, and 6.</summary>
    [Fact]
    public void Every_three_ticks_runs_including_tick_zero()
    {
        var ticks = new List<long>();
        var graph = Build(SystemDescriptor.FromInstance(new ThirdTicks(ticks)));

        for (var tick = 0; tick <= 6; tick++)
        {
            Run(graph, tick);
        }

        Assert.Equal([0L, 3L, 6L], ticks);
    }

    /// <summary>ExecutePhase runs the systems of one phase and no others.</summary>
    [Fact]
    public void ExecutePhase_runs_only_the_requested_phase()
    {
        var log = new List<string>();
        var graph = Build(
            SystemDescriptor.FromInstance(new ZuluIngress(log)),
            SystemDescriptor.FromInstance(new XraySim(log)),
            SystemDescriptor.FromInstance(new TangoPersistence(log)));

        var context = SchedulingTestKit.NewContext(_world, 0);
        graph.ExecutePhase(SystemPhase.Simulation, context);

        Assert.Equal([nameof(XraySim)], log);
    }

    /// <summary>A phase value outside the defined order has no plan to run.</summary>
    [Fact]
    public void ExecutePhase_rejects_an_undefined_phase()
    {
        var graph = Build();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            var context = SchedulingTestKit.NewContext(_world, 0);
            graph.ExecutePhase((SystemPhase)42, context);
        });
    }

    /// <summary>A system reads the tick, world, and content snapshot from the context.</summary>
    [Fact]
    public void A_system_reads_the_tick_context()
    {
        var probe = new ContextProbe();
        var graph = Build(SystemDescriptor.FromInstance(probe));

        var context = SchedulingTestKit.NewContext(_world, 9);
        graph.Execute(context);

        Assert.Equal(9, probe.Tick);
        Assert.Same(_world, probe.World);
        Assert.Same(SchedulingTestKit.Content, probe.Content);
    }

    /// <summary>
    /// The boundary is called once before and once after every phase, in the fixed phase order, including
    /// phases with no systems.
    /// </summary>
    [Fact]
    public void Execute_calls_the_boundary_once_per_phase_in_fixed_order()
    {
        var log = new List<string>();
        var boundary = new RecordingBoundary();
        var graph = SystemGraph.Build(
            _world.Components,
            [
                SystemDescriptor.FromInstance(new ZuluIngress(log)),
                SystemDescriptor.FromInstance(new XraySim(log)),
                SystemDescriptor.FromInstance(new TangoPersistence(log)),
            ],
            boundary);

        Run(graph, 0);

        string[] expected =
        [
            "enter:Ingress",
            "complete:Ingress",
            "enter:PreSimulation",
            "complete:PreSimulation",
            "enter:Simulation",
            "complete:Simulation",
            "enter:PostSimulation",
            "complete:PostSimulation",
            "enter:GlobalDomain",
            "complete:GlobalDomain",
            "enter:Replication",
            "complete:Replication",
            "enter:Persistence",
            "complete:Persistence",
        ];

        Assert.Equal(expected, boundary.Events);
        Assert.Equal([nameof(ZuluIngress), nameof(XraySim), nameof(TangoPersistence)], log);
    }

    /// <summary>ExecutePhase calls the boundary for the requested phase only.</summary>
    [Fact]
    public void ExecutePhase_calls_the_boundary_for_that_phase_only()
    {
        var log = new List<string>();
        var boundary = new RecordingBoundary();
        var graph = SystemGraph.Build(
            _world.Components,
            [
                SystemDescriptor.FromInstance(new ZuluIngress(log)),
                SystemDescriptor.FromInstance(new XraySim(log)),
                SystemDescriptor.FromInstance(new TangoPersistence(log)),
            ],
            boundary);

        graph.ExecutePhase(SystemPhase.Simulation, SchedulingTestKit.NewContext(_world, 0));

        Assert.Equal(["enter:Simulation", "complete:Simulation"], boundary.Events);
        Assert.Equal([nameof(XraySim)], log);
    }

    /// <summary>A graph built for one world refuses another world's context.</summary>
    [Fact]
    public void Execute_rejects_a_context_from_another_world()
    {
        var graph = Build();
        var otherWorld = SchedulingTestKit.NewWorld();

        Assert.Throws<InvalidOperationException>(
            () => graph.Execute(SchedulingTestKit.NewContext(otherWorld, 0)));

        Assert.Throws<InvalidOperationException>(
            () => graph.ExecutePhase(SystemPhase.Simulation, SchedulingTestKit.NewContext(otherWorld, 0)));
    }

    /// <summary>Running an empty graph is a no-op and never touches the world.</summary>
    [Fact]
    public void Execute_on_an_empty_graph_is_a_no_op()
    {
        var graph = Build();
        var before = _world.Tick;

        graph.Execute(SchedulingTestKit.NewContext(_world, 0));

        Assert.Equal(before, _world.Tick);
        Assert.Empty(graph.Systems);
    }
}
