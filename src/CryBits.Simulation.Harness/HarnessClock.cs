using CryBits.Core.Time;

namespace CryBits.Simulation.Harness;

/// <summary>
/// The virtual tick clock of a harness run.
/// </summary>
/// <remarks>
/// <para>
/// The clock is the only source of time in the harness. It starts positioned on the configured start tick and
/// hands that tick out first, so the first simulated frame is exactly <see cref="HarnessOptions.StartTick"/>.
/// It never reads the wall clock or a process tick counter, so two runs of the same schedule observe exactly the
/// same tick sequence.
/// </para>
/// <para>
/// The clock is deliberately mutable and single-threaded: one harness world owns one clock, and only
/// <see cref="HarnessWorld.RunTick"/> advances it.
/// </para>
/// </remarks>
public sealed class HarnessClock
{
    private readonly Tick _start;
    private Tick _next;

    /// <summary>Initializes a clock at a start tick and frequency.</summary>
    /// <param name="start">The first tick the run simulates.</param>
    /// <param name="rate">The fixed simulation frequency.</param>
    public HarnessClock(Tick start, TickRate rate)
    {
        _start = start;
        _next = start;
        Rate = rate;
    }

    /// <summary>Gets the next tick the run will simulate.</summary>
    public Tick Current => _next;

    /// <summary>Gets the fixed simulation frequency.</summary>
    public TickRate Rate { get; }

    /// <summary>Gets the number of ticks the clock has handed out.</summary>
    public long ElapsedTicks => _next.Value - _start.Value;

    /// <summary>Gets a value indicating whether the clock has handed out at least one tick.</summary>
    public bool HasAdvanced => _next.Value > _start.Value;

    /// <summary>Hands out the next tick and advances the clock past it.</summary>
    /// <returns>The tick that is about to be simulated.</returns>
    public Tick Advance()
    {
        var tick = _next;
        _next = _next.Next;
        return tick;
    }
}
