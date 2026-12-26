using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Ecs;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

using CryBits.Simulation.Snapshots;

namespace CryBits.Simulation.Ecs;

/// <summary>One entity's changed components in one committed tick.</summary>
/// <param name="Handle">The entity.</param>
/// <param name="ChangedComponents">The components written in the tick.</param>
public readonly record struct EntityChange(EntityHandle Handle, BitSet256 ChangedComponents);

/// <summary>What one committed tick changed.</summary>
/// <param name="Tick">The committed tick.</param>
/// <param name="Changes">The changed entities, in handle order.</param>
/// <param name="Structural">The entities and components created and removed.</param>
public readonly record struct ReplicationFrame(
    Tick Tick,
    ImmutableArray<EntityChange> Changes,
    ImmutableArray<StructuralChange> Structural);

/// <summary>
/// For every entity, the last committed tick that wrote each of its components: what replication needs to
/// say what a client that is some ticks behind has not seen, however far behind it is.
/// </summary>
/// <remarks>
/// An aborted tick leaves changes in the world that were never committed, so the table cannot answer for
/// them. It raises <see cref="Epoch"/> instead: a client whose state is from an earlier epoch needs a full
/// snapshot.
/// </remarks>
public sealed class ChangeTable
{
    private static readonly Comparer<EntityChange> HandleOrder =
        Comparer<EntityChange>.Create(static (left, right) => left.Handle.CompareTo(right.Handle));

    private readonly List<EntityChange> _sorted = [];
    private readonly Dictionary<EntityHandle, int> _indices = [];
    private Row[] _rows = [];
    private long _watermark = -1;

    /// <summary>Raised by every aborted tick.</summary>
    public int Epoch { get; private set; }

    /// <summary>The last committed tick, or <see langword="null"/> before the first one and after an abort.</summary>
    public ReplicationFrame? Latest { get; private set; }

    /// <summary>Records one committed tick.</summary>
    /// <param name="frame">What the tick changed.</param>
    /// <exception cref="ArgumentException">The tick is not newer than the last one the table saw.</exception>
    public void Commit(ReplicationFrame frame)
    {
        if (frame.Tick.Value <= _watermark)
        {
            throw new ArgumentException(
                $"The change table already consumed tick {_watermark}; {frame.Tick.Value} is not newer.",
                nameof(frame));
        }

        var normalized = new ReplicationFrame(
            frame.Tick,
            Coalesce(frame.Changes),
            frame.Structural.IsDefault ? [] : frame.Structural);

        foreach (EntityChange change in normalized.Changes)
        {
            Record(change, frame.Tick.Value);
        }

        Latest = normalized;
        _watermark = frame.Tick.Value;
    }

    /// <summary>Consumes a tick that was abandoned: what it wrote is unknown from here on.</summary>
    /// <param name="tick">The aborted tick.</param>
    public void Invalidate(Tick tick)
    {
        Epoch++;
        Latest = null;
        _watermark = Math.Max(_watermark, tick.Value);
    }

    /// <summary>The components of an entity written after a tick.</summary>
    /// <param name="handle">The entity.</param>
    /// <param name="tick">The last tick the caller has seen.</param>
    public BitSet256 ChangedSince(EntityHandle handle, long tick)
    {
        BitSet256 changed = default;
        if (handle.Index >= (uint)_rows.Length)
        {
            return changed;
        }

        ref Row row = ref _rows[handle.Index];
        if (row.Handle != handle || row.Last <= tick)
        {
            return changed;
        }

        foreach (int id in row.Written)
        {
            if (row.Ticks[id] > tick)
            {
                changed.Set(id);
            }
        }

        return changed;
    }

    private void Record(in EntityChange change, long tick)
    {
        int slot = checked((int)change.Handle.Index);
        if (slot >= _rows.Length)
        {
            Array.Resize(ref _rows, Math.Max(slot + 1, Math.Max(64, _rows.Length * 2)));
        }

        ref Row row = ref _rows[slot];
        if (row.Handle != change.Handle)
        {
            // The slot was reused: nothing recorded about the previous entity applies to this one.
            row.Handle = change.Handle;
            row.Written = default;
        }

        row.Last = tick;
        foreach (int id in change.ChangedComponents)
        {
            if (row.Ticks is null || id >= row.Ticks.Length)
            {
                Array.Resize(ref row.Ticks, (id | 15) + 1);
            }

            row.Ticks[id] = tick;
            row.Written.Set(id);
        }
    }

    private ImmutableArray<EntityChange> Coalesce(ImmutableArray<EntityChange> changes)
    {
        if (changes.IsDefaultOrEmpty)
        {
            return [];
        }

        _sorted.Clear();
        _indices.Clear();
        foreach (EntityChange change in changes)
        {
            if (_indices.TryGetValue(change.Handle, out int index))
            {
                _sorted[index] = change;
                continue;
            }

            _indices.Add(change.Handle, _sorted.Count);
            _sorted.Add(change);
        }

        _sorted.Sort(HandleOrder);
        return ImmutableArray.Create(CollectionsMarshal.AsSpan(_sorted));
    }

    private struct Row
    {
        public EntityHandle Handle;
        public long Last;
        public BitSet256 Written;
        public long[] Ticks;
    }
}
