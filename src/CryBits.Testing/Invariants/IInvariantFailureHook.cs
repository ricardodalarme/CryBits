using CryBits.Core.Time;

namespace CryBits.Simulation.Harness.Invariants;

/// <summary>
/// A harness hook that can inject a synthetic invariant violation at one tick.
/// </summary>
/// <remarks>
/// <para>
/// Failure injection exists so a test can prove the per-tick check runs, names the right category, and
/// throws a message a reviewer can act on. A hook is consulted once per tick, after the real checks, and
/// adds at most one violation.
/// </para>
/// <para>
/// Implementations must be pure and deterministic: the same tick must always produce the same violation, or
/// the hook would make the run itself non-reproducible.
/// </para>
/// </remarks>
public interface IInvariantFailureHook
{
    /// <summary>Attempts to produce the synthetic violation for a tick.</summary>
    /// <param name="tick">The tick that was just simulated.</param>
    /// <param name="violation">The injected violation when the hook fires.</param>
    /// <returns><see langword="true"/> when the hook fired at <paramref name="tick"/>.</returns>
    bool TryCreateViolation(Tick tick, out InvariantViolation violation);
}
