using CryBits.Core.Ids;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// Deterministic bandwidth and deferral policy for one snapshot.
/// </summary>
/// <remarks>
/// <para>
/// The planner is pure: it reads the observer, never mutates its known-entity
/// set, and returns which candidates fit the budget. Deferred candidates remain
/// the server's responsibility to keep in its journal.
/// </para>
/// <para>
/// Ordering is deterministic: priority, then the longest-waiting candidate, then
/// chunk distance, then alias. The local player is always sent, even when its own
/// cost exceeds the budget, so a client never loses its own state.
/// </para>
/// </remarks>
public static class SnapshotBandwidthPlanner
{
    /// <summary>Applies the budget to one observer's candidates.</summary>
    /// <param name="observer">Read-only observer view.</param>
    /// <param name="candidates">Candidate entities for this snapshot.</param>
    /// <param name="policy">Bandwidth budget.</param>
    /// <returns>The send and defer sets.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="observer"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A budget is negative or a candidate cost is negative.
    /// </exception>
    public static SnapshotDeferralPlan Plan(
        ISnapshotObserver observer,
        ReadOnlySpan<SnapshotCandidate> candidates,
        in SnapshotBandwidthPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(observer);
        if (policy.MaxSnapshotBytes < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(policy),
                policy.MaxSnapshotBytes,
                "The snapshot budget cannot be negative.");
        }

        if (policy.SlowClientBytes < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(policy),
                policy.SlowClientBytes,
                "The slow-client budget cannot be negative.");
        }

        int budget = observer.IsSlowClient ? policy.SlowClientBytes : policy.MaxSnapshotBytes;
        SnapshotCandidate[] ordered = candidates.ToArray();
        for (int i = 0; i < ordered.Length; i++)
        {
            if (ordered[i].CostBytes < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(candidates),
                    ordered[i].CostBytes,
                    "A candidate cost cannot be negative.");
            }

            if (ordered[i].WaitedSnapshots < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(candidates),
                    ordered[i].WaitedSnapshots,
                    "A candidate wait count cannot be negative.");
            }
        }

        Array.Sort(ordered, new CandidateComparer(observer));

        var send = new List<SnapshotCandidate>(ordered.Length);
        var deferred = new List<SnapshotCandidate>();
        int used = 0;
        for (int i = 0; i < ordered.Length; i++)
        {
            SnapshotCandidate candidate = ordered[i];
            bool isLocal = candidate.Id == observer.LocalPlayer;
            if (isLocal || used + candidate.CostBytes <= budget)
            {
                send.Add(candidate);
                used += candidate.CostBytes;
            }
            else
            {
                deferred.Add(candidate);
            }
        }

        return new SnapshotDeferralPlan(send, deferred, used, budget);
    }

    private sealed class CandidateComparer : IComparer<SnapshotCandidate>
    {
        private readonly ISnapshotObserver _observer;

        public CandidateComparer(ISnapshotObserver observer)
        {
            _observer = observer;
        }

        public int Compare(SnapshotCandidate x, SnapshotCandidate y)
        {
            int priority = Rank(x.Priority).CompareTo(Rank(y.Priority));
            if (priority != 0)
            {
                return priority;
            }

            int waited = y.WaitedSnapshots.CompareTo(x.WaitedSnapshots);
            if (waited != 0)
            {
                return waited;
            }

            int distance = _observer.DistanceChunks(x.Id).CompareTo(_observer.DistanceChunks(y.Id));
            return distance != 0 ? distance : x.Id.CompareTo(y.Id);
        }

        private static int Rank(SnapshotPriority priority)
        {
            return priority switch
            {
                SnapshotPriority.LocalPlayer => (int)SnapshotPriority.LocalPlayer,
                SnapshotPriority.Target => (int)SnapshotPriority.Target,
                SnapshotPriority.Party => (int)SnapshotPriority.Party,
                SnapshotPriority.Nearby => (int)SnapshotPriority.Nearby,
                _ => (int)SnapshotPriority.Normal,
            };
        }
    }
}
