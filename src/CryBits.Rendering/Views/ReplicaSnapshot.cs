using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Presentation.Views;

/// <summary>
/// One decoded snapshot offered to the presentation replica.
/// </summary>
/// <remarks>
/// <para>
/// The snapshot is the presentation-level shape of a wire snapshot: the sequence and ack fields plus
/// the spawn, update, and despawn records already decoded into view values. The client runtime maps
/// the protocol snapshot onto this type, which is why the presentation package never references the
/// protocol, the simulation, or the transport.
/// </para>
/// <para>
/// The record collections are owned by the caller and must not be mutated after the snapshot is
/// built; the replica reads them once, in apply order.
/// </para>
/// </remarks>
public sealed class ReplicaSnapshot
{
    /// <summary>Creates a snapshot.</summary>
    /// <param name="serverTick">The simulation tick the snapshot was built on.</param>
    /// <param name="snapshotSequence">The monotonic sequence of the snapshot.</param>
    /// <param name="baselineSequence">The snapshot sequence the records are encoded against.</param>
    /// <param name="ackInputSequence">The last client command sequence the server processed.</param>
    /// <param name="keyframe">Whether the snapshot is a full keyframe.</param>
    /// <param name="spawns">The spawn records.</param>
    /// <param name="updates">The update records.</param>
    /// <param name="despawns">The despawn records.</param>
    /// <exception cref="ArgumentNullException">A record collection is <see langword="null"/>.</exception>
    public ReplicaSnapshot(
        ulong serverTick,
        uint snapshotSequence,
        uint baselineSequence,
        uint ackInputSequence,
        bool keyframe,
        IReadOnlyList<ReplicaSpawn> spawns,
        IReadOnlyList<ReplicaUpdate> updates,
        IReadOnlyList<ReplicaDespawn> despawns)
    {
        ArgumentNullException.ThrowIfNull(spawns);
        ArgumentNullException.ThrowIfNull(updates);
        ArgumentNullException.ThrowIfNull(despawns);

        ServerTick = serverTick;
        SnapshotSequence = snapshotSequence;
        BaselineSequence = baselineSequence;
        AckInputSequence = ackInputSequence;
        Keyframe = keyframe;
        Spawns = spawns;
        Updates = updates;
        Despawns = despawns;
    }

    /// <summary>The simulation tick the snapshot was built on.</summary>
    public ulong ServerTick { get; }

    /// <summary>The monotonic sequence of the snapshot.</summary>
    public uint SnapshotSequence { get; }

    /// <summary>The snapshot sequence the records are encoded against.</summary>
    public uint BaselineSequence { get; }

    /// <summary>The last client command sequence the server processed.</summary>
    public uint AckInputSequence { get; }

    /// <summary>Whether the snapshot is a full keyframe.</summary>
    public bool Keyframe { get; }

    /// <summary>The spawn records, in wire order.</summary>
    public IReadOnlyList<ReplicaSpawn> Spawns { get; }

    /// <summary>The update records, in wire order.</summary>
    public IReadOnlyList<ReplicaUpdate> Updates { get; }

    /// <summary>The despawn records, in wire order.</summary>
    public IReadOnlyList<ReplicaDespawn> Despawns { get; }

    /// <summary>Creates an empty delta snapshot, useful as a heartbeat.</summary>
    /// <param name="serverTick">The simulation tick the snapshot was built on.</param>
    /// <param name="snapshotSequence">The sequence of the snapshot.</param>
    /// <param name="baselineSequence">The baseline the snapshot was encoded against.</param>
    /// <param name="ackInputSequence">The last processed client command sequence.</param>
    /// <returns>A snapshot with no records.</returns>
    public static ReplicaSnapshot EmptyDelta(
        ulong serverTick,
        uint snapshotSequence,
        uint baselineSequence,
        uint ackInputSequence)
    {
        return new ReplicaSnapshot(
            serverTick,
            snapshotSequence,
            baselineSequence,
            ackInputSequence,
            keyframe: false,
            Array.Empty<ReplicaSpawn>(),
            Array.Empty<ReplicaUpdate>(),
            Array.Empty<ReplicaDespawn>());
    }
}

/// <summary>
/// The outcome of offering a snapshot to the presentation replica.
/// </summary>
public enum ReplicaApplyStatus : byte
{
    /// <summary>The snapshot was applied and the replica advanced.</summary>
    Applied = 0,

    /// <summary>The snapshot was not newer than the replica and was discarded untouched.</summary>
    Superseded = 1,

    /// <summary>The snapshot violates the replica protocol, so the client must request a keyframe.</summary>
    RequiresKeyframe = 2,
}

/// <summary>
/// Result of applying a snapshot to the presentation replica.
/// </summary>
/// <param name="Status">What happened to the snapshot.</param>
/// <param name="SnapshotSequence">The snapshot sequence the result refers to.</param>
/// <param name="Spawned">Entities created by the snapshot.</param>
/// <param name="Updated">Entities updated by the snapshot.</param>
/// <param name="Despawned">Entities removed by the snapshot.</param>
/// <param name="DroppedSpawns">Spawn records dropped because they carried no usable position.</param>
/// <param name="IgnoredUpdates">
/// Update records tolerated for an alias the client knows but cannot render.
/// </param>
public readonly record struct ReplicaApplyResult(
    ReplicaApplyStatus Status,
    uint SnapshotSequence,
    int Spawned,
    int Updated,
    int Despawned,
    int DroppedSpawns,
    int IgnoredUpdates)
{
    /// <summary>Returns whether the snapshot was applied.</summary>
    public bool Applied => Status == ReplicaApplyStatus.Applied;

    /// <summary>Returns whether the client must request a keyframe.</summary>
    public bool RequiresKeyframe => Status == ReplicaApplyStatus.RequiresKeyframe;

    /// <summary>Returns whether the snapshot was older than the replica.</summary>
    public bool Superseded => Status == ReplicaApplyStatus.Superseded;

    /// <summary>Creates a superseded result.</summary>
    /// <param name="snapshotSequence">The rejected snapshot sequence.</param>
    /// <returns>A result with no counts.</returns>
    public static ReplicaApplyResult SupersededResult(uint snapshotSequence) =>
        new(ReplicaApplyStatus.Superseded, snapshotSequence, 0, 0, 0, 0, 0);

    /// <summary>Creates a result that asks for a keyframe.</summary>
    /// <param name="snapshotSequence">The violating snapshot sequence.</param>
    /// <returns>A result with no counts.</returns>
    public static ReplicaApplyResult KeyframeRequired(uint snapshotSequence) =>
        new(ReplicaApplyStatus.RequiresKeyframe, snapshotSequence, 0, 0, 0, 0, 0);
}

/// <summary>
/// One authoritative sample of a replicated value, tagged with the tick it belongs to.
/// </summary>
/// <typeparam name="T">The replicated view value.</typeparam>
/// <param name="Tick">The simulation tick of the sample.</param>
/// <param name="Sequence">The snapshot sequence that produced the sample.</param>
/// <param name="Value">The sampled value.</param>
public readonly record struct SnapshotSample<T>(ulong Tick, uint Sequence, T Value)
{
    /// <summary>Returns a copy of the sample with a different value.</summary>
    /// <param name="value">The replacement value.</param>
    /// <returns>The same sample identity with <paramref name="value"/>.</returns>
    public SnapshotSample<T> WithValue(T value) => new(Tick, Sequence, value);
}

/// <summary>
/// A bounded, tick-ordered history of authoritative samples for one entity.
/// </summary>
/// <remarks>
/// <para>
/// The history keeps the newest <see cref="Capacity"/> samples, oldest first, so interpolation can
/// find the two samples surrounding a render time. A sample whose tick matches the newest tick
/// replaces it, because two snapshots built on the same tick describe the same instant and the later
/// sequence is the better answer.
/// </para>
/// <para>
/// A sample older than or equal to the newest tick replaces the newest sample instead of being
/// inserted, so a late, duplicate, or regressing snapshot cannot reorder the history: equal ticks
/// describe the same instant and the later sequence wins, and an older tick can only ever describe
/// state the newest sample has already superseded.
/// </para>
/// <para>
/// Only the replica builds a history: the mutators are internal, and <see cref="Samples"/> is a
/// read-only wrapper over the buffer, so a renderer cannot corrupt interpolation by writing into the
/// sample list.
/// </para>
/// </remarks>
/// <typeparam name="T">The replicated view value.</typeparam>
public sealed class SnapshotHistory<T>
{
    /// <summary>The number of samples a replica keeps for interpolation.</summary>
    public const int DefaultCapacity = 3;

    private readonly List<SnapshotSample<T>> _samples;
    private readonly ReadOnlyCollection<SnapshotSample<T>> _view;

    /// <summary>Creates a history with the default capacity.</summary>
    internal SnapshotHistory()
        : this(DefaultCapacity)
    {
    }

    /// <summary>Creates a history with an explicit capacity.</summary>
    /// <param name="capacity">The maximum number of samples to retain; must be at least two.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is smaller than two.</exception>
    internal SnapshotHistory(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 2);

        Capacity = capacity;
        _samples = new List<SnapshotSample<T>>(capacity);
        _view = _samples.AsReadOnly();
    }

    /// <summary>The maximum number of retained samples.</summary>
    public int Capacity { get; }

    /// <summary>The number of retained samples.</summary>
    public int Count => _samples.Count;

    /// <summary>The retained samples, oldest first.</summary>
    /// <remarks>
    /// The wrapper is live but read-only: it reflects later additions and evictions yet cannot be cast
    /// to a mutable collection. Never retain a reference to it across an <c>Apply</c>.
    /// </remarks>
    public IReadOnlyList<SnapshotSample<T>> Samples => _view;

    /// <summary>The tick of the oldest retained sample, or zero when the history is empty.</summary>
    public ulong OldestTick => _samples.Count != 0 ? _samples[0].Tick : 0;

    /// <summary>The tick of the newest retained sample, or zero when the history is empty.</summary>
    public ulong NewestTick => _samples.Count != 0 ? _samples[^1].Tick : 0;

    /// <summary>Returns whether the history holds a sample.</summary>
    public bool HasSamples => _samples.Count != 0;

    /// <summary>The oldest retained sample.</summary>
    /// <exception cref="InvalidOperationException">The history is empty.</exception>
    public SnapshotSample<T> Oldest =>
        _samples.Count != 0
            ? _samples[0]
            : throw new InvalidOperationException("The history has no samples.");

    /// <summary>The newest retained sample.</summary>
    /// <exception cref="InvalidOperationException">The history is empty.</exception>
    public SnapshotSample<T> Newest =>
        _samples.Count != 0
            ? _samples[^1]
            : throw new InvalidOperationException("The history has no samples.");

    /// <summary>Adds a sample, keeping the history bounded and tick-ordered.</summary>
    /// <param name="tick">The simulation tick of the sample.</param>
    /// <param name="sequence">The snapshot sequence that produced the sample.</param>
    /// <param name="value">The sampled value.</param>
    /// <remarks>
    /// A sample older than or equal to the newest tick replaces the newest sample instead of being
    /// inserted, so a late or duplicate snapshot cannot reorder the history.
    /// </remarks>
    internal void Add(ulong tick, uint sequence, T value)
    {
        if (_samples.Count != 0 && tick <= _samples[^1].Tick)
        {
            _samples[^1] = new SnapshotSample<T>(tick, sequence, value);
            return;
        }

        _samples.Add(new SnapshotSample<T>(tick, sequence, value));

        while (_samples.Count > Capacity)
        {
            _samples.RemoveAt(0);
        }
    }

    /// <summary>Drops every sample.</summary>
    internal void Clear() => _samples.Clear();

    /// <summary>Gets a retained sample by index, oldest first.</summary>
    /// <param name="index">The zero-based index from the oldest sample.</param>
    /// <param name="sample">The sample when the index is in range.</param>
    /// <returns><see langword="true"/> when the index is in range.</returns>
    public bool TryGetSample(int index, [NotNullWhen(true)] out SnapshotSample<T>? sample)
    {
        if ((uint)index < (uint)_samples.Count)
        {
            sample = _samples[index];
            return true;
        }

        sample = null;
        return false;
    }
}
