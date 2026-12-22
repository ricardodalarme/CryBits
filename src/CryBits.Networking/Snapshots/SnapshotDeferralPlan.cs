using CryBits.Core.Ids;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// Result of applying the bandwidth budget to one observer's candidates.
/// </summary>
/// <param name="Send">Entities included in this snapshot, in send order.</param>
/// <param name="Deferred">Entities postponed to a later snapshot, in priority order.</param>
/// <param name="BytesUsed">Sum of <see cref="SnapshotCandidate.CostBytes"/> over <paramref name="Send"/>.</param>
/// <param name="BudgetBytes">Effective budget that was applied.</param>
public readonly record struct SnapshotDeferralPlan(
    IReadOnlyList<SnapshotCandidate> Send,
    IReadOnlyList<SnapshotCandidate> Deferred,
    int BytesUsed,
    int BudgetBytes);
