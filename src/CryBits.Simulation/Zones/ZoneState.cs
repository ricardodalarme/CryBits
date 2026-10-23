using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Snapshots;
using System.Collections.Immutable;

namespace CryBits.Simulation.Zones;

/// <summary>
/// The state of one simulated zone: one world, one spatial index, one journal, and one tick.
/// </summary>
/// <remarks>
/// <para>
/// A zone is the unit of authoritative simulation ownership. It never shares a world, a spatial index,
/// a journal, or a tick with another zone, and it references no other zone.
/// </para>
/// <para>
/// The zone does not run systems yet. The scheduler executes them between <see cref="BeginTick"/> and
/// <see cref="EndTick"/>; the zone only advances time, pins the content snapshot for the tick, and
/// turns the world's change set into exactly one replication frame.
/// </para>
/// <para>
/// The content snapshot is captured when a tick begins and cannot change while it runs. A publish that
/// lands mid-tick becomes visible at the next <see cref="BeginTick"/>, never in the middle of a frame.
/// </para>
/// </remarks>
public sealed class ZoneState
{
    private Tick _tick;
    private bool _tickOpen;

    /// <summary>Initializes a zone with its own world, spatial index, and journal.</summary>
    /// <param name="id">The stable zone identity.</param>
    /// <param name="content">The content snapshot the zone starts on.</param>
    /// <exception cref="ArgumentException"><paramref name="id"/> is <see cref="ZoneId.Empty"/>.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="content"/> is <see langword="null"/>.</exception>
    public ZoneState(ZoneId id, ContentSnapshot content)
        : this(id, new World(), content, new ZoneSpatialIndex(), new ReplicationJournal())
    {
    }

    /// <summary>Initializes a zone around an existing world, spatial index, and journal.</summary>
    /// <param name="id">The stable zone identity.</param>
    /// <param name="world">The world the zone owns.</param>
    /// <param name="content">The content snapshot the zone starts on.</param>
    /// <param name="spatial">The spatial index of the zone.</param>
    /// <param name="journal">The replication journal of the zone.</param>
    /// <exception cref="ArgumentException"><paramref name="id"/> is <see cref="ZoneId.Empty"/>.</exception>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <remarks>
    /// The caller hands over ownership: the world, index, and journal must not be used by another zone
    /// or mutated outside the zone's tick.
    /// </remarks>
    public ZoneState(
        ZoneId id,
        World world,
        ContentSnapshot content,
        ZoneSpatialIndex spatial,
        ReplicationJournal journal)
    {
        if (id.IsEmpty)
        {
            throw new ArgumentException("A zone identity must not be empty.", nameof(id));
        }

        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(spatial);
        ArgumentNullException.ThrowIfNull(journal);

        Id = id;
        World = world;
        Content = content;
        Spatial = spatial;
        Journal = journal;
        _tick = world.Tick;
    }

    /// <summary>The stable identity of the zone.</summary>
    public ZoneId Id { get; }

    /// <summary>The world the zone owns.</summary>
    public World World { get; }

    /// <summary>The content snapshot pinned for the current tick.</summary>
    public ContentSnapshot Content { get; private set; }

    /// <summary>The spatial index of the zone.</summary>
    public ZoneSpatialIndex Spatial { get; }

    /// <summary>The replication journal of the zone.</summary>
    public ReplicationJournal Journal { get; }

    /// <summary>The current simulation tick.</summary>
    public Tick Tick => _tick;

    /// <summary>Returns <see langword="true"/> between <see cref="BeginTick"/> and <see cref="EndTick"/>.</summary>
    public bool IsTickOpen => _tickOpen;

    /// <summary>Begins a tick, advances time, and pins the content snapshot for the tick.</summary>
    /// <param name="tick">The tick that is about to be simulated.</param>
    /// <param name="content">The content snapshot the tick runs against.</param>
    /// <exception cref="ArgumentNullException"><paramref name="content"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">A tick is already in progress.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="tick"/> precedes the current tick.
    /// </exception>
    public void BeginTick(Tick tick, ContentSnapshot content)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (_tickOpen)
        {
            throw new InvalidOperationException("A tick is already in progress; call EndTick first.");
        }

        World.AdvanceTick(tick);
        _tick = tick;
        Content = content;
        _tickOpen = true;
    }

    /// <summary>Ends the tick by appending exactly one frame and clearing the change set.</summary>
    /// <exception cref="InvalidOperationException">No tick is in progress.</exception>
    /// <remarks>
    /// The frame is built from <see cref="World"/>'s current change set and appended before the set is
    /// cleared, so a rejected append leaves the tick open and the changes intact for a retry. Systems
    /// are not run here; the scheduler owns their execution.
    /// </remarks>
    public void EndTick()
    {
        if (!_tickOpen)
        {
            throw new InvalidOperationException("No tick is in progress; call BeginTick first.");
        }

        Journal.Append(BuildFrame());
        World.Changes.Clear();
        _tickOpen = false;
    }

    /// <summary>Builds the replication frame from the current change set.</summary>
    private ReplicationFrame BuildFrame()
    {
        var changes = World.Changes;
        var dirty = changes.DirtyIndices;

        var builder = ImmutableArray.CreateBuilder<EntityChange>(dirty.Length);
        for (var i = 0; i < dirty.Length; i++)
        {
            var index = dirty[i];
            if (World.Entities.TryGetHandle(index, out var handle))
            {
                builder.Add(new EntityChange(handle, changes.ComponentMask(index)));
            }
        }

        return new ReplicationFrame(
            _tick,
            builder.ToImmutable(),
            ImmutableArray.Create(changes.StructuralChanges));
    }
}
