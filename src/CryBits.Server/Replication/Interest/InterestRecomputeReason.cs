namespace CryBits.Server.Replication.Interest;

/// <summary>
/// Why an observer's chunk set was recomputed.
/// </summary>
/// <remarks>
/// The reasons are a bit set because several triggers can coincide in one tick, for example a
/// position change and a content revision activation. A query that reuses the cached chunk set
/// reports <see cref="None"/>.
/// </remarks>
[Flags]
public enum InterestRecomputeReason : byte
{
    /// <summary>The cached chunk set was reused; nothing forced a recompute.</summary>
    None = 0,

    /// <summary>The observer has no chunk set yet, or its interest was reset.</summary>
    Initial = 1,

    /// <summary>The observer crossed a chunk boundary or changed map.</summary>
    ChunkBoundary = 2,

    /// <summary>The observer changed zone, so every alias and chunk was released.</summary>
    ZoneChange = 4,

    /// <summary>The zone's content revision changed.</summary>
    ContentRevision = 8,

    /// <summary>The visibility policy changed.</summary>
    Policy = 16,

    /// <summary>The party membership changed.</summary>
    Party = 32,
}
