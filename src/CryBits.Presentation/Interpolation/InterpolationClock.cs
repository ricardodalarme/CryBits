using CryBits.Presentation.Views;

namespace CryBits.Presentation.Interpolation;

/// <summary>
/// Tracks the render time remote entities are interpolated at.
/// </summary>
/// <remarks>
/// <para>
/// The clock never reads a wall clock: the host advances it with the elapsed simulation ticks it
/// already owns, so a paused, accelerated, or replayed timeline behaves identically on every host.
/// </para>
/// <para>
/// The render time trails the newest snapshot by a fixed number of ticks, so there is always a newer
/// sample to interpolate towards. The delay is a policy value supplied by the host, not a measurement.
/// </para>
/// <para>
/// <see cref="Clamp"/> bounds the render time to the replica's sample window. Rendering at the newest
/// sample is a freeze, not an extrapolation, which is the deliberate trade-off for a client that must
/// never predict an authoritative position.
/// </para>
/// </remarks>
public sealed class InterpolationClock
{
    /// <summary>Creates a clock from a render delay in ticks.</summary>
    /// <param name="delayTicks">How far behind the newest snapshot to render, in ticks; must not be negative.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delayTicks"/> is negative.</exception>
    public InterpolationClock(int delayTicks = 2)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(delayTicks);

        DelayTicks = delayTicks;
        RenderTimeUnits = 0;
    }

    /// <summary>The number of ticks the render time trails the newest snapshot.</summary>
    public int DelayTicks { get; }

    /// <summary>The current render time in <see cref="PositionInterpolator.UnitsPerTick"/> units.</summary>
    public long RenderTimeUnits { get; private set; }

    /// <summary>Restarts the clock at the newest applied snapshot.</summary>
    /// <param name="serverTick">The tick of the newest applied snapshot.</param>
    /// <remarks>
    /// A reset happens on a keyframe, a zone change, and a reconnect, where continuing from the old
    /// timeline would interpolate across an authoritative discontinuity.
    /// </remarks>
    public void Reset(ulong serverTick)
    {
        long units = PositionInterpolator.TickToUnits(serverTick);
        long delay = (long)DelayTicks * PositionInterpolator.UnitsPerTick;
        RenderTimeUnits = units > long.MinValue + delay ? units - delay : long.MinValue;
    }

    /// <summary>Advances the render time by the ticks the host simulated.</summary>
    /// <param name="elapsedTicks">The number of ticks since the last advance; must not be negative.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="elapsedTicks"/> is negative.</exception>
    public void Advance(int elapsedTicks)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(elapsedTicks);

        long delta = (long)elapsedTicks * PositionInterpolator.UnitsPerTick;
        RenderTimeUnits = RenderTimeUnits > long.MaxValue - delta
            ? long.MaxValue
            : RenderTimeUnits + delta;
    }

    /// <summary>Clamps the render time to a sample window.</summary>
    /// <param name="samples">The authoritative samples, oldest first. Must not be empty.</param>
    /// <returns>The render time bounded to the window, in <see cref="PositionInterpolator.UnitsPerTick"/> units.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="samples"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="samples"/> is empty.</exception>
    public long Clamp(IReadOnlyList<SnapshotSample<PositionView>> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);

        if (samples.Count == 0)
        {
            throw new ArgumentException("Clamping needs at least one sample.", nameof(samples));
        }

        long oldest = PositionInterpolator.TickToUnits(samples[0].Tick);
        long newest = PositionInterpolator.TickToUnits(samples[^1].Tick);
        return Math.Clamp(RenderTimeUnits, oldest, newest);
    }

    /// <summary>Resolves the placement to render for one entity this frame.</summary>
    /// <param name="samples">The authoritative samples, oldest first. Must not be empty.</param>
    /// <returns>The clamped, interpolated placement.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="samples"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="samples"/> is empty.</exception>
    public PositionView Resolve(IReadOnlyList<SnapshotSample<PositionView>> samples)
    {
        long clamped = Clamp(samples);
        return PositionInterpolator.Interpolate(samples, clamped);
    }
}
