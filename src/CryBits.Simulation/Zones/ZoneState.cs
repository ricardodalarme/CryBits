using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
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
/// a journal, a tick, or a random stream with another zone, and it references no other zone.
/// </para>
/// <para>
/// The zone does not run systems yet. The scheduler executes them between <see cref="BeginTick"/> and
/// <see cref="EndTick"/>; the zone only advances time, pins the content snapshot for the tick, and
/// turns the world's change set into exactly one replication frame. A tick that cannot be completed is
/// released with <see cref="AbortTick"/>, never left open.
/// </para>
/// <para>
/// The content snapshot is captured when a tick begins and cannot change while it runs. A publish that
/// lands mid-tick becomes visible at the next <see cref="BeginTick"/>, never in the middle of a frame.
/// </para>
/// <para>
/// Randomness is derived from <see cref="WorldSeed"/> through <see cref="Random"/>; see
/// <see cref="ZoneRandomStreams"/> for why systems must not reach for process-wide random state.
/// </para>
/// </remarks>
public sealed class ZoneState
{
    private Tick _tick;
    private bool _tickOpen;
    private bool _tickStarted;

    /// <summary>Initializes a zone with its own world, spatial index, and journal.</summary>
    /// <param name="id">The stable zone identity.</param>
    /// <param name="content">The content snapshot the zone starts on.</param>
    /// <param name="worldSeed">
    /// The world seed the zone derives its random streams from. Must be constant for the lifetime of the
    /// world; hosts pass the real seed and only tests rely on the neutral zero default.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="id"/> is <see cref="ZoneId.Empty"/>.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="content"/> is <see langword="null"/>.</exception>
    public ZoneState(ZoneId id, ContentSnapshot content, ulong worldSeed = 0)
        : this(id, new World(), content, new ZoneSpatialIndex(), new ReplicationJournal(), worldSeed)
    {
    }

    /// <summary>Initializes a zone around an existing world, spatial index, and journal.</summary>
    /// <param name="id">The stable zone identity.</param>
    /// <param name="world">The world the zone owns.</param>
    /// <param name="content">The content snapshot the zone starts on.</param>
    /// <param name="spatial">The spatial index of the zone.</param>
    /// <param name="journal">The replication journal of the zone.</param>
    /// <param name="worldSeed">
    /// The world seed the zone derives its random streams from. Must be constant for the lifetime of the
    /// world; hosts pass the real seed and only tests rely on the neutral zero default.
    /// </param>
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
        ReplicationJournal journal,
        ulong worldSeed = 0)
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
        WorldSeed = worldSeed;
        Random = new ZoneRandomStreams(worldSeed, id);
        _tick = world.Tick;
    }

    /// <summary>The stable identity of the zone.</summary>
    public ZoneId Id { get; }

    /// <summary>The one map this zone is a copy of, or empty for a shared zone.</summary>
    public MapId CopyOf { get; init; }

    /// <summary>Whether this zone runs a map.</summary>
    /// <param name="map">The map to ask about.</param>
    public bool Simulates(MapDefinition map)
    {
        ArgumentNullException.ThrowIfNull(map);
        return CopyOf.IsEmpty ? map.Zone == Id && map.Copy.IsShared : map.Id == CopyOf;
    }

    /// <summary>The world seed the zone derives its random streams from.</summary>
    public ulong WorldSeed { get; }

    /// <summary>The deterministic random streams of the zone.</summary>
    /// <remarks>
    /// Systems derive every draw from here with <see cref="ZoneRandomStreams.For"/> instead of using
    /// <c>Random.Shared</c>, an unseeded <c>System.Random</c>, or any other process state. See
    /// <see cref="ZoneRandomStreams"/> for why the stream must be per zone, per tick, and per system.
    /// </remarks>
    public ZoneRandomStreams Random { get; }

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

    /// <summary>
    /// Returns <see langword="true"/> between <see cref="BeginTick"/> and <see cref="EndTick"/> or
    /// <see cref="AbortTick"/>.
    /// </summary>
    public bool IsTickOpen => _tickOpen;

    /// <summary>Begins a tick, advances time, and pins the content snapshot for the tick.</summary>
    /// <param name="tick">The tick that is about to be simulated.</param>
    /// <param name="content">The content snapshot the tick runs against.</param>
    /// <exception cref="ArgumentNullException"><paramref name="content"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">A tick is already in progress.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="tick"/> has already been consumed, precedes the current tick, or does not advance
    /// past it.
    /// </exception>
    /// <remarks>
    /// The very first tick may equal the world's starting tick, so a zone can begin at
    /// <see cref="Tick.Zero"/>. Every later tick must increase: re-beginning a consumed tick would append
    /// a second frame for a tick the journal already holds, which would then fail at
    /// <see cref="EndTick"/> and leave the tick open.
    /// </remarks>
    public void BeginTick(Tick tick, ContentSnapshot content)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (_tickOpen)
        {
            throw new InvalidOperationException("A tick is already in progress; call EndTick or AbortTick first.");
        }

        if (_tickStarted && tick.Value <= _tick.Value)
        {
            throw new ArgumentOutOfRangeException(
                nameof(tick),
                tick.Value,
                $"The tick must advance past {_tick.Value}; {tick.Value} was already consumed.");
        }

        World.AdvanceTick(tick);
        _tick = tick;
        Content = content;
        _tickOpen = true;
        _tickStarted = true;
    }

    /// <summary>Ends the tick by appending exactly one frame and clearing the change set.</summary>
    /// <exception cref="InvalidOperationException">No tick is in progress.</exception>
    /// <remarks>
    /// The frame is built from <see cref="World"/>'s current change set and appended before the set is
    /// cleared, so a rejected append leaves the tick open and the changes intact. A rejected append is not
    /// recovered by retrying <see cref="EndTick"/> at the same tick, because the journal still rejects it;
    /// <see cref="AbortTick"/> is the recovery path. Systems are not run here; the scheduler owns their
    /// execution.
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

    /// <summary>Abandons the open tick without appending a frame and discards its changes.</summary>
    /// <exception cref="InvalidOperationException">No tick is in progress.</exception>
    /// <remarks>
    /// <para>
    /// The escape hatch for a scheduler that failed mid-tick: the half-run changes are dropped instead of
    /// replicated, and the zone is left able to begin the next tick. It is also the recovery path when
    /// <see cref="EndTick"/> rejects its append, so <see cref="IsTickOpen"/> can never wedge.
    /// </para>
    /// <para>
    /// The aborted tick still counts as consumed time: the zone's tick is not rewound, so the next
    /// <see cref="BeginTick"/> must advance past it.
    /// </para>
    /// <para>
    /// The aborted tick's changes are not replicated and never will be, so the journal is invalidated
    /// through that tick: a consumer whose baseline is at or before it must receive a keyframe instead of
    /// an empty delta. That is why an abort also drops the previously retained frames.
    /// </para>
    /// <para>
    /// The aborted tick must never be used as a snapshot, keyframe, join, or delta baseline. A host that
    /// needs a baseline after a failed tick uses the next tick it will actually simulate and replicate;
    /// the aborted tick is consumed time, not a usable replica state.
    /// </para>
    /// </remarks>
    public void AbortTick()
    {
        if (!_tickOpen)
        {
            throw new InvalidOperationException("No tick is in progress; call BeginTick first.");
        }

        Journal.InvalidateThrough(_tick);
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
