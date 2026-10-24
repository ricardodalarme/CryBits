using CryBits.Core.Time;

namespace CryBits.Server.Ticking;

/// <summary>
/// The composed authoritative tick host the server runtime owns.
/// </summary>
/// <remarks>
/// <para>
/// The runtime depends on this seam instead of the concrete host so its lifecycle can be asserted with a
/// fake, and so a host that composes no tick can still be started and stopped in the documented order.
/// </para>
/// <para>
/// The lifecycle is staged: <see cref="StartAsync"/> starts the fixed-rate loop, <see cref="StopAsync"/>
/// stops it, <see cref="ReleaseSessionsAsync"/> retires every observer and builder ledger once the sessions
/// drained, and <see cref="FlushPersistenceAsync"/> writes the pending character snapshots. Only the last
/// step awaits storage, and it never runs on the tick thread.
/// </para>
/// </remarks>
public interface IServerTickHost
{
    /// <summary>Whether the tick loop is running.</summary>
    /// <remarks>
    /// This describes the loop only (ADR-055). A tick that faulted does not make the host "not running":
    /// the loop keeps its cadence and the fault is reported through the fault counters.
    /// </remarks>
    bool IsRunning { get; }

    /// <summary>The last tick that completed, or the tick before the start when none ran.</summary>
    Tick LastTick { get; }

    /// <summary>The number of ticks that faulted since the host started.</summary>
    long FaultedTickCount { get; }

    /// <summary>The number of observers the tick currently replicates.</summary>
    int ObserverCount { get; }

    /// <summary>Starts the fixed-rate authoritative loop.</summary>
    /// <param name="cancellationToken">Cancels startup.</param>
    /// <returns>A task that completes when the loop is running.</returns>
    Task StartAsync(CancellationToken cancellationToken = default);

    /// <summary>Stops the fixed-rate authoritative loop.</summary>
    /// <param name="cancellationToken">Cancels the wait for the loop.</param>
    /// <returns>A task that completes when the loop has stopped.</returns>
    Task StopAsync(CancellationToken cancellationToken = default);

    /// <summary>Releases every observer, builder ledger, and character binding.</summary>
    /// <param name="cancellationToken">Cancels the release.</param>
    /// <returns>A task that completes when every session is released.</returns>
    /// <remarks>Idempotent, and safe to call when the loop is already stopped.</remarks>
    ValueTask ReleaseSessionsAsync(CancellationToken cancellationToken = default);

    /// <summary>Flushes the character persistence boundary.</summary>
    /// <param name="timeout">The flush deadline.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns><see langword="true"/> when every pending snapshot was written.</returns>
    Task<bool> FlushPersistenceAsync(TimeSpan timeout, CancellationToken cancellationToken = default);
}
