namespace CryBits.Server.Replication.Snapshots;

/// <summary>
/// The client-flow policy of snapshot replication.
/// </summary>
/// <remarks>
/// <para>
/// Bandwidth is a soft budget: the tick never waits for a client and never queues a backlog. A client
/// whose acknowledgements fall behind the snapshots the server built is treated as slow, which lowers
/// its snapshot budget and its interest radius and lowers the rate at which a snapshot is rebuilt.
/// Because the snapshot lane keeps at most one pending payload per session, a skipped build simply
/// leaves the previous payload in place instead of adding work (ADR-039).
/// </para>
/// <para>
/// The same policy bounds the two ways a client could otherwise force unbounded server work: a repeat
/// keyframe request (<see cref="KeyframeMinIntervalTicks"/>) and an entity the server cannot encode
/// (<see cref="QuarantineAfterFailures"/>).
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

    /// <summary>
    /// The number of consecutive replication attempts whose measured backlog stayed below
    /// <see cref="SlowClientBacklogSnapshots"/> before a slow client's interest radius is restored.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A reduction is not one-way: a client that catches up would otherwise keep the reduced area of
    /// interest for the rest of its session, and the server would replicate less than it should long after
    /// the link recovered. Recovery is deliberately slower than the reduction, so a marginal connection does
    /// not oscillate between radii every tick.
    /// </para>
    /// <para>
    /// <b>Attempts, not sent snapshots.</b> The value counts replication attempts — one per tick an observer
    /// is replicated — and a coalesced attempt counts too: a skipped build still carries a hint whose backlog
    /// was read from the observer's unacknowledged ledger on that tick, which is exactly the evidence that the
    /// client caught up. The window is therefore a tick window, roughly
    /// <c>SlowClientRecoveryBuilds × SlowClientIntervalTicks</c> ticks at the slow-client cadence (thirty
    /// attempts is about one second at thirty hertz, or two seconds when a slow client is built every other
    /// tick). An attempt whose backlog is at or above the threshold resets the count to zero.
    /// </para>
    /// </remarks>
    public int SlowClientRecoveryBuilds { get; init; } = 30;

    /// <summary>
    /// The minimum number of ticks between two keyframe responses for one observer; zero disables the
    /// limit.
    /// </summary>
    /// <remarks>
    /// A keyframe is a full zone snapshot sent reliably, so rebuilding or re-sending one for every repeat
    /// request would let a 20-byte control message drive unbounded encode and bandwidth work. Inside the
    /// interval (one second at 30 Hz), or while a reliable keyframe for the zone is still outstanding,
    /// repeat requests are suppressed without sending another frame or raising a protocol error.
    /// </remarks>
    public int KeyframeMinIntervalTicks { get; init; } = 30;

    /// <summary>How many ticks the server waits for a keyframe to be acknowledged before it builds another.</summary>
    /// <remarks>
    /// A keyframe travels reliably, so a second one only queues the same view behind the first. It is rebuilt
    /// after this wait for a client that was not ready to apply the first.
    /// </remarks>
    public int KeyframeResendTicks { get; init; } = 60;

    /// <summary>
    /// The number of consecutive encode failures after which one entity alias is quarantined.
    /// </summary>
    /// <remarks>
    /// A quarantined alias is skipped for the rest of the session, so one unencodable entity can never
    /// stall every snapshot of its observer. Aliases are never reused, so the decision cannot leak onto a
    /// replacement entity, which receives a fresh alias.
    /// </remarks>
    public int QuarantineAfterFailures { get; init; } = 8;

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
        ArgumentOutOfRangeException.ThrowIfNegative(KeyframeMinIntervalTicks);
        ArgumentOutOfRangeException.ThrowIfNegative(KeyframeResendTicks);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(QuarantineAfterFailures);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(SlowClientRecoveryBuilds);
    }
}

/// <summary>
/// What the builder concluded about an observer's flow for the tick it built.
/// </summary>
/// <param name="BacklogSnapshots">The number of built snapshots the client has not acknowledged.</param>
/// <param name="ReducedBudget">
/// Whether the reduced slow-client snapshot budget and rate governed this build. It is reported on a
/// skipped tick too, because it describes the budget the observer is on, not the bytes of one payload.
/// </param>
/// <param name="SuggestedSlowClient">Whether the caller should mark the observer slow.</param>
/// <param name="SuggestedRadiusChunks">The interest radius the caller should apply.</param>
/// <param name="UnaliasedEntities">Visible entities the alias budget could not alias.</param>
/// <param name="AliasExhausted">
/// Whether the observer's lifetime alias budget is spent. Every alias that could not be issued is
/// skipped and metered; aliases are never reused, so the set cannot recover within the session.
/// </param>
/// <param name="SuggestedReconnect">
/// Whether the host should end the session instead of starving it. Set when the observer's own player has
/// no alias, because the client could neither see itself nor have its commands resolved, so a fresh
/// session with a fresh alias budget is the only correct recovery.
/// </param>
/// <param name="QuarantinedEntities">Aliases quarantined because the server cannot encode them.</param>
public readonly record struct SnapshotFlowHint(
    int BacklogSnapshots,
    bool ReducedBudget,
    bool SuggestedSlowClient,
    int SuggestedRadiusChunks,
    int UnaliasedEntities,
    bool AliasExhausted,
    bool SuggestedReconnect,
    int QuarantinedEntities
);
