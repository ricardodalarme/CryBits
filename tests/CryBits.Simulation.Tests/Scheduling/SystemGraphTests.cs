using CryBits.Simulation.Scheduling;

namespace CryBits.Simulation.Tests.Scheduling;

/// <summary>
/// Verifies the graph build rules: deterministic plan order, cycles, ambiguous writers, unknown
/// components, cross-phase ordering, and duplicate systems.
/// </summary>
public sealed class SystemGraphTests
{
    /// <summary>The base of a system that does nothing; only its declaration matters to the graph.</summary>
    private abstract class NoOpSystem : ISystem
    {
        /// <inheritdoc />
        public void Execute(in SystemContext context)
        {
        }
    }

    /// <summary>The head of the ordering chain, named so name order disagrees with chain order.</summary>
    [System(Phase = SystemPhase.Simulation)]
    private sealed class ZuluFirst : NoOpSystem
    {
    }

    /// <summary>The middle of the ordering chain.</summary>
    [System(Phase = SystemPhase.Simulation, After = [typeof(ZuluFirst)])]
    private sealed class MikeSecond : NoOpSystem
    {
    }

    /// <summary>The tail of the ordering chain.</summary>
    [System(Phase = SystemPhase.Simulation, After = [typeof(MikeSecond)])]
    private sealed class AlphaThird : NoOpSystem
    {
    }

    /// <summary>A system with no constraints, used by the tie-break test.</summary>
    [System(Phase = SystemPhase.Simulation)]
    private sealed class AlphaTie : NoOpSystem
    {
    }

    /// <summary>A system with no constraints, used by the tie-break test.</summary>
    [System(Phase = SystemPhase.Simulation)]
    private sealed class ZuluTie : NoOpSystem
    {
    }

    /// <summary>One half of a two-system cycle.</summary>
    [System(Phase = SystemPhase.Simulation, After = [typeof(BetaCycle)])]
    private sealed class AlphaCycle : NoOpSystem
    {
    }

    /// <summary>The other half of a two-system cycle.</summary>
    [System(Phase = SystemPhase.Simulation, After = [typeof(AlphaCycle)])]
    private sealed class BetaCycle : NoOpSystem
    {
    }

    /// <summary>A system that orders itself against itself.</summary>
    [System(Phase = SystemPhase.Simulation, After = [typeof(SelfOrdering)])]
    private sealed class SelfOrdering : NoOpSystem
    {
    }

    /// <summary>A writer of the position component.</summary>
    [System(Phase = SystemPhase.Simulation, Writes = [typeof(SchedulingPosition)])]
    private sealed class AlphaWriter : NoOpSystem
    {
    }

    /// <summary>A second, unordered writer of the position component.</summary>
    [System(Phase = SystemPhase.Simulation, Writes = [typeof(SchedulingPosition)])]
    private sealed class BetaWriter : NoOpSystem
    {
    }

    /// <summary>A second writer that is explicitly ordered after the first.</summary>
    [System(
        Phase = SystemPhase.Simulation,
        Writes = [typeof(SchedulingPosition)],
        After = [typeof(AlphaWriter)])]
    private sealed class OrderedWriter : NoOpSystem
    {
    }

    /// <summary>A third writer, ordered after the second one, used for a transitive ordering path.</summary>
    [System(
        Phase = SystemPhase.Simulation,
        Writes = [typeof(SchedulingPosition)],
        After = [typeof(OrderedWriter)])]
    private sealed class GammaWriter : NoOpSystem
    {
    }

    /// <summary>A system that reads a component the registry does not know.</summary>
    [System(Phase = SystemPhase.Simulation, Reads = [typeof(SchedulingUnregistered)])]
    private sealed class UnknownReader : NoOpSystem
    {
    }

    /// <summary>A system that writes a component the registry does not know.</summary>
    [System(Phase = SystemPhase.Simulation, Writes = [typeof(SchedulingUnregistered)])]
    private sealed class UnknownWriter : NoOpSystem
    {
    }

    /// <summary>A system that orders itself against a type outside the graph.</summary>
    [System(Phase = SystemPhase.Simulation, After = [typeof(SystemGraphTests)])]
    private sealed class DanglingOrder : NoOpSystem
    {
    }

    /// <summary>A system in the replication phase, used as a cross-phase target.</summary>
    [System(Phase = SystemPhase.Replication)]
    private sealed class ReplicationStub : NoOpSystem
    {
    }

    /// <summary>A simulation system that erroneously orders itself against another phase.</summary>
    [System(Phase = SystemPhase.Simulation, After = [typeof(ReplicationStub)])]
    private sealed class CrossPhaseStub : NoOpSystem
    {
    }

    /// <summary>A system that reads and writes the same component.</summary>
    [System(
        Phase = SystemPhase.Simulation,
        Reads = [typeof(SchedulingHealth)],
        Writes = [typeof(SchedulingHealth)])]
    private sealed class ReadWriteSystem : NoOpSystem
    {
    }

    /// <summary>The ingress-phase system of the phase-order test.</summary>
    [System(Phase = SystemPhase.Ingress)]
    private sealed class ZuluIngress : NoOpSystem
    {
    }

    /// <summary>The pre-simulation-phase system of the phase-order test.</summary>
    [System(Phase = SystemPhase.PreSimulation)]
    private sealed class YankeePre : NoOpSystem
    {
    }

    /// <summary>The simulation-phase system of the phase-order test.</summary>
    [System(Phase = SystemPhase.Simulation)]
    private sealed class XraySim : NoOpSystem
    {
    }

    /// <summary>The post-simulation-phase system of the phase-order test.</summary>
    [System(Phase = SystemPhase.PostSimulation)]
    private sealed class WhiskeyPost : NoOpSystem
    {
    }

    /// <summary>The global-domain-phase system of the phase-order test.</summary>
    [System(Phase = SystemPhase.GlobalDomain)]
    private sealed class VictorGlobal : NoOpSystem
    {
    }

    /// <summary>The replication-phase system of the phase-order test.</summary>
    [System(Phase = SystemPhase.Replication)]
    private sealed class UniformReplication : NoOpSystem
    {
    }

    /// <summary>The persistence-phase system of the phase-order test.</summary>
    [System(Phase = SystemPhase.Persistence)]
    private sealed class TangoPersistence : NoOpSystem
    {
    }

    /// <summary>Builds a graph over the scheduling test registry.</summary>
    private static SystemGraph Build(params SystemDescriptor[] descriptors) =>
        SystemGraph.Build(SchedulingTestKit.NewComponents(), descriptors);

    /// <summary>Projects the flat plan order of a graph to its system types.</summary>
    private static Type[] Plan(SystemGraph graph)
    {
        var types = new Type[graph.Systems.Count];
        for (var i = 0; i < types.Length; i++)
        {
            types[i] = graph.Systems[i].SystemType;
        }

        return types;
    }

    /// <summary>An After chain runs in chain order even when names and declarations disagree.</summary>
    [Fact]
    public void A_chain_runs_in_constraint_order()
    {
        var graph = Build(
            SystemDescriptor.FromInstance(new AlphaThird()),
            SystemDescriptor.FromInstance(new MikeSecond()),
            SystemDescriptor.FromInstance(new ZuluFirst()));

        Assert.Equal([typeof(ZuluFirst), typeof(MikeSecond), typeof(AlphaThird)], Plan(graph));
    }

    /// <summary>Before is the mirror of After and produces the same relative order.</summary>
    [Fact]
    public void Before_orders_the_named_system_later()
    {
        var graph = Build(
            SystemDescriptor.FromInstance(new ZuluFirst()),
            new SystemDescriptor(
                new MikeSecond(),
                after: [typeof(ZuluFirst)],
                before: [typeof(AlphaThird)]),
            SystemDescriptor.FromInstance(new AlphaThird()));

        Assert.Equal([typeof(ZuluFirst), typeof(MikeSecond), typeof(AlphaThird)], Plan(graph));
    }

    /// <summary>Unconstrained systems are ordered by type name, independent of registration order.</summary>
    [Fact]
    public void The_tie_break_is_independent_of_registration_order()
    {
        var ascending = Build(
            SystemDescriptor.FromInstance(new AlphaTie()),
            SystemDescriptor.FromInstance(new ZuluTie()));
        var descending = Build(
            SystemDescriptor.FromInstance(new ZuluTie()),
            SystemDescriptor.FromInstance(new AlphaTie()));

        Assert.Equal([typeof(AlphaTie), typeof(ZuluTie)], Plan(ascending));
        Assert.Equal([typeof(AlphaTie), typeof(ZuluTie)], Plan(descending));
    }

    /// <summary>A two-system cycle is rejected with both systems, in execution order.</summary>
    [Fact]
    public void A_cycle_is_rejected_with_the_participating_types()
    {
        var exception = Assert.Throws<SystemGraphCycleException>(
            () => Build(
                SystemDescriptor.FromInstance(new AlphaCycle()),
                SystemDescriptor.FromInstance(new BetaCycle())));

        Assert.Equal(SystemGraphErrorCode.Cycle, exception.Code);
        Assert.Equal([typeof(AlphaCycle), typeof(BetaCycle)], exception.Cycle);
        Assert.Contains($"{nameof(AlphaCycle)} -> {nameof(BetaCycle)} -> {nameof(AlphaCycle)}", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>A system that orders itself against itself is a cycle.</summary>
    [Fact]
    public void Self_ordering_is_rejected()
    {
        var exception = Assert.Throws<SystemGraphCycleException>(
            () => Build(SystemDescriptor.FromInstance(new SelfOrdering())));

        Assert.Equal([typeof(SelfOrdering)], exception.Cycle);
    }

    /// <summary>Two writers of the same component without an ordering path are ambiguous.</summary>
    [Fact]
    public void Ambiguous_writers_are_rejected()
    {
        var exception = Assert.Throws<SystemGraphException>(
            () => Build(
                SystemDescriptor.FromInstance(new AlphaWriter()),
                SystemDescriptor.FromInstance(new BetaWriter())));

        Assert.Equal(SystemGraphErrorCode.AmbiguousWriter, exception.Code);
        Assert.Equal(
            [typeof(AlphaWriter), typeof(BetaWriter), typeof(SchedulingPosition)],
            exception.Participants);
    }

    /// <summary>Two writers of the same component are legal when an ordering path exists.</summary>
    [Fact]
    public void Writers_with_an_ordering_path_are_accepted()
    {
        var graph = Build(
            SystemDescriptor.FromInstance(new GammaWriter()),
            SystemDescriptor.FromInstance(new OrderedWriter()),
            SystemDescriptor.FromInstance(new AlphaWriter()));

        Assert.Equal([typeof(AlphaWriter), typeof(OrderedWriter), typeof(GammaWriter)], Plan(graph));
    }

    /// <summary>A read of an unregistered component is rejected.</summary>
    [Fact]
    public void An_unknown_read_component_is_rejected()
    {
        var exception = Assert.Throws<SystemGraphException>(
            () => Build(SystemDescriptor.FromInstance(new UnknownReader())));

        Assert.Equal(SystemGraphErrorCode.UnknownComponent, exception.Code);
        Assert.Equal([typeof(UnknownReader), typeof(SchedulingUnregistered)], exception.Participants);
    }

    /// <summary>A write of an unregistered component is rejected.</summary>
    [Fact]
    public void An_unknown_write_component_is_rejected()
    {
        var exception = Assert.Throws<SystemGraphException>(
            () => Build(SystemDescriptor.FromInstance(new UnknownWriter())));

        Assert.Equal(SystemGraphErrorCode.UnknownComponent, exception.Code);
    }

    /// <summary>An ordering constraint may not name a system in another phase.</summary>
    [Fact]
    public void Cross_phase_ordering_is_rejected()
    {
        var exception = Assert.Throws<SystemGraphException>(
            () => Build(
                SystemDescriptor.FromInstance(new CrossPhaseStub()),
                SystemDescriptor.FromInstance(new ReplicationStub())));

        Assert.Equal(SystemGraphErrorCode.CrossPhaseOrdering, exception.Code);
        Assert.Equal([typeof(CrossPhaseStub), typeof(ReplicationStub)], exception.Participants);
    }

    /// <summary>An ordering constraint may not name a type outside the graph.</summary>
    [Fact]
    public void An_unknown_ordering_target_is_rejected()
    {
        var exception = Assert.Throws<SystemGraphException>(
            () => Build(SystemDescriptor.FromInstance(new DanglingOrder())));

        Assert.Equal(SystemGraphErrorCode.UnknownOrderingTarget, exception.Code);
        Assert.Equal([typeof(DanglingOrder), typeof(SystemGraphTests)], exception.Participants);
    }

    /// <summary>A system type can only appear once in a graph.</summary>
    [Fact]
    public void A_duplicate_system_is_rejected()
    {
        var exception = Assert.Throws<SystemGraphException>(
            () => Build(
                SystemDescriptor.FromInstance(new AlphaTie()),
                SystemDescriptor.FromInstance(new AlphaTie())));

        Assert.Equal(SystemGraphErrorCode.DuplicateSystem, exception.Code);
        Assert.Equal([typeof(AlphaTie)], exception.Participants);
    }

    /// <summary>Reading and writing the same component is allowed, not an ambiguity with itself.</summary>
    [Fact]
    public void A_read_write_overlap_is_accepted()
    {
        var graph = Build(SystemDescriptor.FromInstance(new ReadWriteSystem()));

        Assert.Single(graph.Systems);
        Assert.Equal([typeof(SchedulingHealth)], graph.Systems[0].ReadWriteOverlap);
    }

    /// <summary>The flat plan follows the fixed phase order, regardless of system names.</summary>
    [Fact]
    public void The_plan_follows_the_fixed_phase_order()
    {
        var graph = Build(
            SystemDescriptor.FromInstance(new TangoPersistence()),
            SystemDescriptor.FromInstance(new UniformReplication()),
            SystemDescriptor.FromInstance(new VictorGlobal()),
            SystemDescriptor.FromInstance(new WhiskeyPost()),
            SystemDescriptor.FromInstance(new XraySim()),
            SystemDescriptor.FromInstance(new YankeePre()),
            SystemDescriptor.FromInstance(new ZuluIngress()));

        Assert.Equal(
            [
                typeof(ZuluIngress),
                typeof(YankeePre),
                typeof(XraySim),
                typeof(WhiskeyPost),
                typeof(VictorGlobal),
                typeof(UniformReplication),
                typeof(TangoPersistence),
            ],
            Plan(graph));
    }

    /// <summary>An empty declaration set produces an empty graph instead of failing.</summary>
    [Fact]
    public void An_empty_graph_is_valid()
    {
        var graph = Build();

        Assert.Empty(graph.Systems);
    }

    /// <summary>A null descriptor is rejected before any other validation runs.</summary>
    [Fact]
    public void A_null_descriptor_is_rejected()
    {
        Assert.Throws<ArgumentException>(
            () => SystemGraph.Build(SchedulingTestKit.NewComponents(), [null!]));
    }

    /// <summary>Null arguments are rejected.</summary>
    [Fact]
    public void Null_arguments_are_rejected()
    {
        Assert.Throws<ArgumentNullException>(
            () => SystemGraph.Build(null!, []));
        Assert.Throws<ArgumentNullException>(
            () => SystemGraph.Build(SchedulingTestKit.NewComponents(), null!));
    }
}
