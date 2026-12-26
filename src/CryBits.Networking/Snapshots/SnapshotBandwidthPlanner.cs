namespace CryBits.Networking.Snapshots;

/// <summary>Chooses which records fit one client's byte budget; the rest wait for a later snapshot.</summary>
public static class SnapshotBandwidthPlanner
{
    /// <summary>
    /// Marks the candidates to send, in order of priority, then longest wait, then distance, then alias.
    /// The local player is always sent.
    /// </summary>
    /// <param name="candidates">The records competing for the budget.</param>
    /// <param name="budgetBytes">The bytes available for records.</param>
    /// <param name="keys">Scratch space, at least as long as <paramref name="candidates"/>.</param>
    /// <param name="order">Scratch space, at least as long as <paramref name="candidates"/>.</param>
    /// <param name="selected">Set for every candidate: whether it is sent.</param>
    /// <returns>The bytes of the records to send.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The budget, a cost or a wait count is negative.</exception>
    public static int Select(
        ReadOnlySpan<SnapshotCandidate> candidates,
        int budgetBytes,
        Span<ulong> keys,
        Span<int> order,
        Span<bool> selected)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(budgetBytes);

        keys = keys[..candidates.Length];
        order = order[..candidates.Length];
        for (int i = 0; i < candidates.Length; i++)
        {
            keys[i] = SortKey(in candidates[i]);
            order[i] = i;
        }

        keys.Sort(order);

        int used = 0;
        foreach (int i in order)
        {
            ref readonly SnapshotCandidate candidate = ref candidates[i];
            bool send = candidate.Priority == SnapshotPriority.LocalPlayer || used + candidate.CostBytes <= budgetBytes;
            selected[i] = send;
            if (send)
            {
                used += candidate.CostBytes;
            }
        }

        return used;
    }

    private static ulong SortKey(in SnapshotCandidate candidate)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(candidate.CostBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(candidate.WaitedSnapshots);

        ulong priority = (ulong)Math.Min((byte)candidate.Priority, (byte)SnapshotPriority.Normal);
        ulong recency = (ulong)(byte.MaxValue - Math.Min(candidate.WaitedSnapshots, byte.MaxValue));
        ulong distance = (ulong)Math.Clamp(candidate.DistanceChunks, 0, ushort.MaxValue);
        return (priority << 56) | (recency << 48) | (distance << 32) | candidate.Id.Value;
    }
}
