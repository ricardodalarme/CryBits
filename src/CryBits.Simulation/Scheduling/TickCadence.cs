using System.Globalization;
using CryBits.Core.Time;

namespace CryBits.Simulation.Scheduling;

/// <summary>
/// How often one system runs relative to the simulation tick.
/// </summary>
/// <remarks>
/// <para>
/// A cadence is scheduler metadata for a single system; it is not the world frequency. The world
/// frequency is <see cref="TickRate"/>, and the two evolve independently. Never reuse a cadence as a
/// tick rate or the other way around.
/// </para>
/// <para>
/// <see cref="EveryN"/> runs when the tick number is a multiple of the interval, so tick zero always
/// runs. Systems must not keep a <c>_lastTick</c> field to implement their own cadence; declare it here
/// so the plan stays deterministic and inspectable.
/// </para>
/// <para>
/// A <see langword="default"/> instance is invalid because its interval is zero. Use
/// <see cref="EveryTick"/> or <see cref="EveryN"/>.
/// </para>
/// </remarks>
public readonly record struct TickCadence
{
    private TickCadence(int interval)
    {
        Interval = interval;
    }

    /// <summary>Gets the cadence that runs the system on every tick.</summary>
    public static TickCadence EveryTick => new(1);

    /// <summary>The number of ticks between two runs.</summary>
    /// <remarks>One means every tick. Zero means the cadence was never initialized.</remarks>
    public int Interval { get; }

    /// <summary>Gets a value indicating whether the system runs on every tick.</summary>
    public bool IsEveryTick => Interval == 1;

    /// <summary>Creates the cadence that runs once every <paramref name="interval"/> ticks.</summary>
    /// <param name="interval">The number of ticks between two runs. Must be positive.</param>
    /// <returns>A cadence with the supplied interval.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="interval"/> is not positive.</exception>
    public static TickCadence EveryN(int interval)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(interval);
        return new TickCadence(interval);
    }

    /// <summary>Determines whether a system with this cadence runs on a tick.</summary>
    /// <param name="tick">The tick being scheduled.</param>
    /// <returns>
    /// <see langword="true"/> when the tick number is a multiple of <see cref="Interval"/>; tick zero is
    /// always due.
    /// </returns>
    /// <exception cref="InvalidOperationException">This value is a <see langword="default"/> instance.</exception>
    public bool IsDue(Tick tick)
    {
        if (Interval < 1)
        {
            throw new InvalidOperationException(
                "The cadence is not initialized; use TickCadence.EveryTick or TickCadence.EveryN."
            );
        }

        return tick.Value % Interval == 0;
    }

    /// <inheritdoc />
    /// <remarks>The text is formatted with the invariant culture.</remarks>
    public override string ToString() =>
        Interval switch
        {
            0 => "uninitialized",
            1 => "every-tick",
            _ => string.Create(CultureInfo.InvariantCulture, $"every:{Interval}"),
        };
}
