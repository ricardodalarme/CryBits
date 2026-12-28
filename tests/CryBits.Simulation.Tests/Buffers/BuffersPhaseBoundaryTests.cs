using System.Runtime.CompilerServices;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Simulation.Tests.Buffers;

/// <summary>
/// Verifies the scheduler boundary that owns the buffers: phase pairing, structural application between
/// phases, next-phase event visibility, and the abort-path reset.
/// </summary>
public sealed class BuffersPhaseBoundaryTests
{
    /// <summary>An event emitted in one phase is invisible to that phase and visible to the next one.</summary>
    [Fact]
    public void An_event_emitted_in_a_phase_is_readable_only_in_the_next_phase()
    {
        var world = BufferTestKit.NewWorld();
        var boundary = new BuffersPhaseBoundary(world);
        var emitter = new EmitSystem();
        var observer = new ObserveSystem();

        var graph = SystemGraph.Build(
            world.Components,
            [
                new SystemDescriptor(emitter, SystemPhase.Simulation),
                new SystemDescriptor(observer, SystemPhase.PostSimulation),
            ],
            boundary
        );

        graph.Execute(NewContext(world, boundary));

        Assert.Equal(0, emitter.SamePhaseEvents);
        Assert.Equal(1, observer.EventsRead);
    }

    /// <summary>A structural command emitted by a system is applied at the boundary and visible next phase.</summary>
    [Fact]
    public void A_structural_command_is_applied_at_the_boundary_and_visible_in_the_next_phase()
    {
        var world = BufferTestKit.NewWorld();
        var boundary = new BuffersPhaseBoundary(world);
        var emitter = new EmitSystem();
        var observer = new ObserveSystem();

        var graph = SystemGraph.Build(
            world.Components,
            [
                new SystemDescriptor(emitter, SystemPhase.Simulation),
                new SystemDescriptor(observer, SystemPhase.PostSimulation),
            ],
            boundary
        );

        graph.Execute(NewContext(world, boundary));

        Assert.Equal(0, emitter.AliveDuringPhase);
        Assert.True(observer.SpawnedVisible);
        Assert.Equal(1, world.Entities.AliveCount);
        Assert.True(boundary.Structural.Rejections.IsEmpty);
    }

    /// <summary>The adapter is entered and completed once per phase, paired, in the fixed phase order.</summary>
    [Fact]
    public void The_adapter_is_entered_and_completed_once_per_phase_in_fixed_order()
    {
        var world = BufferTestKit.NewWorld();
        var boundary = new BuffersPhaseBoundary(world);
        var recording = new RecordingBoundary(boundary);

        var graph = SystemGraph.Build(
            world.Components,
            [new SystemDescriptor(new EmitSystem(), SystemPhase.Simulation)],
            recording
        );

        graph.Execute(NewContext(world, boundary));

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

        Assert.Equal(expected, recording.Calls);
    }

    /// <summary>A throwing system leaves work pending, and Reset discards it before the next tick.</summary>
    [Fact]
    public void Reset_after_a_throwing_system_discards_pending_work()
    {
        var world = BufferTestKit.NewWorld();
        var boundary = new BuffersPhaseBoundary(world);

        var graph = SystemGraph.Build(
            world.Components,
            [new SystemDescriptor(new ThrowingSystem(), SystemPhase.Simulation)],
            boundary
        );

        Assert.Throws<InvalidOperationException>(() => graph.Execute(NewContext(world, boundary)));

        Assert.Equal(1, boundary.Structural.Count);
        Assert.Equal(1, boundary.Events.PendingCount);
        Assert.Equal(0, world.Entities.AliveCount);

        boundary.Reset();

        Assert.Equal(0, boundary.Structural.Count);
        Assert.Equal(0, boundary.Events.PendingCount);
        Assert.Equal(-1, boundary.Events.Phase);
        Assert.True(boundary.Events.Read<BufferTickEvent>().IsEmpty);

        var observer = new ObserveSystem();
        var recovery = SystemGraph.Build(
            world.Components,
            [new SystemDescriptor(observer, SystemPhase.Ingress)],
            boundary
        );

        recovery.Execute(NewContext(world, boundary, 1));

        Assert.Equal(0, observer.EventsRead);
        Assert.False(observer.SpawnedVisible);
        Assert.Equal(0, world.Entities.AliveCount);
    }

    /// <summary>The boundary refuses a context that belongs to another world.</summary>
    [Fact]
    public void The_boundary_rejects_a_context_from_another_world()
    {
        var world = BufferTestKit.NewWorld();
        var boundary = new BuffersPhaseBoundary(world);
        var other = BufferTestKit.NewWorld();

        Assert.Throws<InvalidOperationException>(() =>
            boundary.OnPhaseCompleted(SystemPhase.Ingress, NewContext(other, boundary))
        );
    }

    /// <summary>A boundary round over every phase allocates nothing once the buffers are warm.</summary>
    [Fact]
    public void A_warm_boundary_round_allocates_nothing()
    {
        var world = BufferTestKit.NewWorld();
        var boundary = new BuffersPhaseBoundary(world);
        var context = NewContext(world, boundary);

        for (var round = 0; round < 3; round++)
        {
            RunPhases(boundary, in context);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        RunPhases(boundary, in context);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
    }

    /// <summary>A rejection from the batch applied at the ingress entry survives the whole tick.</summary>
    [Fact]
    public void A_rejection_from_before_the_tick_survives_the_whole_tick()
    {
        var world = BufferTestKit.NewWorld();
        var boundary = new BuffersPhaseBoundary(world);
        boundary.Structural.Destroy(new DestroyEntityCommand(EntityHandle.None));

        var graph = SystemGraph.Build(
            world.Components,
            [new SystemDescriptor(new EmitSystem(), SystemPhase.Simulation)],
            boundary
        );

        graph.Execute(NewContext(world, boundary));

        var rejection = Assert.Single(boundary.Structural.Rejections.ToArray());
        Assert.Equal(StructuralCommandKind.Destroy, rejection.Command);
        Assert.Equal(StructuralCommandRejectionReason.DeadEntity, rejection.Reason);
        Assert.Equal(EntityHandle.None, rejection.Handle);
    }

    /// <summary>Every phase batch accumulates its facts; a later apply does not erase an earlier one.</summary>
    [Fact]
    public void Rejections_from_two_phases_both_survive_the_tick()
    {
        var world = BufferTestKit.NewWorld();
        var boundary = new BuffersPhaseBoundary(world);
        var victim = world.Create(BufferTestKit.Key(1));
        world.Add(victim, new VitalPools(1, 2, 3, 4));

        var graph = SystemGraph.Build(
            world.Components,
            [
                new SystemDescriptor(new DeadDestroySystem(), SystemPhase.PreSimulation),
                new SystemDescriptor(new DuplicateAddSystem(victim), SystemPhase.PostSimulation),
            ],
            boundary
        );

        graph.Execute(NewContext(world, boundary));

        var rejections = boundary.Structural.Rejections;
        Assert.Equal(2, rejections.Length);
        Assert.Equal(StructuralCommandKind.Destroy, rejections[0].Command);
        Assert.Equal(StructuralCommandRejectionReason.DeadEntity, rejections[0].Reason);
        Assert.Equal(StructuralCommandKind.AddComponent, rejections[1].Command);
        Assert.Equal(StructuralCommandRejectionReason.DuplicateComponent, rejections[1].Reason);
        Assert.Equal(victim, rejections[1].Handle);
    }

    /// <summary>A new tick starts with no facts from the previous one.</summary>
    [Fact]
    public void A_new_tick_starts_with_no_rejection_facts()
    {
        var world = BufferTestKit.NewWorld();
        var boundary = new BuffersPhaseBoundary(world);
        var graph = SystemGraph.Build(world.Components, [], boundary);

        boundary.Structural.Destroy(new DestroyEntityCommand(EntityHandle.None));
        graph.Execute(NewContext(world, boundary, 0));
        Assert.Single(boundary.Structural.Rejections.ToArray());

        graph.Execute(NewContext(world, boundary, 1));
        Assert.True(boundary.Structural.Rejections.IsEmpty);
    }

    /// <summary>Reset drops the unconsumed commands of the aborted tick.</summary>
    [Fact]
    public void Reset_drops_unconsumed_commands()
    {
        var world = BufferTestKit.NewWorld();
        var boundary = new BuffersPhaseBoundary(world);

        var graph = SystemGraph.Build(
            world.Components,
            [
                new SystemDescriptor(new StageCommandSystem(), SystemPhase.Ingress),
                new SystemDescriptor(new ThrowingSystem(), SystemPhase.Simulation),
            ],
            boundary
        );

        Assert.Throws<InvalidOperationException>(() => graph.Execute(NewContext(world, boundary)));

        Assert.Equal(1, boundary.Commands.Count);

        boundary.Reset();

        Assert.Equal(0, boundary.Commands.Count);
        Assert.True(boundary.Commands.Get<BufferPing>().IsEmpty);
        Assert.Equal(0, boundary.Structural.Count);
        Assert.Equal(-1, boundary.Events.Phase);
    }

    /// <summary>The boundary refuses a context that carries another boundary's buffers.</summary>
    [Fact]
    public void The_boundary_rejects_a_context_with_another_boundarys_buffers()
    {
        var world = BufferTestKit.NewWorld();
        var boundary = new BuffersPhaseBoundary(world);
        var other = new BuffersPhaseBoundary(world);

        Assert.Throws<InvalidOperationException>(() =>
            boundary.OnPhaseCompleted(
                SystemPhase.Ingress,
                NewContext(world, other.Commands, other.Events, other.Structural)
            )
        );
    }

    /// <summary>A system cannot read the events it staged in the same phase.</summary>
    [Fact]
    public void An_event_staged_in_the_same_phase_is_not_readable_immediately()
    {
        var world = BufferTestKit.NewWorld();
        var boundary = new BuffersPhaseBoundary(world);
        var emitter = new EmitSystem();

        var graph = SystemGraph.Build(
            world.Components,
            [new SystemDescriptor(emitter, SystemPhase.Simulation)],
            boundary
        );

        graph.Execute(NewContext(world, boundary));

        Assert.Equal(0, emitter.SamePhaseEvents);
        Assert.Equal(0, emitter.AfterEmitEvents);
        Assert.Equal(1, emitter.AfterEmitPending);
    }

    /// <summary>An abort keeps the generation the previous phase closed readable until Reset.</summary>
    [Fact]
    public void An_abort_keeps_the_closed_generation_readable_until_reset()
    {
        var world = BufferTestKit.NewWorld();
        var boundary = new BuffersPhaseBoundary(world);

        var graph = SystemGraph.Build(
            world.Components,
            [
                new SystemDescriptor(new StageEventSystem(), SystemPhase.Ingress),
                new SystemDescriptor(new ThrowingSystem(), SystemPhase.Simulation),
            ],
            boundary
        );

        graph.ExecutePhase(SystemPhase.Ingress, NewContext(world, boundary));

        Assert.Equal(1, boundary.Events.Read<BufferPhaseEvent>().Length);

        Assert.Throws<InvalidOperationException>(() =>
            graph.ExecutePhase(SystemPhase.Simulation, NewContext(world, boundary))
        );

        // The abort skipped the simulation completion, so the generation the ingress phase closed is
        // still readable and the simulation generation is still unswapped.
        Assert.Equal(1, boundary.Events.Read<BufferPhaseEvent>().Length);
        Assert.Equal(1, boundary.Events.PendingCount);

        boundary.Reset();

        Assert.True(boundary.Events.Read<BufferPhaseEvent>().IsEmpty);
        Assert.Equal(0, boundary.Events.PendingCount);
        Assert.Equal(-1, boundary.Events.Phase);
    }

    /// <summary>An event of the last phase of a tick is readable in the next tick's ingress phase.</summary>
    [Fact]
    public void An_event_from_the_last_phase_is_readable_in_the_next_tick_ingress()
    {
        var world = BufferTestKit.NewWorld();
        var boundary = new BuffersPhaseBoundary(world);
        var recorder = new EventRecorderSystem();

        var graph = SystemGraph.Build(
            world.Components,
            [
                new SystemDescriptor(recorder, SystemPhase.Ingress),
                new SystemDescriptor(new StageEventSystem(), SystemPhase.Persistence),
            ],
            boundary
        );

        graph.Execute(NewContext(world, boundary, 0));
        graph.Execute(NewContext(world, boundary, 1));

        Assert.Equal([0, 1], recorder.Reads);
    }

    /// <summary>A structurally added position is visible to the next phase's query.</summary>
    [Fact]
    public void A_structural_position_add_is_visible_to_a_query_in_the_next_phase()
    {
        var world = BufferTestKit.NewWorld();
        var boundary = new BuffersPhaseBoundary(world);
        var handle = world.Create(BufferTestKit.Key(800));
        var stager = new PositionAddSystem(handle);
        var query = new QueryPositionSystem();

        var graph = SystemGraph.Build(
            world.Components,
            [
                new SystemDescriptor(stager, SystemPhase.Simulation),
                new SystemDescriptor(query, SystemPhase.PostSimulation),
            ],
            boundary
        );

        graph.Execute(NewContext(world, boundary));

        Assert.Equal(0, stager.QueryHitsDuringPhase);
        Assert.Equal(1, query.Hits);
        Assert.Equal(handle, query.Handle);
    }

    /// <summary>Creates a tick context that carries the buffers of one boundary.</summary>
    private static SystemContext NewContext(World world, BuffersPhaseBoundary boundary, long tick = 0) =>
        new(
            world,
            BufferTestKit.Content,
            new TickContext(new Tick(tick), new TickRate(20), BufferTestKit.Revision, BufferTestKit.WorldSeed),
            new ZoneSpatialIndex(),
            new ZoneRandomStreams(BufferTestKit.WorldSeed, BufferTestKit.Zone),
            boundary.Commands,
            boundary.Events,
            boundary.Structural
        );

    /// <summary>Creates a tick context over explicit buffers, for the buffer-identity guard.</summary>
    private static SystemContext NewContext(
        World world,
        CommandBuffer commands,
        EventBuffer events,
        StructuralCommandBuffer structural,
        long tick = 0
    ) =>
        new(
            world,
            BufferTestKit.Content,
            new TickContext(new Tick(tick), new TickRate(20), BufferTestKit.Revision, BufferTestKit.WorldSeed),
            new ZoneSpatialIndex(),
            new ZoneRandomStreams(BufferTestKit.WorldSeed, BufferTestKit.Zone),
            commands,
            events,
            structural
        );

    /// <summary>Runs the enter/complete pair of every phase once.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunPhases(BuffersPhaseBoundary boundary, in SystemContext context)
    {
        boundary.OnPhaseEntering(SystemPhase.Ingress);
        boundary.OnPhaseCompleted(SystemPhase.Ingress, in context);
        boundary.OnPhaseEntering(SystemPhase.PreSimulation);
        boundary.OnPhaseCompleted(SystemPhase.PreSimulation, in context);
        boundary.OnPhaseEntering(SystemPhase.Simulation);
        boundary.OnPhaseCompleted(SystemPhase.Simulation, in context);
        boundary.OnPhaseEntering(SystemPhase.PostSimulation);
        boundary.OnPhaseCompleted(SystemPhase.PostSimulation, in context);
        boundary.OnPhaseEntering(SystemPhase.GlobalDomain);
        boundary.OnPhaseCompleted(SystemPhase.GlobalDomain, in context);
        boundary.OnPhaseEntering(SystemPhase.Replication);
        boundary.OnPhaseCompleted(SystemPhase.Replication, in context);
        boundary.OnPhaseEntering(SystemPhase.Persistence);
        boundary.OnPhaseCompleted(SystemPhase.Persistence, in context);
    }

    /// <summary>Records the callbacks of the adapter it wraps.</summary>
    private sealed class RecordingBoundary(BuffersPhaseBoundary inner) : ISystemPhaseBoundary
    {
        /// <summary>The entering and completed callbacks, in invocation order.</summary>
        internal List<string> Calls { get; } = [];

        /// <inheritdoc />
        public void OnPhaseEntering(SystemPhase phase)
        {
            Calls.Add($"enter:{phase}");
            inner.OnPhaseEntering(phase);
        }

        /// <inheritdoc />
        public void OnPhaseCompleted(SystemPhase phase, in SystemContext context)
        {
            Calls.Add($"complete:{phase}");
            inner.OnPhaseCompleted(phase, in context);
        }
    }

    /// <summary>Emits an event and a spawn, and records what the same phase could see.</summary>
    private sealed class EmitSystem : ISystem
    {
        /// <summary>The number of events of the current phase visible before the emit.</summary>
        internal int SamePhaseEvents { get; private set; }

        /// <summary>The number of live entities before the structural command is applied.</summary>
        internal int AliveDuringPhase { get; private set; }

        /// <summary>The number of events of the current phase visible immediately after the emit.</summary>
        internal int AfterEmitEvents { get; private set; }

        /// <summary>The number of events the open phase has staged immediately after the emit.</summary>
        internal int AfterEmitPending { get; private set; }

        /// <inheritdoc />
        public void Execute(in SystemContext context)
        {
            SamePhaseEvents = context.Events!.Read<BufferTickEvent>().Length;
            AliveDuringPhase = context.World.Entities.AliveCount;
            context.Events.Emit(new BufferTickEvent(42));
            AfterEmitEvents = context.Events.Read<BufferTickEvent>().Length;
            AfterEmitPending = context.Events.PendingCount;
            context.Structural!.Spawn(new SpawnEntityCommand(BufferTestKit.Key(500)));
        }
    }

    /// <summary>Observes the event and the entity a previous phase staged.</summary>
    private sealed class ObserveSystem : ISystem
    {
        /// <summary>The number of events readable in this phase.</summary>
        internal int EventsRead { get; private set; }

        /// <summary>Whether the entity spawned by an earlier phase is visible.</summary>
        internal bool SpawnedVisible { get; private set; }

        /// <inheritdoc />
        public void Execute(in SystemContext context)
        {
            EventsRead = context.Events!.Read<BufferTickEvent>().Length;

            SpawnedVisible = false;
            foreach (var handle in context.World.Entities.Alive())
            {
                if (context.World.Entities.Key(handle) == BufferTestKit.Key(500))
                {
                    SpawnedVisible = true;
                }
            }
        }
    }

    /// <summary>Stages an event and a spawn, then throws before the phase can complete.</summary>
    private sealed class ThrowingSystem : ISystem
    {
        /// <inheritdoc />
        public void Execute(in SystemContext context)
        {
            context.Events!.Emit(new BufferTickEvent(1));
            context.Structural!.Spawn(new SpawnEntityCommand(BufferTestKit.Key(600)));
            throw new InvalidOperationException("The system failed mid-phase.");
        }
    }

    /// <summary>Queues a destroy of a dead handle.</summary>
    private sealed class DeadDestroySystem : ISystem
    {
        /// <inheritdoc />
        public void Execute(in SystemContext context) =>
            context.Structural!.Destroy(new DestroyEntityCommand(EntityHandle.None));
    }

    /// <summary>Queues an add of a component the entity already owns.</summary>
    private sealed class DuplicateAddSystem(EntityHandle handle) : ISystem
    {
        /// <inheritdoc />
        public void Execute(in SystemContext context) =>
            context.Structural!.AddComponent(new AddComponentCommand<VitalPools>(handle, new VitalPools(9, 9, 9, 9)));
    }

    /// <summary>Stages a command for a later phase to consume.</summary>
    private sealed class StageCommandSystem : ISystem
    {
        /// <inheritdoc />
        public void Execute(in SystemContext context) => context.Commands!.Add(new BufferPing(1));
    }

    /// <summary>Emits one phase event and nothing else.</summary>
    private sealed class StageEventSystem : ISystem
    {
        /// <inheritdoc />
        public void Execute(in SystemContext context) => context.Events!.Emit(new BufferPhaseEvent(7));
    }

    /// <summary>Records how many phase events are readable when it runs.</summary>
    private sealed class EventRecorderSystem : ISystem
    {
        /// <summary>The readable event count of every run, in tick order.</summary>
        internal List<int> Reads { get; } = [];

        /// <inheritdoc />
        public void Execute(in SystemContext context) => Reads.Add(context.Events!.Read<BufferPhaseEvent>().Length);
    }

    /// <summary>Queues a position add and records whether the query sees it in the same phase.</summary>
    private sealed class PositionAddSystem(EntityHandle handle) : ISystem
    {
        /// <summary>The number of positioned entities the world query returns in this phase.</summary>
        internal int QueryHitsDuringPhase { get; private set; }

        /// <inheritdoc />
        public void Execute(in SystemContext context)
        {
            QueryHitsDuringPhase = 0;
            foreach (var candidate in context.World.Query<Position>())
            {
                _ = candidate;
                QueryHitsDuringPhase++;
            }

            var tile = new TilePosition(5, 6);
            context.Structural!.AddComponent(
                new AddComponentCommand<Position>(
                    handle,
                    new Position(new MapId(BufferTestKit.Revision.Value), WorldPosition.FromTile(tile), Direction.Down)
                )
            );
        }
    }

    /// <summary>Records how many positioned entities the world query returns.</summary>
    private sealed class QueryPositionSystem : ISystem
    {
        /// <summary>The number of positioned entities the query returned.</summary>
        internal int Hits { get; private set; }

        /// <summary>The last positioned entity the query returned.</summary>
        internal EntityHandle Handle { get; private set; } = EntityHandle.None;

        /// <inheritdoc />
        public void Execute(in SystemContext context)
        {
            Hits = 0;
            foreach (var candidate in context.World.Query<Position>())
            {
                Hits++;
                Handle = candidate;
            }
        }
    }
}
