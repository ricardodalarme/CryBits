using CryBits.Core.Time;

namespace CryBits.Server.Ticking;

/// <summary>
/// What one authoritative tick did.
/// </summary>
/// <remarks>
/// The result is diagnostic data, not simulation state: it is produced after the tick finished and never
/// feeds back into the world. A faulted zone, a faulted global-domain step, and a rejected persistence
/// enqueue are surfaced here instead of being reduced to a log line, so metrics and a test can observe
/// them.
/// </remarks>
/// <param name="Tick">The tick that ran.</param>
/// <param name="CommandsAccepted">The client commands appended to a zone buffer.</param>
/// <param name="CommandsRejected">The commands rejected with a <c>CommandRejectedEvent</c>.</param>
/// <param name="ZonesTicked">The zones whose graph ran to completion.</param>
/// <param name="ZonesFaulted">The zones aborted because a system threw.</param>
/// <param name="GlobalDomainFaulted">Whether the global-domain step threw.</param>
/// <param name="SavesEnqueued">The character snapshots handed to the persistence worker.</param>
/// <param name="SavesRejected">The character snapshots the persistence boundary refused.</param>
/// <param name="StateHash">The deterministic fingerprint of every zone after the tick.</param>
public readonly record struct TickResult(
    Tick Tick,
    int CommandsAccepted,
    int CommandsRejected,
    int ZonesTicked,
    int ZonesFaulted,
    bool GlobalDomainFaulted,
    int SavesEnqueued,
    int SavesRejected,
    ulong StateHash)
{
    /// <summary>Returns <see langword="true"/> when the tick surfaced a fault.</summary>
    public bool IsFaulted => ZonesFaulted != 0 || GlobalDomainFaulted;
}

/// <summary>
/// One authoritative tick, executed on the tick thread.
/// </summary>
/// <remarks>
/// The driver owns time, cadence, lag, and metrics; the step owns the ordered tick work. The split keeps
/// the fixed-step loop testable with a fake step and the tick sequence testable with a manual clock.
/// </remarks>
public interface ITickStep
{
    /// <summary>Runs one authoritative tick.</summary>
    /// <param name="tick">The tick to run.</param>
    /// <returns>What the tick did.</returns>
    /// <remarks>
    /// An expected failure (a rejected command, a faulted zone) is returned in the result, never thrown.
    /// The driver treats an exception as an invariant violation of the tick pipeline itself.
    /// </remarks>
    TickResult Execute(Tick tick);
}
