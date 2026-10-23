using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Ecs;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace CryBits.Simulation.Snapshots;

/// <summary>
/// One entity and the components that changed on it during a tick.
/// </summary>
/// <param name="Handle">The process-local handle of the changed entity.</param>
/// <param name="ChangedComponents">The mask of component identities that changed.</param>
public readonly record struct EntityChange(EntityHandle Handle, BitSet256 ChangedComponents);

/// <summary>
/// The immutable replication record of one simulated tick.
/// </summary>
/// <remarks>
/// <see cref="Changes"/> holds at most one entry per entity, ascending by handle.
/// <see cref="Structural"/> preserves the order in which spawns, despawns, and component membership
/// changes were recorded. Both arrays are immutable, so a consumer can retain a frame without copying
/// it and no consumer can mutate the journal through it.
/// </remarks>
/// <param name="Tick">The tick that produced the changes.</param>
/// <param name="Changes">The coalesced component changes of the tick.</param>
/// <param name="Structural">The structural changes of the tick, in recording order.</param>
public readonly record struct ReplicationFrame(
    Tick Tick,
    ImmutableArray<EntityChange> Changes,
    ImmutableArray<StructuralChange> Structural);

/// <summary>
/// A bounded, tick-ordered journal of replication frames.
/// </summary>
/// <remarks>
/// <para>
/// The zone appends exactly one frame per tick after its systems run. Frames are retained in a ring
/// of <see cref="Capacity"/> entries; when the ring is full the oldest frame is evicted, so a client
/// whose baseline predates the retained window must receive a keyframe instead of a delta.
/// </para>
/// <para>
/// Ticks are strictly increasing. Appending a tick that the journal already consumed, whether a retained
/// frame, a cleared frame, or an invalidated tick, is rejected. Changes are coalesced per entity: a duplicate
/// handle within a frame keeps only its latest component mask, and the surviving changes are ordered
/// ascending by handle. Structural changes are preserved in recording order because their sequence is
/// itself a fact.
/// </para>
/// <para>
/// The journal is owned by one zone and is mutated only by the tick thread. The scratch state used
/// for coalescing is reused across appends so that appending does not allocate beyond the immutable
/// frame itself.
/// </para>
/// </remarks>
public sealed class ReplicationJournal
{
    /// <summary>The default number of retained frames.</summary>
    public const int DefaultCapacity = 256;

    private readonly ReplicationFrame[] _frames;
    private readonly List<EntityChange> _coalesceBuffer = [];
    private readonly Dictionary<EntityHandle, int> _coalesceIndices = [];
    private readonly IComparer<EntityChange> _handleOrder;

    private int _start;
    private int _count;
    private long _watermark;
    private long _invalidThrough = -1;
    private bool _hasWatermark;

    /// <summary>Initializes a journal with a fixed number of retained frames.</summary>
    /// <param name="capacity">The number of frames to retain. Must be positive.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is not positive.</exception>
    public ReplicationJournal(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);

        _frames = new ReplicationFrame[capacity];
        _handleOrder = Comparer<EntityChange>.Create(
            static (left, right) => left.Handle.CompareTo(right.Handle));
    }

    /// <summary>The number of frames the journal can retain.</summary>
    public int Capacity => _frames.Length;

    /// <summary>The number of frames currently retained.</summary>
    public int Count => _count;

    /// <summary>The most recently appended frame, or <see langword="null"/> when the journal is empty.</summary>
    public ReplicationFrame? Latest =>
        _count == 0 ? null : _frames[PhysicalIndex(_count - 1)];

    /// <summary>Appends the frame of a tick that is newer than every tick the journal consumed.</summary>
    /// <param name="frame">The frame to append.</param>
    /// <exception cref="ArgumentException">
    /// The frame tick is not newer than the append watermark, which covers both retained frames and frames
    /// dropped by <see cref="Clear"/> or <see cref="InvalidateThrough"/>.
    /// </exception>
    /// <remarks>
    /// <para>
    /// The stored frame is a normalized copy: changes are coalesced and sorted, and a default
    /// <see cref="ImmutableArray{T}"/> is replaced by an empty one. The caller's arrays are never
    /// retained or mutated.
    /// </para>
    /// <para>
    /// The watermark is the highest tick the journal has consumed, not just the newest retained frame.
    /// Without that distinction an emptied journal would accept an old tick and replay it as if it were
    /// new.
    /// </para>
    /// </remarks>
    public void Append(ReplicationFrame frame)
    {
        if (_hasWatermark && frame.Tick.Value <= _watermark)
        {
            throw new ArgumentException(
                $"The journal already consumed tick {_watermark}; {frame.Tick.Value} is not newer.",
                nameof(frame));
        }

        var normalized = new ReplicationFrame(
            frame.Tick,
            CoalesceChanges(frame.Changes),
            frame.Structural.IsDefault ? [] : frame.Structural);

        if (_count == _frames.Length)
        {
            _frames[_start] = normalized;
            _start = (_start + 1) % _frames.Length;
            _watermark = normalized.Tick.Value;
            _hasWatermark = true;
            return;
        }

        _frames[PhysicalIndex(_count)] = normalized;
        _count++;
        _watermark = normalized.Tick.Value;
        _hasWatermark = true;
    }

    /// <summary>Gets the contiguous frames that follow a baseline tick.</summary>
    /// <param name="baseline">The last tick the consumer already has.</param>
    /// <param name="frames">
    /// The retained frames whose tick is greater than <paramref name="baseline"/>, in ascending tick
    /// order. Empty when nothing follows the baseline.
    /// </param>
    /// <returns>
    /// <see langword="true"/> when the journal can serve every frame after the baseline;
    /// <see langword="false"/> when the baseline is ahead of the journal or older than the retained
    /// window.
    /// </returns>
    /// <remarks>
    /// <para>
    /// A baseline immediately before the oldest retained tick is servable: the consumer is missing
    /// exactly the frames the journal still holds. A baseline older than that leaves a gap that only a
    /// keyframe can close.
    /// </para>
    /// <para>
    /// An empty journal only proves a baseline it actually knows about. A journal that never appended
    /// knows only tick zero; a journal emptied by <see cref="Clear"/> keeps its append watermark, so it
    /// still proves the last tick it appended and refuses every baseline that would skip the frames
    /// cleared away. Without that watermark an empty journal would claim any baseline is in sync.
    /// </para>
    /// <para>
    /// A baseline at or before the tick passed to <see cref="InvalidateThrough"/> is refused even after
    /// later frames arrive. That tick was consumed without a frame, so no delta sequence can prove the
    /// consumer is in sync; only a keyframe can.
    /// </para>
    /// </remarks>
    public bool TryGetSince(Tick baseline, out ImmutableArray<ReplicationFrame> frames)
    {
        if (baseline.Value <= _invalidThrough)
        {
            frames = [];
            return false;
        }

        if (_count == 0)
        {
            frames = [];
            return _hasWatermark ? baseline.Value == _watermark : baseline.Value == Tick.Zero.Value;
        }

        var oldest = _frames[_start].Tick.Value;
        var latest = _frames[PhysicalIndex(_count - 1)].Tick.Value;

        if (baseline.Value > latest || baseline.Value < oldest - 1)
        {
            frames = [];
            return false;
        }

        var builder = ImmutableArray.CreateBuilder<ReplicationFrame>();
        for (var i = 0; i < _count; i++)
        {
            var frame = _frames[PhysicalIndex(i)];
            if (frame.Tick.Value > baseline.Value)
            {
                builder.Add(frame);
            }
        }

        frames = builder.ToImmutable();
        return true;
    }

    /// <summary>Removes every retained frame while keeping the capacity and the append watermark.</summary>
    /// <remarks>
    /// The watermark is deliberately kept: after a clear the dropped frames are gone, so the journal must
    /// not pretend a consumer that is behind them is in sync. Only a baseline at the last appended tick
    /// is still provable.
    /// </remarks>
    public void Clear()
    {
        Array.Clear(_frames, 0, _frames.Length);
        _start = 0;
        _count = 0;
    }

    /// <summary>
    /// Refuses every baseline at or before the supplied tick and discards the frames that tick supersedes.
    /// </summary>
    /// <param name="tick">The tick that was consumed without a frame and will never be replicated.</param>
    /// <remarks>
    /// <para>
    /// The recovery path for an aborted tick. Its frame is never appended and its changes were discarded, so
    /// a consumer holding a baseline at or before it is missing changes that no later delta can carry.
    /// Those baselines must be answered with a keyframe, and the refusal persists after the next frames
    /// arrive; otherwise the journal would silently report a stale consumer as in sync.
    /// </para>
    /// <para>
    /// Bounds are monotonic: neither the invalid baseline nor the append watermark is ever lowered. Frame
    /// clearing is not idempotent, though, and is scoped to the abort case: retained frames are discarded
    /// only when <paramref name="tick"/> reaches or passes the newest retained tick. A repeated or older
    /// invalidation, for example replaying the abort of a tick that already happened, only advances or
    /// preserves the bounds and leaves later valid frames untouched.
    /// </para>
    /// <para>
    /// The append watermark also advances past <paramref name="tick"/>, so the discarded tick can never be
    /// appended later.
    /// </para>
    /// </remarks>
    public void InvalidateThrough(Tick tick)
    {
        if (_count > 0 && tick.Value >= _frames[PhysicalIndex(_count - 1)].Tick.Value)
        {
            Array.Clear(_frames, 0, _frames.Length);
            _start = 0;
            _count = 0;
        }

        if (tick.Value > _invalidThrough)
        {
            _invalidThrough = tick.Value;
        }

        if (!_hasWatermark || tick.Value > _watermark)
        {
            _watermark = tick.Value;
            _hasWatermark = true;
        }
    }

    /// <summary>
    /// Builds the coalesced change array of a frame: one entry per entity, ascending by handle, with
    /// the latest component mask for an entity that was reported more than once.
    /// </summary>
    private ImmutableArray<EntityChange> CoalesceChanges(ImmutableArray<EntityChange> changes)
    {
        if (changes.IsDefaultOrEmpty)
        {
            return [];
        }

        _coalesceBuffer.Clear();
        _coalesceIndices.Clear();

        for (var i = 0; i < changes.Length; i++)
        {
            var change = changes[i];
            if (_coalesceIndices.TryGetValue(change.Handle, out var slot))
            {
                _coalesceBuffer[slot] = change;
                continue;
            }

            _coalesceIndices.Add(change.Handle, _coalesceBuffer.Count);
            _coalesceBuffer.Add(change);
        }

        _coalesceBuffer.Sort(_handleOrder);
        return ImmutableArray.Create(CollectionsMarshal.AsSpan(_coalesceBuffer));
    }

    /// <summary>Maps a logical frame offset to its physical ring slot.</summary>
    private int PhysicalIndex(int offset) => (_start + offset) % _frames.Length;
}
