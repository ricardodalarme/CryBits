using CryBits.Core.Math;
using CryBits.Presentation.Views;

namespace CryBits.Presentation.Interpolation;

/// <summary>
/// Interpolates remote entity placement between two authoritative samples.
/// </summary>
/// <remarks>
/// <para>
/// Remote entities never extrapolate: the render time is clamped to the sample window, so a stalled
/// snapshot stream freezes the entity on its newest authoritative position instead of predicting a
/// step the server never committed. The local player is not interpolated; it is drawn from the
/// predicted state in <c>CryBits.Client.Runtime.Prediction</c>.
/// </para>
/// <para>
/// Render time is expressed in <see cref="UnitsPerTick"/> units of a simulation tick, so the whole
/// pipeline stays integer-only and deterministic. Fractional positions inside a tick are a
/// presentation concern, not an authoritative one.
/// </para>
/// <para>
/// The facing and tile switch to the newer sample only when the render time reaches it. A renderer
/// therefore draws the entity walking towards the target tile while its collision tile still names
/// the origin, which is exactly how the authoritative movement component behaves.
/// </para>
/// </remarks>
public static class PositionInterpolator
{
    /// <summary>The number of render-time units in one simulation tick.</summary>
    public const int UnitsPerTick = 1024;

    /// <summary>The factor denominator used for interpolation.</summary>
    public const int FractionScale = UnitsPerTick;

    /// <summary>The largest tick that converts to render-time units without overflowing.</summary>
    public static ulong MaxTick { get; } = (ulong)(long.MaxValue / UnitsPerTick);

    /// <summary>Converts a tick count to render-time units, saturating at the representable maximum.</summary>
    /// <param name="tick">The tick to convert.</param>
    /// <returns>The tick in render-time units, clamped to <see cref="long.MaxValue"/>.</returns>
    /// <remarks>
    /// Saturation matters because the tick comes from the wire: a hostile or corrupt
    /// <see cref="ulong.MaxValue"/> must clamp the render window, never throw out of a frame.
    /// </remarks>
    public static long TickToUnits(ulong tick)
    {
        ulong clamped = Math.Min(tick, MaxTick);
        return (long)clamped * UnitsPerTick;
    }

    /// <summary>Interpolates a position at a clamped render time.</summary>
    /// <param name="samples">The authoritative samples, oldest first. Must not be empty.</param>
    /// <param name="renderTimeUnits">The render time in <see cref="UnitsPerTick"/> units.</param>
    /// <returns>The interpolated placement.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="samples"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="samples"/> is empty.</exception>
    public static PositionView Interpolate(
        IReadOnlyList<SnapshotSample<PositionView>> samples,
        long renderTimeUnits)
    {
        ArgumentNullException.ThrowIfNull(samples);

        if (samples.Count == 0)
        {
            throw new ArgumentException("Interpolation needs at least one sample.", nameof(samples));
        }

        return Interpolate(samples, renderTimeUnits, out _);
    }

    /// <summary>Interpolates a position and reports the segment factor that produced it.</summary>
    /// <param name="samples">The authoritative samples, oldest first. Must not be empty.</param>
    /// <param name="renderTimeUnits">The render time in <see cref="UnitsPerTick"/> units.</param>
    /// <param name="fraction">
    /// The factor in <c>0..<see cref="FractionScale"/></c> between the two samples used.
    /// </param>
    /// <returns>The interpolated placement.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="samples"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="samples"/> is empty.</exception>
    /// <remarks>
    /// The factor is zero at the oldest sample, <see cref="FractionScale"/> at the newest one, and
    /// reports the clamped position when the render time falls outside the sample window.
    /// </remarks>
    public static PositionView Interpolate(
        IReadOnlyList<SnapshotSample<PositionView>> samples,
        long renderTimeUnits,
        out int fraction)
    {
        ArgumentNullException.ThrowIfNull(samples);

        if (samples.Count == 0)
        {
            throw new ArgumentException("Interpolation needs at least one sample.", nameof(samples));
        }

        SnapshotSample<PositionView> oldest = samples[0];
        SnapshotSample<PositionView> newest = samples[^1];

        long oldestUnits = TickToUnits(oldest.Tick);
        long newestUnits = TickToUnits(newest.Tick);

        if (renderTimeUnits <= oldestUnits)
        {
            fraction = 0;
            return oldest.Value;
        }

        if (renderTimeUnits >= newestUnits)
        {
            fraction = FractionScale;
            return newest.Value;
        }

        for (var index = 1; index < samples.Count; index++)
        {
            long upperUnits = TickToUnits(samples[index].Tick);
            if (renderTimeUnits >= upperUnits)
            {
                continue;
            }

            SnapshotSample<PositionView> lower = samples[index - 1];
            long lowerUnits = TickToUnits(lower.Tick);
            long span = upperUnits - lowerUnits;

            // span is positive because samples are tick-ordered and renderTimeUnits is strictly
            // inside the window; the history never stores two samples with the same tick.
            fraction = span <= 0
                ? FractionScale
                : (int)Math.Clamp((renderTimeUnits - lowerUnits) * FractionScale / span, 0L, FractionScale);

            return Blend(lower.Value, samples[index].Value, fraction);
        }

        fraction = FractionScale;
        return newest.Value;
    }

    /// <summary>Blends two placements with an exact integer factor.</summary>
    /// <param name="older">The placement at factor zero.</param>
    /// <param name="newer">The placement at <see cref="FractionScale"/>.</param>
    /// <param name="fraction">The factor in <c>0..<see cref="FractionScale"/></c>.</param>
    /// <returns>The blended placement.</returns>
    public static PositionView Blend(PositionView older, PositionView newer, int fraction)
    {
        if (fraction <= 0)
        {
            return older;
        }

        if (fraction >= FractionScale)
        {
            return newer;
        }

        WorldPosition world = WorldPosition.Lerp(older.World, newer.World, fraction, FractionScale);
        return new PositionView(older.Tile, world, older.Facing);
    }
}
