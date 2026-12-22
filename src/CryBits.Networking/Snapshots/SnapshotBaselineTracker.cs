namespace CryBits.Networking.Snapshots;

/// <summary>
/// Tracks the last snapshot a client applied and enforces the delta rules.
/// </summary>
/// <remarks>
/// <para>
/// A delta is applicable when its <see cref="SnapshotHeader.BaselineSequence"/>
/// is the applied baseline or an older one, because it repeats every change since
/// that baseline. A first delta or a gap requires a keyframe. A keyframe is applied
/// atomically and replaces the baseline, which is how a client recovers from a
/// journal gap.
/// </para>
/// <para>
/// The sequence is checked before the baseline: a duplicate or stale delta is
/// <see cref="SnapshotApplyStatus.Superseded"/> even when it also names the wrong
/// baseline, because no keyframe can make an obsolete snapshot applicable and a
/// retransmit must not trigger a keyframe storm.
/// </para>
/// <para>
/// Sequence comparison is wrap-aware for <see cref="uint"/> snapshots, but v1
/// servers do not wrap in practice. The tracker never reads a clock.
/// </para>
/// </remarks>
public sealed class SnapshotBaselineTracker
{
    /// <summary>Creates a tracker with no applied snapshot.</summary>
    public SnapshotBaselineTracker()
    {
    }

    /// <summary>Creates a tracker that resumes from an applied baseline.</summary>
    /// <param name="baselineSequence">Last applied sequence; zero means none.</param>
    public SnapshotBaselineTracker(uint baselineSequence)
    {
        Baseline = baselineSequence;
    }

    /// <summary>The last applied snapshot sequence; zero means none.</summary>
    public uint Baseline { get; private set; }

    /// <summary>Returns whether any snapshot has been applied.</summary>
    public bool HasBaseline => Baseline != 0;

    /// <summary>Offers a decoded snapshot to the tracker.</summary>
    /// <param name="header">Header of the snapshot about to be applied.</param>
    /// <returns>What the client should do with the snapshot.</returns>
    public SnapshotApplyResult Apply(in SnapshotHeader header)
    {
        if ((header.Flags & SnapshotFlags.Keyframe) != 0)
        {
            return ApplyKeyframe(header.SnapshotSequence);
        }

        if (HasBaseline && !IsNewer(header.SnapshotSequence, Baseline))
        {
            return new SnapshotApplyResult(SnapshotApplyStatus.Superseded, Baseline);
        }

        // A delta carries everything changed since the baseline the client confirmed, which trails the
        // one it applied by a round trip. Only a baseline newer than ours leaves a gap.
        if (!HasBaseline || header.BaselineSequence == 0 || IsNewer(header.BaselineSequence, Baseline))
        {
            return new SnapshotApplyResult(SnapshotApplyStatus.RequiresKeyframe, Baseline);
        }

        Baseline = header.SnapshotSequence;
        return new SnapshotApplyResult(SnapshotApplyStatus.Applied, Baseline);
    }

    /// <summary>Applies a keyframe and resets the baseline to its sequence.</summary>
    /// <param name="snapshotSequence">Sequence of the keyframe.</param>
    /// <returns>
    /// <see cref="SnapshotApplyStatus.Applied"/> when the baseline advanced, or
    /// <see cref="SnapshotApplyStatus.Superseded"/> for sequence zero or an old keyframe.
    /// </returns>
    public SnapshotApplyResult ApplyKeyframe(uint snapshotSequence)
    {
        if (snapshotSequence == 0 || (HasBaseline && !IsNewer(snapshotSequence, Baseline)))
        {
            return new SnapshotApplyResult(SnapshotApplyStatus.Superseded, Baseline);
        }

        Baseline = snapshotSequence;
        return new SnapshotApplyResult(SnapshotApplyStatus.Applied, Baseline);
    }

    /// <summary>Forgets the baseline, for example when the zone changes.</summary>
    public void Reset()
    {
        Baseline = 0;
    }

    private static bool IsNewer(uint candidate, uint reference)
    {
        return unchecked((int)(candidate - reference)) > 0;
    }
}
