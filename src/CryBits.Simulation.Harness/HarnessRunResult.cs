using CryBits.Core.Time;
using CryBits.Simulation.Harness.Invariants;
using System.Collections.Immutable;

namespace CryBits.Simulation.Harness;

/// <summary>
/// The outcome of one simulated tick.
/// </summary>
/// <param name="Tick">The tick that was simulated.</param>
/// <param name="StateHash">The canonical state fingerprint after the tick settled.</param>
/// <param name="Violations">The invariant violations observed after the tick, or an empty array.</param>
public readonly record struct HarnessTickResult(
    Tick Tick,
    ulong StateHash,
    ImmutableArray<InvariantViolation> Violations);

/// <summary>
/// The outcome of a harness run.
/// </summary>
/// <remarks>
/// A run is the ordered per-tick hashes plus the final fingerprint. Two runs of the same scenario must produce
/// identical sequences, and a replay record stores exactly that sequence.
/// </remarks>
public sealed class HarnessRunResult
{
    /// <summary>Initializes a run result.</summary>
    /// <param name="ticks">The per-tick results, in simulated order.</param>
    /// <exception cref="ArgumentException"><paramref name="ticks"/> is the default array.</exception>
    public HarnessRunResult(ImmutableArray<HarnessTickResult> ticks)
    {
        if (ticks.IsDefault)
        {
            throw new ArgumentException("The tick result array must be initialized.", nameof(ticks));
        }

        Ticks = ticks;
    }

    /// <summary>Gets the per-tick results, in simulated order.</summary>
    public ImmutableArray<HarnessTickResult> Ticks { get; }

    /// <summary>Gets the number of ticks the run simulated.</summary>
    public int TickCount => Ticks.Length;

    /// <summary>Gets the canonical per-tick state hashes, in simulated order.</summary>
    public ImmutableArray<ulong> TickHashes
    {
        get
        {
            var hashes = ImmutableArray.CreateBuilder<ulong>(Ticks.Length);

            for (var index = 0; index < Ticks.Length; index++)
            {
                hashes.Add(Ticks[index].StateHash);
            }

            return hashes.MoveToImmutable();
        }
    }

    /// <summary>Gets the fingerprint of the final simulated state, or zero when no tick ran.</summary>
    public ulong FinalHash => Ticks.Length == 0 ? 0 : Ticks[Ticks.Length - 1].StateHash;

    /// <summary>Gets every violation observed across the run, in tick order.</summary>
    public ImmutableArray<InvariantViolation> Violations
    {
        get
        {
            var violations = ImmutableArray.CreateBuilder<InvariantViolation>();

            for (var index = 0; index < Ticks.Length; index++)
            {
                var tickViolations = Ticks[index].Violations;

                for (var violation = 0; violation < tickViolations.Length; violation++)
                {
                    violations.Add(tickViolations[violation]);
                }
            }

            return violations.MoveToImmutable();
        }
    }
}
