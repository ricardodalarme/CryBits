using System.Globalization;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// Reassembles snapshot fragments within a short, caller-clocked window.
/// </summary>
/// <remarks>
/// <para>
/// A set is kept until every fragment arrived or the window expires. Fragments
/// may arrive in any order; a duplicate fragment is idempotent and keeps the
/// first bytes seen. A duplicate of an already completed set is also idempotent:
/// it never produces the same snapshot twice. A fragment for a snapshot newer
/// than the newest pending set drops the older incomplete sets, so a slow or
/// lossy link cannot pin memory on state the client will never apply. Sequence
/// comparison is wrap-aware, so a set after <see cref="uint.MaxValue"/> is
/// accepted as newer than the one before it.
/// </para>
/// <para>
/// Every malformed or out-of-window fragment becomes a structured
/// <see cref="SnapshotError"/>; the receive path never throws on untrusted
/// input. The caller decides whether a superseded set is an error worth logging.
/// </para>
/// </remarks>
public sealed class SnapshotReassembler
{
    private readonly Dictionary<uint, PendingSet> _pending = new();
    private readonly SnapshotReassemblyOptions _options;
    private uint _newestSequence;
    private bool _hasNewest;
    private uint _completedSequence;
    private bool _hasCompleted;

    /// <summary>Creates a reassembler with the default window.</summary>
    public SnapshotReassembler()
        : this(SnapshotReassemblyOptions.Default)
    {
    }

    /// <summary>Creates a reassembler with explicit limits.</summary>
    /// <param name="options">Window and size limits.</param>
    /// <exception cref="ArgumentOutOfRangeException">A limit is unusable.</exception>
    public SnapshotReassembler(SnapshotReassemblyOptions options)
    {
        if (!options.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options, "Reassembly limits must be positive.");
        }

        _options = options;
    }

    /// <summary>Number of incomplete fragment sets currently buffered.</summary>
    public int PendingSets => _pending.Count;

    /// <summary>Adds one fragment.</summary>
    /// <param name="fragment">Fragment received from the transport.</param>
    /// <param name="nowMilliseconds">Caller monotonic clock value.</param>
    /// <param name="snapshot">The completed snapshot when this fragment finishes the set.</param>
    /// <param name="error">Structured failure, or <see langword="null"/> on success.</param>
    /// <returns>
    /// <see langword="true"/> when the fragment was accepted (a missing set is not an
    /// error), <see langword="false"/> when it was rejected.
    /// </returns>
    public bool TryAdd(
        in SnapshotFragment fragment,
        ulong nowMilliseconds,
        out ReassembledSnapshot? snapshot,
        out SnapshotError? error)
    {
        snapshot = null;
        error = null;

        if (fragment.FragmentCount is 0 or > SnapshotFragment.MaxFragmentCount)
        {
            error = new SnapshotError(
                SnapshotErrorCode.InvalidFragmentCount,
                "Fragment count " + fragment.FragmentCount.ToString(CultureInfo.InvariantCulture)
                    + " is outside 1.." + SnapshotFragment.MaxFragmentCount.ToString(CultureInfo.InvariantCulture) + ".");
            return false;
        }

        if (fragment.FragmentIndex >= fragment.FragmentCount)
        {
            error = new SnapshotError(
                SnapshotErrorCode.InvalidFragmentIndex,
                "Fragment index " + fragment.FragmentIndex.ToString(CultureInfo.InvariantCulture)
                    + " is not smaller than the count " + fragment.FragmentCount.ToString(CultureInfo.InvariantCulture) + ".");
            return false;
        }

        if (fragment.Payload.Length > _options.MaxFragmentPayloadBytes)
        {
            error = new SnapshotError(
                SnapshotErrorCode.OversizeFragment,
                "The fragment payload exceeds the " + _options.MaxFragmentPayloadBytes.ToString(CultureInfo.InvariantCulture)
                    + "-byte limit.");
            return false;
        }

        _ = DropExpired(nowMilliseconds);

        if (_hasNewest)
        {
            if (fragment.SnapshotSequence == _newestSequence)
            {
                // The newest set is still current.
            }
            else if (IsNewer(_newestSequence, fragment.SnapshotSequence))
            {
                error = new SnapshotError(
                    SnapshotErrorCode.SupersededSnapshot,
                    "Fragment belongs to snapshot " + fragment.SnapshotSequence.ToString(CultureInfo.InvariantCulture)
                        + " but the receiver already saw the newer snapshot "
                        + _newestSequence.ToString(CultureInfo.InvariantCulture) + ".");
                return false;
            }
            else
            {
                DropOlderThan(fragment.SnapshotSequence);
                _newestSequence = fragment.SnapshotSequence;
            }
        }
        else
        {
            _newestSequence = fragment.SnapshotSequence;
            _hasNewest = true;
        }

        if (_hasCompleted && fragment.SnapshotSequence == _completedSequence)
        {
            // A duplicate of a set that already completed is idempotent, not a new
            // snapshot: never hand the same payload to the apply path twice.
            return true;
        }

        if (!_pending.TryGetValue(fragment.SnapshotSequence, out PendingSet? set))
        {
            if (_pending.Count >= _options.MaxPendingSets)
            {
                DropOldest();
            }

            set = new PendingSet(fragment.SnapshotSequence, fragment.FragmentCount, nowMilliseconds);
            _pending.Add(fragment.SnapshotSequence, set);
        }
        else if (set.FragmentCount != fragment.FragmentCount)
        {
            error = new SnapshotError(
                SnapshotErrorCode.FragmentCountMismatch,
                "Snapshot " + fragment.SnapshotSequence.ToString(CultureInfo.InvariantCulture)
                    + " declared " + set.FragmentCount.ToString(CultureInfo.InvariantCulture)
                    + " fragment(s) but a fragment declares " + fragment.FragmentCount.ToString(CultureInfo.InvariantCulture) + ".");
            return false;
        }

        if (set.Present[fragment.FragmentIndex])
        {
            return true;
        }

        if ((long)set.Bytes + fragment.Payload.Length > _options.MaxSnapshotBytes)
        {
            error = new SnapshotError(
                SnapshotErrorCode.OversizeSnapshot,
                "Snapshot " + fragment.SnapshotSequence.ToString(CultureInfo.InvariantCulture)
                    + " would reassemble past the " + _options.MaxSnapshotBytes.ToString(CultureInfo.InvariantCulture)
                    + "-byte limit.");
            return false;
        }

        set.Parts[fragment.FragmentIndex] = fragment.Payload.ToArray();
        set.Present[fragment.FragmentIndex] = true;
        set.Received++;
        set.Bytes += fragment.Payload.Length;

        if (set.Received != set.FragmentCount)
        {
            return true;
        }

        var payload = new byte[set.Bytes];
        int offset = 0;
        for (int i = 0; i < set.FragmentCount; i++)
        {
            byte[] part = set.Parts[i];
            part.CopyTo(payload, offset);
            offset += part.Length;
        }

        _pending.Remove(fragment.SnapshotSequence);
        _completedSequence = fragment.SnapshotSequence;
        _hasCompleted = true;
        snapshot = new ReassembledSnapshot(fragment.SnapshotSequence, fragment.FragmentCount, payload);
        return true;
    }

    /// <summary>Drops every incomplete set whose window expired.</summary>
    /// <param name="nowMilliseconds">Caller monotonic clock value.</param>
    /// <returns>The dropped snapshot sequences, in ascending order.</returns>
    public IReadOnlyList<uint> DropExpired(ulong nowMilliseconds)
    {
        List<uint>? dropped = null;
        foreach (KeyValuePair<uint, PendingSet> entry in _pending)
        {
            if (unchecked(nowMilliseconds - entry.Value.CreatedAtMilliseconds) >= _options.WindowMilliseconds)
            {
                dropped ??= [];
                dropped.Add(entry.Key);
            }
        }

        if (dropped is null)
        {
            return Array.Empty<uint>();
        }

        foreach (uint sequence in dropped)
        {
            _pending.Remove(sequence);
        }

        dropped.Sort();
        return dropped;
    }

    /// <summary>Drops every incomplete set and the newest-sequence watermark.</summary>
    public void Reset()
    {
        _pending.Clear();
        _hasNewest = false;
        _newestSequence = 0;
        _hasCompleted = false;
        _completedSequence = 0;
    }

    private void DropOlderThan(uint sequence)
    {
        List<uint>? older = null;
        foreach (uint candidate in _pending.Keys)
        {
            if (candidate != sequence && IsNewer(sequence, candidate))
            {
                older ??= [];
                older.Add(candidate);
            }
        }

        if (older is null)
        {
            return;
        }

        foreach (uint candidate in older)
        {
            _pending.Remove(candidate);
        }
    }

    private void DropOldest()
    {
        uint oldestSequence = 0;
        PendingSet? oldest = null;
        foreach (KeyValuePair<uint, PendingSet> entry in _pending)
        {
            if (oldest is null
                || entry.Value.CreatedAtMilliseconds < oldest.CreatedAtMilliseconds
                || (entry.Value.CreatedAtMilliseconds == oldest.CreatedAtMilliseconds
                    && entry.Key.CompareTo(oldestSequence) < 0))
            {
                oldest = entry.Value;
                oldestSequence = entry.Key;
            }
        }

        if (oldest is not null)
        {
            _pending.Remove(oldestSequence);
        }
    }

    private static bool IsNewer(uint candidate, uint reference)
    {
        return unchecked((int)(candidate - reference)) > 0;
    }

    private sealed class PendingSet
    {
        public PendingSet(uint sequence, byte fragmentCount, ulong createdAtMilliseconds)
        {
            Sequence = sequence;
            FragmentCount = fragmentCount;
            CreatedAtMilliseconds = createdAtMilliseconds;
            Parts = new byte[fragmentCount][];
            Present = new bool[fragmentCount];
        }

        public uint Sequence { get; }

        public byte FragmentCount { get; }

        public ulong CreatedAtMilliseconds { get; }

        public byte[][] Parts { get; }

        public bool[] Present { get; }

        public int Received { get; set; }

        public int Bytes { get; set; }
    }
}
