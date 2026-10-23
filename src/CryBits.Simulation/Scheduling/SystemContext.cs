using CryBits.Content.Catalogs;
using CryBits.Core.Time;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Zones;

namespace CryBits.Simulation.Scheduling;

/// <summary>
/// The per-tick context a system receives from the scheduler.
/// </summary>
/// <remarks>
/// <para>
/// The context is a <see langword="ref struct"/>: a system cannot capture it in a field, a lambda, or an
/// async state machine, so it cannot outlive the tick it belongs to. It carries only references the zone
/// already owns, and it holds no mutable state of its own.
/// </para>
/// <para>
/// Everything authoritative comes from here. Time and content identity come from <see cref="Tick"/>;
/// the immutable catalog from <see cref="Content"/>; randomness from <see cref="Random"/>. A system must
/// never consult the wall clock, <c>Random.Shared</c>, <c>Guid.NewGuid</c>, or process-wide state.
/// </para>
/// <para>
/// Commands, events, and structural commands are owned by the zone's <see cref="BuffersPhaseBoundary"/>.
/// They are <see langword="null"/> when the graph runs without a boundary; a system that emits through
/// them is then misconfigured, and a host that needs buffers must attach a boundary to the graph. Reading
/// <see cref="Events"/> is the only same-phase-safe use: it exposes the previous phase's generation and
/// never the phase the system is currently running in.
/// </para>
/// </remarks>
public readonly ref struct SystemContext
{
    /// <summary>Initializes the context of one tick without phase-boundary buffers.</summary>
    /// <param name="world">The world the tick mutates.</param>
    /// <param name="content">The content snapshot pinned for the tick.</param>
    /// <param name="tick">The timing context of the tick.</param>
    /// <param name="spatial">The spatial index of the zone.</param>
    /// <param name="journal">The replication journal of the zone.</param>
    /// <param name="random">The deterministic random streams of the zone.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="tick"/> is a <see langword="default"/> instance: its rate is uninitialized or its
    /// content revision is empty.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="random"/> does not belong to a zone, so the tick cannot derive deterministic
    /// randomness, or the tick and the zone disagree on the world seed or the content revision.
    /// </exception>
    /// <remarks>
    /// A graph built without a phase boundary runs the systems back to back. That is only valid when no
    /// phase-boundary services are attached to the zone, so this overload carries no buffers.
    /// </remarks>
    public SystemContext(
        World world,
        ContentSnapshot content,
        TickContext tick,
        ZoneSpatialIndex spatial,
        ReplicationJournal journal,
        ZoneRandomStreams random)
        : this(world, content, tick, spatial, journal, random, null, null, null)
    {
    }

    /// <summary>Initializes the context of one tick with the buffers of a phase boundary.</summary>
    /// <param name="world">The world the tick mutates.</param>
    /// <param name="content">The content snapshot pinned for the tick.</param>
    /// <param name="tick">The timing context of the tick.</param>
    /// <param name="spatial">The spatial index of the zone.</param>
    /// <param name="journal">The replication journal of the zone.</param>
    /// <param name="random">The deterministic random streams of the zone.</param>
    /// <param name="commands">
    /// The command buffer of the zone, or <see langword="null"/> when the graph has no phase boundary.
    /// </param>
    /// <param name="events">
    /// The event buffer of the zone, or <see langword="null"/> when the graph has no phase boundary.
    /// </param>
    /// <param name="structural">
    /// The structural command buffer of the zone, or <see langword="null"/> when the graph has no phase
    /// boundary.
    /// </param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="tick"/> is a <see langword="default"/> instance: its rate is uninitialized or its
    /// content revision is empty.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="random"/> does not belong to a zone, so the tick cannot derive deterministic
    /// randomness, or the tick and the zone disagree on the world seed or the content revision.
    /// </exception>
    public SystemContext(
        World world,
        ContentSnapshot content,
        TickContext tick,
        ZoneSpatialIndex spatial,
        ReplicationJournal journal,
        ZoneRandomStreams random,
        CommandBuffer? commands,
        EventBuffer? events,
        StructuralCommandBuffer? structural)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(spatial);
        ArgumentNullException.ThrowIfNull(journal);

        tick.ThrowIfInvalid();

        if (random.Zone.IsEmpty)
        {
            throw new ArgumentException(
                "The random streams must belong to a zone; an empty zone identity cannot seed a deterministic tick.",
                nameof(random));
        }

        if (random.WorldSeed != tick.WorldSeed)
        {
            throw new ArgumentException(
                $"The random streams are seeded with {random.WorldSeed} but the tick declares the world seed {tick.WorldSeed}; a tick must draw from the seed it declares.",
                nameof(random));
        }

        if (content.Revision != tick.ContentRevision)
        {
            throw new ArgumentException(
                $"The content snapshot is pinned at revision {content.Revision} but the tick declares revision {tick.ContentRevision}; a tick must run against the revision it declares.",
                nameof(content));
        }

        World = world;
        Content = content;
        Tick = tick;
        Spatial = spatial;
        Journal = journal;
        Random = random;
        Commands = commands;
        Events = events;
        Structural = structural;
    }

    /// <summary>The world the tick mutates.</summary>
    public World World { get; }

    /// <summary>The immutable content snapshot pinned for the tick.</summary>
    /// <remarks>
    /// The snapshot cannot change while the tick runs; a publish becomes visible at the next tick's
    /// <see cref="SystemContext"/>. A system must not mutate or replace it.
    /// </remarks>
    public ContentSnapshot Content { get; }

    /// <summary>The timing context of the tick: tick number, rate, content revision, and world seed.</summary>
    public TickContext Tick { get; }

    /// <summary>The spatial index of the zone.</summary>
    /// <remarks>
    /// The index is explicit, not a subscription: a system that moves or spawns entities updates it at
    /// the call site.
    /// </remarks>
    public ZoneSpatialIndex Spatial { get; }

    /// <summary>The replication journal of the zone.</summary>
    /// <remarks>
    /// The journal is appended once per tick by the zone, after the systems of the tick ran. A system must
    /// not append frames itself.
    /// </remarks>
    public ReplicationJournal Journal { get; }

    /// <summary>The deterministic random streams of the zone.</summary>
    /// <remarks>
    /// Derive a generator from <see cref="ZoneRandomStreams.For"/> with the current tick and a stable
    /// stream identifier, keep it in a local, and pass it by reference. Do not keep it across ticks.
    /// </remarks>
    public ZoneRandomStreams Random { get; }

    /// <summary>The command buffer of the zone, or <see langword="null"/> when the graph has no boundary.</summary>
    /// <remarks>
    /// A system appends the commands it wants the tick to consider; it never applies or clears them. The
    /// host owns the buffer's lifetime, sorts ingress commands before adding them, and clears it once the
    /// commands of the tick have been consumed.
    /// </remarks>
    public CommandBuffer? Commands { get; }

    /// <summary>The event buffer of the zone, or <see langword="null"/> when the graph has no boundary.</summary>
    /// <remarks>
    /// <see cref="Buffers.EventBuffer.Emit{T}"/> stages a fact for the next phase;
    /// <see cref="Buffers.EventBuffer.Read{T}"/> exposes the generation of the previous phase. A system
    /// never sees an event emitted by another system of the phase it is running in.
    /// </remarks>
    public EventBuffer? Events { get; }

    /// <summary>
    /// The structural command buffer of the zone, or <see langword="null"/> when the graph has no
    /// boundary.
    /// </summary>
    /// <remarks>
    /// Spawns, destroys, component adds, and component removes are requests applied at the next phase
    /// boundary, so the entity set never changes while a system iterates it.
    /// </remarks>
    public StructuralCommandBuffer? Structural { get; }
}
