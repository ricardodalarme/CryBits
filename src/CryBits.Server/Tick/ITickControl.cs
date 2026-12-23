using CryBits.Core.Time;

namespace CryBits.Server.Ticking;

/// <summary>
/// Development-only control over the authoritative tick loop.
/// </summary>
/// <remarks>
/// A production server does not expose these operations. They exist for an agent-driven development
/// server that pauses, steps a fixed number of ticks, and resumes without changing the authority of the
/// tick pipeline. Pausing stops new ticks from starting; a step runs exactly the requested number of
/// ticks while the loop stays paused.
/// </remarks>
public interface ITickControl
{
    /// <summary>Whether the loop is paused.</summary>
    bool IsPaused { get; }

    /// <summary>The last tick that completed.</summary>
    Tick LastTick { get; }

    /// <summary>Pauses the loop and waits until no tick is in progress.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>A task that completes when the loop is paused at a tick boundary.</returns>
    Task PauseAsync(CancellationToken cancellationToken = default);

    /// <summary>Resumes the fixed-rate loop from the current tick.</summary>
    void Resume();

    /// <summary>Pauses the loop if needed and runs exactly the requested number of ticks.</summary>
    /// <param name="ticks">The positive number of ticks to run.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The last tick that completed.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ticks"/> is not positive.</exception>
    Task<Tick> StepAsync(int ticks, CancellationToken cancellationToken = default);
}
