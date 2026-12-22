using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Snapshots;
using System.Collections.Immutable;

namespace CryBits.Simulation.Tests.Snapshots;

/// <summary>
/// Verifies journal retention, tick ordering, change coalescing, and the immutable frame shape.
/// </summary>
public sealed class ReplicationJournalTests
{
    /// <summary>Builds a change for one entity with the supplied component identities.</summary>
    private static EntityChange Change(uint index, params int[] componentIds)
    {
        var mask = new BitSet256();
        for (var i = 0; i < componentIds.Length; i++)
        {
            mask.Set(componentIds[i]);
        }

        return new EntityChange(new EntityHandle(index, 1), mask);
    }

    /// <summary>Builds a frame with the supplied changes and no structural record.</summary>
    private static ReplicationFrame Frame(long tick, params EntityChange[] changes) =>
        new(new Tick(tick), [.. changes], []);

    /// <summary>Builds a spawn record for one entity.</summary>
    private static StructuralChange Spawned(uint index) =>
        new(
            StructuralChangeKind.Spawned,
            new EntityHandle(index, 1),
            new EntityKey(new Guid((int)index, 0, 0, new byte[8])),
            0);

    /// <summary>Projects the ticks of the served frames for compact assertions.</summary>
    private static long[] Ticks(ImmutableArray<ReplicationFrame> frames)
    {
        var ticks = new long[frames.Length];
        for (var i = 0; i < frames.Length; i++)
        {
            ticks[i] = frames[i].Tick.Value;
        }

        return ticks;
    }

    /// <summary>The default retention window is the documented 256 frames.</summary>
    [Fact]
    public void The_default_capacity_is_256()
    {
        var journal = new ReplicationJournal();

        Assert.Equal(256, journal.Capacity);
        Assert.Equal(ReplicationJournal.DefaultCapacity, journal.Capacity);
    }

    /// <summary>A journal without retention cannot serve a delta, so a non-positive capacity is rejected.</summary>
    /// <param name="capacity">The invalid capacity.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_non_positive_capacity_is_rejected(int capacity)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReplicationJournal(capacity));
    }

    /// <summary>An empty journal has no latest frame.</summary>
    [Fact]
    public void Latest_is_null_when_empty()
    {
        var journal = new ReplicationJournal();

        Assert.Null(journal.Latest);
        Assert.Equal(0, journal.Count);
    }

    /// <summary>Append exposes the frame as the latest and keeps its tick and payload.</summary>
    [Fact]
    public void Append_makes_the_frame_latest()
    {
        var journal = new ReplicationJournal();
        var change = Change(3, 1);

        journal.Append(Frame(7, change));

        var latest = journal.Latest;
        Assert.NotNull(latest);
        Assert.Equal(7, latest.Value.Tick.Value);
        Assert.Equal([change], latest.Value.Changes.ToArray());
        Assert.Empty(latest.Value.Structural.ToArray());
        Assert.Equal(1, journal.Count);
    }

    /// <summary>TryGetSince serves every frame newer than the baseline, ascending.</summary>
    [Fact]
    public void TryGetSince_returns_only_the_frames_after_the_baseline()
    {
        var journal = new ReplicationJournal(4);
        for (var i = 0; i < 4; i++)
        {
            journal.Append(Frame(i));
        }

        Assert.True(journal.TryGetSince(new Tick(1), out var frames));
        Assert.Equal([2L, 3L], Ticks(frames));
    }

    /// <summary>The latest tick is a servable baseline: the consumer needs no further frame.</summary>
    [Fact]
    public void TryGetSince_accepts_the_latest_tick_as_a_baseline()
    {
        var journal = new ReplicationJournal(4);
        journal.Append(Frame(5));

        Assert.True(journal.TryGetSince(new Tick(5), out var frames));
        Assert.Empty(frames);
    }

    /// <summary>A baseline immediately before the oldest retained tick leaves no gap.</summary>
    [Fact]
    public void TryGetSince_serves_a_baseline_immediately_before_the_oldest_frame()
    {
        var journal = new ReplicationJournal(3);
        for (var i = 0; i < 5; i++)
        {
            journal.Append(Frame(i));
        }

        Assert.True(journal.TryGetSince(new Tick(1), out var frames));
        Assert.Equal([2L, 3L, 4L], Ticks(frames));
        Assert.Equal(3, journal.Count);
    }

    /// <summary>A baseline older than the retained window leaves an unservable gap.</summary>
    [Fact]
    public void TryGetSince_rejects_a_baseline_older_than_the_retained_window()
    {
        var journal = new ReplicationJournal(3);
        for (var i = 0; i < 5; i++)
        {
            journal.Append(Frame(i));
        }

        Assert.False(journal.TryGetSince(new Tick(0), out var frames));
        Assert.Empty(frames);
    }

    /// <summary>A baseline ahead of the journal cannot be served.</summary>
    [Fact]
    public void TryGetSince_rejects_a_baseline_ahead_of_the_journal()
    {
        var journal = new ReplicationJournal(3);
        journal.Append(Frame(2));

        Assert.False(journal.TryGetSince(new Tick(3), out var frames));
        Assert.Empty(frames);
    }

    /// <summary>An empty journal reports no gap for tick zero, the baseline it can actually prove.</summary>
    [Fact]
    public void TryGetSince_on_an_empty_journal_is_true_and_empty()
    {
        var journal = new ReplicationJournal();

        Assert.True(journal.TryGetSince(new Tick(0), out var frames));
        Assert.Empty(frames);
    }

    /// <summary>A journal that never appended cannot prove a positive baseline is in sync.</summary>
    [Fact]
    public void TryGetSince_on_a_fresh_journal_rejects_a_positive_baseline()
    {
        var journal = new ReplicationJournal();

        Assert.False(journal.TryGetSince(new Tick(1), out var frames));
        Assert.Empty(frames);
    }

    /// <summary>A tick cannot be appended twice.</summary>
    [Fact]
    public void Append_rejects_a_duplicate_tick()
    {
        var journal = new ReplicationJournal();
        journal.Append(Frame(5));

        Assert.Throws<ArgumentException>(() => journal.Append(Frame(5)));
        Assert.Equal(1, journal.Count);
    }

    /// <summary>Time never moves backwards in the journal.</summary>
    [Fact]
    public void Append_rejects_an_older_tick()
    {
        var journal = new ReplicationJournal();
        journal.Append(Frame(5));

        Assert.Throws<ArgumentException>(() => journal.Append(Frame(4)));
        Assert.Equal(5, journal.Latest!.Value.Tick.Value);
    }

    /// <summary>A duplicate entity keeps only its latest component mask.</summary>
    [Fact]
    public void Append_coalesces_duplicate_entities_keeping_the_latest_mask()
    {
        var journal = new ReplicationJournal();

        journal.Append(Frame(1, Change(7, 1), Change(7, 2)));

        var changes = journal.Latest!.Value.Changes;
        Assert.Single(changes);
        Assert.Equal(7u, changes[0].Handle.Index);
        Assert.False(changes[0].ChangedComponents.Has(1));
        Assert.True(changes[0].ChangedComponents.Has(2));
    }

    /// <summary>Coalesced changes are ordered ascending by handle.</summary>
    [Fact]
    public void Append_sorts_changes_by_handle()
    {
        var journal = new ReplicationJournal();

        journal.Append(Frame(1, Change(9, 1), Change(2, 2), Change(5, 3)));

        var changes = journal.Latest!.Value.Changes;
        Assert.Equal([2u, 5u, 9u], new[] { changes[0].Handle.Index, changes[1].Handle.Index, changes[2].Handle.Index });
    }

    /// <summary>Structural changes keep their recording order because the order is a fact.</summary>
    [Fact]
    public void Append_preserves_structural_order()
    {
        var journal = new ReplicationJournal();
        var first = Spawned(4);
        var second = Spawned(1);

        journal.Append(new ReplicationFrame(new Tick(1), [], [first, second]));

        Assert.Equal([first, second], journal.Latest!.Value.Structural.ToArray());
    }

    /// <summary>Default immutable arrays are normalized to empty ones, never retained as default.</summary>
    [Fact]
    public void Append_normalizes_default_arrays()
    {
        var journal = new ReplicationJournal();

        journal.Append(new ReplicationFrame(new Tick(1), default, default));

        Assert.False(journal.Latest!.Value.Changes.IsDefault);
        Assert.False(journal.Latest!.Value.Structural.IsDefault);
        Assert.Empty(journal.Latest!.Value.Changes);
        Assert.Empty(journal.Latest!.Value.Structural);
    }

    /// <summary>
    /// Clear removes every retained frame and keeps the append watermark, so a baseline behind the
    /// cleared window is refused instead of being reported as in sync.
    /// </summary>
    [Fact]
    public void Clear_empties_the_journal_but_keeps_the_watermark()
    {
        var journal = new ReplicationJournal(2);
        journal.Append(Frame(1, Change(1, 1)));
        journal.Append(Frame(2, Change(2, 2)));

        journal.Clear();

        Assert.Null(journal.Latest);
        Assert.Equal(0, journal.Count);
        Assert.True(journal.TryGetSince(new Tick(2), out var frames));
        Assert.Empty(frames);
    }

    /// <summary>After a clear, a baseline behind the cleared frames leaves an unservable gap.</summary>
    [Fact]
    public void TryGetSince_after_clear_rejects_a_baseline_behind_the_cleared_frames()
    {
        var journal = new ReplicationJournal(4);
        journal.Append(Frame(1));
        journal.Append(Frame(2));
        journal.Clear();

        Assert.False(journal.TryGetSince(new Tick(0), out var frames));
        Assert.Empty(frames);
        Assert.False(journal.TryGetSince(new Tick(1), out _));
        Assert.False(journal.TryGetSince(new Tick(3), out _));
        Assert.True(journal.TryGetSince(new Tick(2), out _));
    }

    /// <summary>An append after a clear restarts the window at the new frame, not at tick zero.</summary>
    [Fact]
    public void TryGetSince_after_clear_and_append_uses_the_new_window()
    {
        var journal = new ReplicationJournal(4);
        journal.Append(Frame(2));
        journal.Clear();

        journal.Append(Frame(9));

        Assert.True(journal.TryGetSince(new Tick(8), out var frames));
        Assert.Equal([9L], Ticks(frames));

        Assert.False(journal.TryGetSince(new Tick(7), out frames));
        Assert.Empty(frames);

        Assert.False(journal.TryGetSince(new Tick(0), out _));
    }

    /// <summary>A full ring evicts the oldest frame and still serves the newest window.</summary>
    [Fact]
    public void Retention_evicts_the_oldest_frame_when_full()
    {
        var journal = new ReplicationJournal(3);
        for (var i = 0; i < 6; i++)
        {
            journal.Append(Frame(i, Change((uint)i + 1, 1)));
        }

        Assert.Equal(3, journal.Count);
        Assert.True(journal.TryGetSince(new Tick(3), out var frames));
        Assert.Equal([4L, 5L], Ticks(frames));

        var lastFrame = frames[frames.Length - 1];
        Assert.Equal(6u, lastFrame.Changes[0].Handle.Index);
    }

    /// <summary>After a clear, the consumed ticks cannot be appended again even though no frame remains.</summary>
    [Fact]
    public void Append_after_clear_rejects_a_tick_at_or_before_the_watermark()
    {
        var journal = new ReplicationJournal(4);
        journal.Append(Frame(3));
        journal.Clear();

        Assert.Throws<ArgumentException>(() => journal.Append(Frame(3)));
        Assert.Throws<ArgumentException>(() => journal.Append(Frame(2)));
        Assert.Equal(0, journal.Count);

        journal.Append(Frame(4));

        Assert.Equal(4, journal.Latest!.Value.Tick.Value);
        Assert.Equal(1, journal.Count);
    }

    /// <summary>An invalidated tick is never replicated, so every baseline up to it is refused.</summary>
    [Fact]
    public void InvalidateThrough_refuses_baselines_at_or_before_the_discarded_tick()
    {
        var journal = new ReplicationJournal(4);
        journal.Append(Frame(1));
        journal.Append(Frame(2));

        journal.InvalidateThrough(new Tick(3));

        Assert.Null(journal.Latest);
        Assert.Equal(0, journal.Count);
        Assert.False(journal.TryGetSince(new Tick(0), out var frames));
        Assert.Empty(frames);
        Assert.False(journal.TryGetSince(new Tick(2), out _));
        Assert.False(journal.TryGetSince(new Tick(3), out _));

        Assert.Throws<ArgumentException>(() => journal.Append(Frame(3)));

        journal.Append(Frame(4));

        Assert.True(journal.TryGetSince(new Tick(4), out frames));
        Assert.Empty(frames);
        Assert.False(journal.TryGetSince(new Tick(3), out _));
        Assert.False(journal.TryGetSince(new Tick(2), out _));
    }

    /// <summary>Invalidation is monotonic: a later, lower call cannot re-open an earlier bound.</summary>
    [Fact]
    public void InvalidateThrough_is_monotonic()
    {
        var journal = new ReplicationJournal(4);
        journal.Append(Frame(1));

        journal.InvalidateThrough(new Tick(4));
        journal.InvalidateThrough(new Tick(2));

        Assert.False(journal.TryGetSince(new Tick(4), out _));
        Assert.False(journal.TryGetSince(new Tick(3), out _));
        Assert.Throws<ArgumentException>(() => journal.Append(Frame(4)));

        journal.Append(Frame(5));

        Assert.Equal(5, journal.Latest!.Value.Tick.Value);
    }

    /// <summary>
    /// A clear after an invalidation must not re-open the pre-abort baseline: the invalid bound and the
    /// watermark together still refuse it.
    /// </summary>
    [Fact]
    public void Clear_after_InvalidateThrough_does_not_reopen_a_pre_abort_baseline()
    {
        var journal = new ReplicationJournal(4);
        journal.Append(Frame(1));

        journal.InvalidateThrough(new Tick(2));
        journal.Clear();

        Assert.False(journal.TryGetSince(new Tick(0), out _));
        Assert.False(journal.TryGetSince(new Tick(1), out _));
        Assert.False(journal.TryGetSince(new Tick(2), out _));
        Assert.Throws<ArgumentException>(() => journal.Append(Frame(2)));

        journal.Append(Frame(3));

        Assert.Equal(3, journal.Latest!.Value.Tick.Value);
        Assert.False(journal.TryGetSince(new Tick(2), out _));
    }

    /// <summary>Invalidating tick zero on an empty journal seals it and refuses tick zero as an append.</summary>
    [Fact]
    public void InvalidateThrough_tick_zero_on_an_empty_journal_seals_tick_zero()
    {
        var journal = new ReplicationJournal(4);

        journal.InvalidateThrough(Tick.Zero);

        Assert.False(journal.TryGetSince(Tick.Zero, out var frames));
        Assert.Empty(frames);
        Assert.Throws<ArgumentException>(() => journal.Append(Frame(0)));

        journal.Append(Frame(1));

        Assert.Equal(1, journal.Latest!.Value.Tick.Value);
        Assert.False(journal.TryGetSince(Tick.Zero, out _));
    }

    /// <summary>
    /// An invalidation older than the retained window only moves the bounds; it must not discard later
    /// frames that were already appended.
    /// </summary>
    [Fact]
    public void InvalidateThrough_older_than_the_retained_window_keeps_later_frames()
    {
        var journal = new ReplicationJournal(4);
        for (var tick = 10; tick <= 13; tick++)
        {
            journal.Append(Frame(tick));
        }

        journal.InvalidateThrough(new Tick(5));

        Assert.Equal(4, journal.Count);
        Assert.True(journal.TryGetSince(new Tick(9), out var frames));
        Assert.Equal([10L, 11L, 12L, 13L], Ticks(frames));
        Assert.False(journal.TryGetSince(new Tick(5), out _));

        journal.Append(Frame(14));

        Assert.True(journal.TryGetSince(new Tick(13), out frames));
        Assert.Equal([14L], Ticks(frames));
        Assert.False(journal.TryGetSince(new Tick(5), out _));
    }

    /// <summary>
    /// Bounds are monotonic, but frame clearing is not idempotent: replaying an old invalidation keeps the
    /// frames that followed it, while a new abort tick discards them.
    /// </summary>
    [Fact]
    public void InvalidateThrough_repeated_tick_keeps_later_frames_but_bounds_stay_sealed()
    {
        var journal = new ReplicationJournal(4);

        journal.InvalidateThrough(new Tick(6));
        journal.Append(Frame(7));
        journal.Append(Frame(8));

        journal.InvalidateThrough(new Tick(6));

        Assert.Equal(2, journal.Count);
        Assert.True(journal.TryGetSince(new Tick(7), out var frames));
        Assert.Equal([8L], Ticks(frames));
        Assert.False(journal.TryGetSince(new Tick(6), out _));

        journal.InvalidateThrough(new Tick(9));

        Assert.Null(journal.Latest);
        Assert.Equal(0, journal.Count);
        Assert.False(journal.TryGetSince(new Tick(8), out _));
        Assert.Throws<ArgumentException>(() => journal.Append(Frame(9)));
    }
}
