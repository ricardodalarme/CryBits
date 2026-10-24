using CryBits.Core.Time;

namespace CryBits.Server.Ticking;

/// <summary>
/// What one persistence pump did.
/// </summary>
/// <param name="Enqueued">The snapshots handed to the persistence worker.</param>
/// <param name="Deferred">The snapshots still waiting for their debounce deadline or a free save slot.</param>
/// <param name="Rejected">The snapshots the boundary refused and will retry.</param>
/// <param name="Degraded">Whether the boundary is unhealthy: a save was rejected or a flush failed.</param>
public readonly record struct PersistencePumpResult(
    int Enqueued,
    int Deferred,
    int Rejected,
    bool Degraded);

/// <summary>
/// The tick's durable boundary: extract, debounce, and enqueue character snapshots.
/// </summary>
/// <remarks>
/// The step never writes to a database. It moves immutable records into the worker's queue and reports
/// backpressure, so a slow store slows the queue instead of the tick. The worker owns the actual write,
/// the optimistic conflict handling, and the flush. The boundary must be flushed only after the tick driver
/// stopped; a flush seals it.
/// </remarks>
public interface IPersistenceTickStep
{
    /// <summary>Returns whether the boundary is currently degraded.</summary>
    bool IsDegraded { get; }

    /// <summary>Starts one authoritative tick for the persistence boundary.</summary>
    /// <param name="tick">The tick about to run.</param>
    /// <remarks>
    /// The persistence phase extracts snapshots during the zone tick, so the boundary must know the tick
    /// before any extraction happens. A snapshot enqueued before <see cref="BeginTick"/> is stamped with
    /// the previous tick, which would start or end its debounce window one tick early.
    /// </remarks>
    void BeginTick(Tick tick);

    /// <summary>Enqueues every snapshot that is due and reports backpressure.</summary>
    /// <param name="tick">The tick that just ran.</param>
    /// <returns>What the pump did.</returns>
    PersistencePumpResult Pump(Tick tick);
}
