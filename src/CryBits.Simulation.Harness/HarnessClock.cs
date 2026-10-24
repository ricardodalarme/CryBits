using CryBits.Core.Time;

namespace CryBits.Simulation.Harness;

/// <summary>
/// The virtual tick clock of a harness run.
/// </summary>
/// <remarks>
/// <para>
/// The clock is the only source of time in the harness. It starts at a configured tick and advances exactly
/// one tick per simulated frame; it never reads <see cref="DateTime"/>, <see cref="Environment.TickCount"/>,
/// or any other wall-clock source, so two runs of the same schedule observe exactly the same tick sequence.
/// </para>
/// <para>
/// The clock is deliberately mutable and single-threaded: one harness world owns one clock, and only
/// <see cref="HarnessWorld.RunTick"/> advances it.
/// </para>
/// </remarks>
public sealed class HarnessClock
{
    private readonly Tick _start;

    /// <summary>Initializes a clock at a start tick and frequency.</summary>
    /// <param name="start">The first tick the run simulates.</param>
    /// <param name="rate">The fixed simulation frequency.</param>
    public HarnessClock(Tick start, TickRate rate)
    {
        _start = start;
        Current = start;
        Rate = rate;
    }

    /// <summary>Gets the tick the clock currently points at.</summary>
    public Tick Current { get; private set; }

    /// <summary>Gets the fixed simulation frequency.</summary>
    public TickRate Rate { get; }

    /// <summary>Gets the number of ticks advanced since construction.</summary>
    public long ElapsedTicks => Current.Value - _start.Value;

    /// <summary>Gets a value indicating whether the clock has advanced at least once.</summary>
    public bool HasAdvanced => Current.Value > _start.Value;

    /// <summary>Advances the clock by exactly one tick and returns the new tick.</summary>
    /// <returns>The tick that is about to be simulated.</returns>
    public Tick Advance()
    {
        Current = Current.Next;
        return Current;
    }
}
