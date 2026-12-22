using CryBits.Core.Ids;
using CryBits.Core.Time;
using System.Globalization;

namespace CryBits.Simulation.Harness.Invariants;

/// <summary>
/// One detected invariant violation at one tick.
/// </summary>
/// <remarks>
/// A violation names the category, the tick it was observed at, and the entity involved (or
/// <see cref="EntityHandle.None"/> when the violation is world-scoped). The message is written to be read by
/// a human reviewing a failed run, so it always explains which invariant failed and what the observed state
/// was.
/// </remarks>
/// <param name="Code">The invariant category.</param>
/// <param name="Tick">The tick the violation was observed at.</param>
/// <param name="Entity">The entity involved, or <see cref="EntityHandle.None"/>.</param>
/// <param name="Message">The human-readable explanation.</param>
public readonly record struct InvariantViolation(
    InvariantCode Code,
    Tick Tick,
    EntityHandle Entity,
    string Message)
{
    /// <summary>Returns the violation as a single diagnostic line.</summary>
    /// <returns>A stable, culture-invariant description of the violation.</returns>
    public override string ToString() => string.Create(
        CultureInfo.InvariantCulture,
        $"[{Code}] tick {Tick.Value} entity {Entity}: {Message}");
}
