using CryBits.Content.Catalogs;
using CryBits.Core.Time;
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
/// Command and event buffers are owned by W4-F and will be added to this type; the shape is additive.
/// </para>
/// </remarks>
public readonly ref struct SystemContext
{
    /// <summary>Initializes the context of one tick.</summary>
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
    /// randomness.
    /// </exception>
    public SystemContext(
        World world,
        ContentSnapshot content,
        TickContext tick,
        ZoneSpatialIndex spatial,
        ReplicationJournal journal,
        ZoneRandomStreams random)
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

        World = world;
        Content = content;
        Tick = tick;
        Spatial = spatial;
        Journal = journal;
        Random = random;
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
}
