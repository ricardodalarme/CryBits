using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using CryBits.Rendering.Views;

namespace CryBits.Client.Replication;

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
        : this(DefaultCapacity) { }

    /// <summary>Creates a history with an explicit capacity.</summary>
    /// <param name="capacity">The maximum number of samples to retain; must be at least two.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is smaller than two.</exception>
    internal SnapshotHistory(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 2);

        Capacity = capacity;
        _samples = [with(capacity)];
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
        _samples.Count != 0 ? _samples[0] : throw new InvalidOperationException("The history has no samples.");

    /// <summary>The newest retained sample.</summary>
    /// <exception cref="InvalidOperationException">The history is empty.</exception>
    public SnapshotSample<T> Newest =>
        _samples.Count != 0 ? _samples[^1] : throw new InvalidOperationException("The history has no samples.");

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
