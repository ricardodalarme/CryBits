namespace CryBits.Server.Replication;

/// <summary>
/// The client-flow policy of snapshot replication.
/// </summary>
/// <remarks>
/// <para>
/// Bandwidth is a soft budget: the tick never waits for a client and never queues a backlog. A client
/// whose acknowledgements fall behind the snapshots the server built is treated as slow, which lowers
/// its snapshot budget and its interest radius and lowers the rate at which a snapshot is rebuilt.
/// Because the QUIC snapshot lane keeps at most one pending payload per session, a skipped build simply
/// leaves the previous payload in place instead of adding work (ADR-039).
/// </para>
/// <para>
/// The thresholds are data, so a host can tune them without touching the builder. The defaults suit the
/// fixed 30 Hz tick: eight unacknowledged snapshots is roughly a quarter second of loss.
/// </para>
/// </remarks>
public sealed record SnapshotClientFlowPolicy
{
    /// <summary>The default policy.</summary>
    public static SnapshotClientFlowPolicy Default { get; } = new();

    /// <summary>The unacknowledged-snapshot count at which a client is treated as slow.</summary>
    public int SlowClientBacklogSnapshots { get; init; } = 8;

    /// <summary>The number of ticks between snapshots for a slow client.</summary>
    public int SlowClientIntervalTicks { get; init; } = 2;

    /// <summary>The smallest radius a slow client is suggested, in chunks.</summary>
    public int MinimumRadiusChunks { get; init; } = 1;

    /// <summary>Returns the interest radius to suggest for an observer.</summary>
    /// <param name="radiusChunks">The observer's current radius.</param>
    /// <param name="slowClient">Whether the observer is slow.</param>
    /// <returns>The radius the caller should apply through the interest manager.</returns>
    public int SuggestRadius(int radiusChunks, bool slowClient) =>
        slowClient ? Math.Max(MinimumRadiusChunks, radiusChunks - 1) : radiusChunks;

    /// <summary>Validates the policy.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A threshold is out of range.</exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(SlowClientBacklogSnapshots);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(SlowClientIntervalTicks);
        ArgumentOutOfRangeException.ThrowIfNegative(MinimumRadiusChunks);
    }
}

/// <summary>
/// What the builder concluded about an observer's flow for the tick it built.
/// </summary>
/// <param name="BacklogSnapshots">The number of built snapshots the client has not acknowledged.</param>
/// <param name="ReducedBudget">Whether the reduced slow-client budget was applied.</param>
/// <param name="SuggestedSlowClient">Whether the caller should mark the observer slow.</param>
/// <param name="SuggestedRadiusChunks">The interest radius the caller should apply.</param>
/// <param name="UnaliasedEntities">Visible entities the alias budget could not alias.</param>
public readonly record struct SnapshotFlowHint(
    int BacklogSnapshots,
    bool ReducedBudget,
    bool SuggestedSlowClient,
    int SuggestedRadiusChunks,
    int UnaliasedEntities);
