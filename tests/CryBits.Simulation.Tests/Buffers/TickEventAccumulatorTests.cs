using System.Runtime.CompilerServices;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Simulation.Tests.Buffers;

/// <summary>
/// Verifies the whole-tick event accumulator: every phase's facts survive the generation swap, per-type order
/// is emission order, the abort path discards, a generation is captured once, and the per-type capacity is
/// bounded and counted.
/// </summary>
public sealed class TickEventAccumulatorTests
{
    /// <summary>Facts emitted in different phases are all retained, not only the last phase's.</summary>
    [Fact]
    public void Facts_from_every_phase_are_retained()
    {
        var world = BufferTestKit.NewWorld();
        var accumulator = new TickEventAccumulator();
        accumulator.Register<ChatMessageEvent>();
        accumulator.Register<DamageDealtEvent>();
        accumulator.Register<EntityDiedEvent>();
        accumulator.Register<EntityRespawnedEvent>();
        accumulator.Register<LevelUpEvent>();
        accumulator.Register<TradeCommittedEvent>();
        var boundary = new BuffersPhaseBoundary(world, accumulator);
        var context = NewContext(world, boundary);

        RunPhases(boundary, in context);

        // The event buffer itself only still holds the last phase's fact; the accumulator holds them all.
        Assert.Equal(1, boundary.Events.Read<LevelUpEvent>().Length);
        Assert.Equal([1, 2, 3, 4, 5], Levels(accumulator));
        Assert.Equal(5, accumulator.Count);
        Assert.Equal(0, accumulator.DroppedCount);
    }

    /// <summary>The boundary of a real graph feeds the accumulator after every completed phase.</summary>
    [Fact]
    public void A_graph_feeds_the_accumulator_through_the_boundary()
    {
        var world = BufferTestKit.NewWorld();
        var accumulator = new TickEventAccumulator();
        accumulator.Register<ChatMessageEvent>();
        accumulator.Register<DamageDealtEvent>();
        accumulator.Register<EntityDiedEvent>();
        accumulator.Register<EntityRespawnedEvent>();
        accumulator.Register<LevelUpEvent>();
        accumulator.Register<TradeCommittedEvent>();
        var boundary = new BuffersPhaseBoundary(world, accumulator);

        var graph = SystemGraph.Build(
            world.Components,
            [new SystemDescriptor(new LevelUpEmitter(4), SystemPhase.Simulation)],
            boundary
        );

        graph.Execute(NewContext(world, boundary));

        Assert.Equal([4], Levels(accumulator));
        Assert.Same(accumulator, boundary.PhaseEvents);
    }

    /// <summary>Facts of one type keep their emission order across phases.</summary>
    [Fact]
    public void Per_type_order_is_emission_order_across_phases()
    {
        var world = BufferTestKit.NewWorld();
        var accumulator = new TickEventAccumulator();
        accumulator.Register<ChatMessageEvent>();
        accumulator.Register<DamageDealtEvent>();
        accumulator.Register<EntityDiedEvent>();
        accumulator.Register<EntityRespawnedEvent>();
        accumulator.Register<LevelUpEvent>();
        accumulator.Register<TradeCommittedEvent>();
        var boundary = new BuffersPhaseBoundary(world, accumulator);
        var context = NewContext(world, boundary);

        boundary.OnPhaseEntering(SystemPhase.PreSimulation);
        boundary.Events.Emit(new LevelUpEvent(EntityHandle.None, 10, Tick.Zero));
        boundary.Events.Emit(new LevelUpEvent(EntityHandle.None, 11, Tick.Zero));
        boundary.OnPhaseCompleted(SystemPhase.PreSimulation, in context);

        boundary.OnPhaseEntering(SystemPhase.PostSimulation);
        boundary.Events.Emit(new LevelUpEvent(EntityHandle.None, 12, Tick.Zero));
        boundary.Events.Emit(new LevelUpEvent(EntityHandle.None, 13, Tick.Zero));
        boundary.OnPhaseCompleted(SystemPhase.PostSimulation, in context);

        Assert.Equal([10, 11, 12, 13], Levels(accumulator));
    }

    /// <summary>Types stay isolated, and a type with no fact reads empty rather than stale.</summary>
    [Fact]
    public void Types_stay_isolated()
    {
        var world = BufferTestKit.NewWorld();
        var accumulator = new TickEventAccumulator();
        accumulator.Register<ChatMessageEvent>();
        accumulator.Register<DamageDealtEvent>();
        accumulator.Register<EntityDiedEvent>();
        accumulator.Register<EntityRespawnedEvent>();
        accumulator.Register<LevelUpEvent>();
        accumulator.Register<TradeCommittedEvent>();
        var boundary = new BuffersPhaseBoundary(world, accumulator);

        var graph = SystemGraph.Build(
            world.Components,
            [new SystemDescriptor(new MixedEmitter(), SystemPhase.Simulation)],
            boundary
        );

        graph.Execute(NewContext(world, boundary));

        Assert.Equal([3], Levels(accumulator));
        Assert.Equal(1, accumulator.Read<TradeCommittedEvent>().Length);
        Assert.True(accumulator.Read<DamageDealtEvent>().IsEmpty);
        Assert.Equal(0, accumulator.Read<ChatMessageEvent>().Length);
    }

    /// <summary>A new tick starts from an empty batch: the previous tick's facts were drained, not inherited.</summary>
    [Fact]
    public void A_new_tick_starts_empty()
    {
        var world = BufferTestKit.NewWorld();
        var accumulator = new TickEventAccumulator();
        accumulator.Register<ChatMessageEvent>();
        accumulator.Register<DamageDealtEvent>();
        accumulator.Register<EntityDiedEvent>();
        accumulator.Register<EntityRespawnedEvent>();
        accumulator.Register<LevelUpEvent>();
        accumulator.Register<TradeCommittedEvent>();
        var boundary = new BuffersPhaseBoundary(world, accumulator);

        var graph = SystemGraph.Build(
            world.Components,
            [new SystemDescriptor(new LevelUpEmitter(1), SystemPhase.Simulation)],
            boundary
        );

        graph.Execute(NewContext(world, boundary, 0));
        Assert.Equal([1], Levels(accumulator));

        boundary.BeginTick();
        Assert.Equal(0, accumulator.Count);

        graph.Execute(NewContext(world, boundary, 1));
        Assert.Equal([1], Levels(accumulator));
    }

    /// <summary>The abort path discards every captured fact of the tick that did not complete.</summary>
    [Fact]
    public void Reset_discards_the_aborted_tick()
    {
        var world = BufferTestKit.NewWorld();
        var accumulator = new TickEventAccumulator();
        accumulator.Register<ChatMessageEvent>();
        accumulator.Register<DamageDealtEvent>();
        accumulator.Register<EntityDiedEvent>();
        accumulator.Register<EntityRespawnedEvent>();
        accumulator.Register<LevelUpEvent>();
        accumulator.Register<TradeCommittedEvent>();
        var boundary = new BuffersPhaseBoundary(world, accumulator);

        var graph = SystemGraph.Build(
            world.Components,
            [
                new SystemDescriptor(new LevelUpEmitter(7), SystemPhase.Ingress),
                new SystemDescriptor(new ThrowingSystem(), SystemPhase.Simulation),
            ],
            boundary
        );

        Assert.Throws<InvalidOperationException>(() => graph.Execute(NewContext(world, boundary)));

        boundary.Reset();

        Assert.Equal(0, accumulator.Count);
        Assert.Equal(0, accumulator.DroppedCount);
        Assert.Equal(-1, accumulator.LastCapturedPhase);
        Assert.True(accumulator.Read<LevelUpEvent>().IsEmpty);
    }

    /// <summary>A closed generation is never captured twice, so a repeated call cannot double the batch.</summary>
    [Fact]
    public void A_closed_generation_is_captured_once()
    {
        var world = BufferTestKit.NewWorld();
        var accumulator = new TickEventAccumulator();
        accumulator.Register<ChatMessageEvent>();
        accumulator.Register<DamageDealtEvent>();
        accumulator.Register<EntityDiedEvent>();
        accumulator.Register<EntityRespawnedEvent>();
        accumulator.Register<LevelUpEvent>();
        accumulator.Register<TradeCommittedEvent>();
        var boundary = new BuffersPhaseBoundary(world, accumulator);

        var graph = SystemGraph.Build(
            world.Components,
            [new SystemDescriptor(new LevelUpEmitter(9), SystemPhase.Simulation)],
            boundary
        );

        graph.Execute(NewContext(world, boundary));

        var captured = accumulator.LastCapturedPhase;
        accumulator.Capture(boundary.Events);

        Assert.Equal([9], Levels(accumulator));
        Assert.Equal(captured, accumulator.LastCapturedPhase);
    }

    /// <summary>A buffer that has not begun a phase has no closed generation to capture.</summary>
    [Fact]
    public void A_buffer_that_has_not_begun_a_phase_captures_nothing()
    {
        var world = BufferTestKit.NewWorld();
        var accumulator = new TickEventAccumulator();
        accumulator.Register<ChatMessageEvent>();
        accumulator.Register<DamageDealtEvent>();
        accumulator.Register<EntityDiedEvent>();
        accumulator.Register<EntityRespawnedEvent>();
        accumulator.Register<LevelUpEvent>();
        accumulator.Register<TradeCommittedEvent>();
        var boundary = new BuffersPhaseBoundary(world, accumulator);

        // Nothing has opened a phase yet, so the buffer reports phase -1 and holds no generation.
        accumulator.Capture(boundary.Events);

        Assert.Equal(-1, boundary.Events.Phase);
        Assert.Equal(-1, accumulator.LastCapturedPhase);
        Assert.Equal(0, accumulator.Count);
    }

    /// <summary>The ingress phase entry resets the batch even when the host never calls BeginTick.</summary>
    [Fact]
    public void The_ingress_entry_resets_the_batch_without_an_explicit_begin_tick()
    {
        var world = BufferTestKit.NewWorld();
        var accumulator = new TickEventAccumulator();
        accumulator.Register<ChatMessageEvent>();
        accumulator.Register<DamageDealtEvent>();
        accumulator.Register<EntityDiedEvent>();
        accumulator.Register<EntityRespawnedEvent>();
        accumulator.Register<LevelUpEvent>();
        accumulator.Register<TradeCommittedEvent>();
        var boundary = new BuffersPhaseBoundary(world, accumulator);
        var context = NewContext(world, boundary);

        boundary.OnPhaseEntering(SystemPhase.Simulation);
        boundary.Events.Emit(new LevelUpEvent(EntityHandle.None, 5, Tick.Zero));
        boundary.OnPhaseCompleted(SystemPhase.Simulation, in context);

        Assert.Equal([5], Levels(accumulator));

        // The next tick's first phase is ingress, and entering it alone resets the sink: a host that only
        // executes the graph (and never calls BeginTick) still starts every tick from an empty batch.
        boundary.OnPhaseEntering(SystemPhase.Ingress);

        Assert.Equal(0, accumulator.Count);
        Assert.Equal(-1, accumulator.LastCapturedPhase);
    }

    /// <summary>Death and respawn facts reach the batch, so observers are told about them.</summary>
    [Fact]
    public void Death_and_respawn_facts_are_retained()
    {
        var world = BufferTestKit.NewWorld();
        var accumulator = new TickEventAccumulator();
        accumulator.Register<ChatMessageEvent>();
        accumulator.Register<DamageDealtEvent>();
        accumulator.Register<EntityDiedEvent>();
        accumulator.Register<EntityRespawnedEvent>();
        accumulator.Register<LevelUpEvent>();
        accumulator.Register<TradeCommittedEvent>();
        var boundary = new BuffersPhaseBoundary(world, accumulator);
        var context = NewContext(world, boundary);

        boundary.OnPhaseEntering(SystemPhase.PostSimulation);
        boundary.Events.Emit(new EntityDiedEvent(EntityHandle.None, null, Tick.Zero));
        boundary.Events.Emit(new EntityRespawnedEvent(EntityHandle.None, default, Tick.Zero));
        boundary.Events.Emit(new DamageDealtEvent(EntityHandle.None, EntityHandle.None, 4, false, Tick.Zero));
        boundary.OnPhaseCompleted(SystemPhase.PostSimulation, in context);

        Assert.Equal(3, accumulator.Count);
        Assert.Equal(1, accumulator.Read<EntityDiedEvent>().Length);
        Assert.Equal(1, accumulator.Read<EntityRespawnedEvent>().Length);
        Assert.Equal(1, accumulator.Read<DamageDealtEvent>().Length);
    }

    /// <summary>The per-type capacity bounds the batch and counts what it refused.</summary>
    [Fact]
    public void The_per_type_capacity_drops_and_counts()
    {
        var world = BufferTestKit.NewWorld();
        var accumulator = new TickEventAccumulator(capacityPerType: 2);
        accumulator.Register<ChatMessageEvent>();
        accumulator.Register<DamageDealtEvent>();
        accumulator.Register<EntityDiedEvent>();
        accumulator.Register<EntityRespawnedEvent>();
        accumulator.Register<LevelUpEvent>();
        accumulator.Register<TradeCommittedEvent>();
        var boundary = new BuffersPhaseBoundary(world, accumulator);
        var context = NewContext(world, boundary);

        boundary.OnPhaseEntering(SystemPhase.Simulation);
        boundary.Events.Emit(new LevelUpEvent(EntityHandle.None, 1, Tick.Zero));
        boundary.Events.Emit(new LevelUpEvent(EntityHandle.None, 2, Tick.Zero));
        boundary.Events.Emit(new LevelUpEvent(EntityHandle.None, 3, Tick.Zero));
        boundary.OnPhaseCompleted(SystemPhase.Simulation, in context);

        boundary.OnPhaseEntering(SystemPhase.PostSimulation);
        boundary.Events.Emit(new LevelUpEvent(EntityHandle.None, 4, Tick.Zero));
        boundary.Events.Emit(new LevelUpEvent(EntityHandle.None, 5, Tick.Zero));
        boundary.OnPhaseCompleted(SystemPhase.PostSimulation, in context);

        Assert.Equal(2, accumulator.CapacityPerType);
        Assert.Equal([1, 2], Levels(accumulator));
        Assert.Equal(2, accumulator.Count);
        Assert.Equal(3, accumulator.DroppedCount);
    }

    /// <summary>A warm capture round allocates nothing per fact.</summary>
    [Fact]
    public void A_warm_capture_allocates_nothing()
    {
        var world = BufferTestKit.NewWorld();
        var accumulator = new TickEventAccumulator();
        accumulator.Register<ChatMessageEvent>();
        accumulator.Register<DamageDealtEvent>();
        accumulator.Register<EntityDiedEvent>();
        accumulator.Register<EntityRespawnedEvent>();
        accumulator.Register<LevelUpEvent>();
        accumulator.Register<TradeCommittedEvent>();
        var boundary = new BuffersPhaseBoundary(world, accumulator);
        var context = NewContext(world, boundary);

        for (var round = 0; round < 3; round++)
        {
            RunPhases(boundary, in context);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        RunPhases(boundary, in context);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(5, accumulator.Count);
        Assert.Equal(0, allocated);
    }

    /// <summary>Runs the enter/complete pair of every phase, emitting one fact per phase.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunPhases(BuffersPhaseBoundary boundary, in SystemContext context)
    {
        boundary.OnPhaseEntering(SystemPhase.Ingress);
        boundary.Events.Emit(new LevelUpEvent(EntityHandle.None, 1, Tick.Zero));
        boundary.OnPhaseCompleted(SystemPhase.Ingress, in context);

        boundary.OnPhaseEntering(SystemPhase.PreSimulation);
        boundary.Events.Emit(new LevelUpEvent(EntityHandle.None, 2, Tick.Zero));
        boundary.OnPhaseCompleted(SystemPhase.PreSimulation, in context);

        boundary.OnPhaseEntering(SystemPhase.Simulation);
        boundary.Events.Emit(new LevelUpEvent(EntityHandle.None, 3, Tick.Zero));
        boundary.OnPhaseCompleted(SystemPhase.Simulation, in context);

        boundary.OnPhaseEntering(SystemPhase.PostSimulation);
        boundary.Events.Emit(new LevelUpEvent(EntityHandle.None, 4, Tick.Zero));
        boundary.OnPhaseCompleted(SystemPhase.PostSimulation, in context);

        boundary.OnPhaseEntering(SystemPhase.Persistence);
        boundary.Events.Emit(new LevelUpEvent(EntityHandle.None, 5, Tick.Zero));
        boundary.OnPhaseCompleted(SystemPhase.Persistence, in context);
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

    /// <summary>Projects the retained level values.</summary>
    private static int[] Levels(TickEventAccumulator accumulator)
    {
        var events = accumulator.Read<LevelUpEvent>();
        var values = new int[events.Length];

        for (var index = 0; index < events.Length; index++)
        {
            values[index] = events[index].NewLevel;
        }

        return values;
    }

    /// <summary>Emits one level-up fact of the given level.</summary>
    private sealed class LevelUpEmitter(int level) : ISystem
    {
        /// <inheritdoc />
        public void Execute(in SystemContext context) =>
            context.Events!.Emit(new LevelUpEvent(EntityHandle.None, level, context.Tick.Tick));
    }

    /// <summary>Emits one fact of each of two types.</summary>
    private sealed class MixedEmitter : ISystem
    {
        /// <inheritdoc />
        public void Execute(in SystemContext context)
        {
            context.Events!.Emit(new LevelUpEvent(EntityHandle.None, 3, context.Tick.Tick));
            context.Events.Emit(
                new TradeCommittedEvent(
                    EntityHandle.None,
                    EntityHandle.None,
                    EntityKey.Empty,
                    EntityKey.Empty,
                    context.Tick.Tick
                )
            );
        }
    }

    /// <summary>Emits a fact and throws before the phase can complete.</summary>
    private sealed class ThrowingSystem : ISystem
    {
        /// <inheritdoc />
        public void Execute(in SystemContext context)
        {
            context.Events!.Emit(new LevelUpEvent(EntityHandle.None, 99, context.Tick.Tick));
            throw new InvalidOperationException("The system failed mid-phase.");
        }
    }
}
