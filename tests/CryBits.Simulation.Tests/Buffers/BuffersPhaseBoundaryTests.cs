using CryBits.Core.Time;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Zones;
using System.Runtime.CompilerServices;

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
            boundary);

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
            boundary);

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
            recording);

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
            boundary);

        Assert.Throws<InvalidOperationException>(
            () => graph.Execute(NewContext(world, boundary)));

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
            boundary);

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

        Assert.Throws<InvalidOperationException>(
            () => boundary.OnPhaseCompleted(
                SystemPhase.Ingress,
                NewContext(other, boundary)));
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

    /// <summary>Creates a tick context that carries the buffers of one boundary.</summary>
    private static SystemContext NewContext(World world, BuffersPhaseBoundary boundary, long tick = 0) => new(
        world,
        BufferTestKit.Content,
        new TickContext(new Tick(tick), new TickRate(20), BufferTestKit.Revision, BufferTestKit.WorldSeed),
        new ZoneSpatialIndex(),
        new ReplicationJournal(8),
        new ZoneRandomStreams(BufferTestKit.WorldSeed, BufferTestKit.Zone),
        boundary.Commands,
        boundary.Events,
        boundary.Structural);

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

        /// <inheritdoc />
        public void Execute(in SystemContext context)
        {
            SamePhaseEvents = context.Events!.Read<BufferTickEvent>().Length;
            AliveDuringPhase = context.World.Entities.AliveCount;
            context.Events.Emit(new BufferTickEvent(42));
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
}
