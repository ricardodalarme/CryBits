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

    /// <summary>One container of the full-name tie-break test.</summary>
    private static class AlphaContainer
    {
        /// <summary>A system whose simple name is shared with another container.</summary>
        [System(Phase = SystemPhase.Simulation)]
        internal sealed class SharedTie : NoOpSystem
        {
        }
    }

    /// <summary>The other container of the full-name tie-break test.</summary>
    private static class ZuluContainer
    {
        /// <summary>A system whose simple name is shared with another container.</summary>
        [System(Phase = SystemPhase.Simulation)]
        internal sealed class SharedTie : NoOpSystem
        {
        }
    }

    /// <summary>A writer in a later phase that writes the same component as a simulation writer.</summary>
    [System(Phase = SystemPhase.PostSimulation, Writes = [typeof(SchedulingPosition)])]
    private sealed class PostPhaseWriter : NoOpSystem
    {
    }

    /// <summary>A non-writer that sits between two writers and makes their path transitive.</summary>
    [System(Phase = SystemPhase.Simulation, After = [typeof(AlphaWriter)])]
    private sealed class NonWritingMiddle : NoOpSystem
    {
    }

    /// <summary>The second writer of the transitive-path test.</summary>
    [System(
        Phase = SystemPhase.Simulation,
        Writes = [typeof(SchedulingPosition)],
        After = [typeof(NonWritingMiddle)])]
    private sealed class TransitiveWriter : NoOpSystem
    {
    }

    /// <summary>One half of a cycle built from Before edges only.</summary>
    [System(Phase = SystemPhase.Simulation, Before = [typeof(BetaBeforeCycle)])]
    private sealed class AlphaBeforeCycle : NoOpSystem
    {
    }

    /// <summary>The other half of a cycle built from Before edges only.</summary>
    [System(Phase = SystemPhase.Simulation, Before = [typeof(AlphaBeforeCycle)])]
    private sealed class BetaBeforeCycle : NoOpSystem
    {
    }

    /// <summary>The head of a cycle that mixes After and Before edges.</summary>
    [System(
        Phase = SystemPhase.Simulation,
        After = [typeof(BetaMixedCycle)],
        Before = [typeof(GammaMixedCycle)])]
    private sealed class AlphaMixedCycle : NoOpSystem
    {
    }

    /// <summary>The middle of a cycle that mixes After and Before edges.</summary>
    [System(Phase = SystemPhase.Simulation, After = [typeof(GammaMixedCycle)])]
    private sealed class BetaMixedCycle : NoOpSystem
    {
    }

    /// <summary>The tail of a cycle that mixes After and Before edges.</summary>
    [System(Phase = SystemPhase.Simulation)]
    private sealed class GammaMixedCycle : NoOpSystem
    {
    }

    /// <summary>A system that orders itself before itself.</summary>
    [System(Phase = SystemPhase.Simulation, Before = [typeof(SelfBeforeOrdering)])]
    private sealed class SelfBeforeOrdering : NoOpSystem
    {
    }

    /// <summary>A system that orders itself against a target in an earlier phase.</summary>
    [System(Phase = SystemPhase.Replication, After = [typeof(EarlierPhaseTarget)])]
    private sealed class LaterPhaseOrderer : NoOpSystem
    {
    }

    /// <summary>The earlier-phase target of the reverse cross-phase ordering test.</summary>
    [System(Phase = SystemPhase.Simulation)]
    private sealed class EarlierPhaseTarget : NoOpSystem
    {
    }

    /// <summary>A reader of the health component, shaped like a combat system.</summary>
    [System(Phase = SystemPhase.Simulation, Reads = [typeof(SchedulingHealth)])]
    private sealed class CombatHazardSystem : NoOpSystem
    {
    }

    /// <summary>A writer of the health component, shaped like a regeneration system.</summary>
    [System(Phase = SystemPhase.Simulation, Writes = [typeof(SchedulingHealth)])]
    private sealed class RegenHazardSystem : NoOpSystem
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

    /// <summary>
    /// Two systems with the same simple name are ordered by their full name, in either registration
    /// order.
    /// </summary>
    [Fact]
    public void The_tie_break_falls_back_to_the_full_name_for_equal_simple_names()
    {
        var ascending = Build(
            SystemDescriptor.FromInstance(new AlphaContainer.SharedTie()),
            SystemDescriptor.FromInstance(new ZuluContainer.SharedTie()));
        var descending = Build(
            SystemDescriptor.FromInstance(new ZuluContainer.SharedTie()),
            SystemDescriptor.FromInstance(new AlphaContainer.SharedTie()));

        Type[] expected = [typeof(AlphaContainer.SharedTie), typeof(ZuluContainer.SharedTie)];
        Assert.Equal(expected, Plan(ascending));
        Assert.Equal(expected, Plan(descending));
    }

    /// <summary>Two phases may write the same component; only same-phase writers need an ordering path.</summary>
    [Fact]
    public void The_same_component_written_in_two_phases_is_accepted()
    {
        var graph = Build(
            SystemDescriptor.FromInstance(new PostPhaseWriter()),
            SystemDescriptor.FromInstance(new AlphaWriter()));

        Assert.Equal([typeof(AlphaWriter), typeof(PostPhaseWriter)], Plan(graph));
    }

    /// <summary>Two writers are ordered when a non-writer intermediary connects them transitively.</summary>
    [Fact]
    public void A_transitive_path_through_a_non_writer_orders_two_writers()
    {
        var graph = Build(
            SystemDescriptor.FromInstance(new TransitiveWriter()),
            SystemDescriptor.FromInstance(new NonWritingMiddle()),
            SystemDescriptor.FromInstance(new AlphaWriter()));

        Assert.Equal([typeof(AlphaWriter), typeof(NonWritingMiddle), typeof(TransitiveWriter)], Plan(graph));
    }

    /// <summary>A cycle can be formed by Before edges alone.</summary>
    [Fact]
    public void A_before_only_cycle_is_rejected()
    {
        var exception = Assert.Throws<SystemGraphCycleException>(
            () => Build(
                SystemDescriptor.FromInstance(new AlphaBeforeCycle()),
                SystemDescriptor.FromInstance(new BetaBeforeCycle())));

        Assert.Equal([typeof(AlphaBeforeCycle), typeof(BetaBeforeCycle)], exception.Cycle);
    }

    /// <summary>A cycle mixing After and Before edges is rejected with the systems in cycle order.</summary>
    [Fact]
    public void A_mixed_after_before_cycle_is_rejected()
    {
        var exception = Assert.Throws<SystemGraphCycleException>(
            () => Build(
                SystemDescriptor.FromInstance(new AlphaMixedCycle()),
                SystemDescriptor.FromInstance(new BetaMixedCycle()),
                SystemDescriptor.FromInstance(new GammaMixedCycle())));

        Assert.Equal(
            [typeof(AlphaMixedCycle), typeof(GammaMixedCycle), typeof(BetaMixedCycle)],
            exception.Cycle);
        Assert.Contains(
            $"{nameof(AlphaMixedCycle)} -> {nameof(GammaMixedCycle)} -> {nameof(BetaMixedCycle)} -> {nameof(AlphaMixedCycle)}",
            exception.Message,
            StringComparison.Ordinal);
    }

    /// <summary>A Before self-reference is the same failure as an After self-reference.</summary>
    [Fact]
    public void A_before_self_reference_is_rejected()
    {
        var exception = Assert.Throws<SystemGraphCycleException>(
            () => Build(SystemDescriptor.FromInstance(new SelfBeforeOrdering())));

        Assert.Equal([typeof(SelfBeforeOrdering)], exception.Cycle);
    }

    /// <summary>Ordering against a system of an earlier phase is rejected, not just a later one.</summary>
    [Fact]
    public void Cross_phase_ordering_is_rejected_in_the_earlier_direction()
    {
        var exception = Assert.Throws<SystemGraphException>(
            () => Build(
                SystemDescriptor.FromInstance(new LaterPhaseOrderer()),
                SystemDescriptor.FromInstance(new EarlierPhaseTarget())));

        Assert.Equal(SystemGraphErrorCode.CrossPhaseOrdering, exception.Code);
        Assert.Equal(
            [typeof(LaterPhaseOrderer), typeof(EarlierPhaseTarget)],
            exception.Participants);
    }

    /// <summary>An unordered read-after-write pair is reported as a hazard but does not reject the graph.</summary>
    [Fact]
    public void An_unordered_read_after_write_pair_is_reported_as_a_hazard()
    {
        var graph = Build(
            SystemDescriptor.FromInstance(new CombatHazardSystem()),
            SystemDescriptor.FromInstance(new RegenHazardSystem()));

        var hazard = Assert.Single(graph.ReadWriteHazards);
        Assert.Equal(typeof(RegenHazardSystem), hazard.Writer);
        Assert.Equal(typeof(CombatHazardSystem), hazard.Reader);
        Assert.Equal(typeof(SchedulingHealth), hazard.Component);
    }

    /// <summary>The plan exposes its systems only read-only; a caller cannot append to it.</summary>
    [Fact]
    public void The_system_list_is_read_only()
    {
        var graph = Build(SystemDescriptor.FromInstance(new AlphaTie()));

        var list = Assert.IsAssignableFrom<IList<SystemDescriptor>>(graph.Systems);
        Assert.Throws<NotSupportedException>(
            () => list.Add(SystemDescriptor.FromInstance(new ZuluTie())));
    }
}
