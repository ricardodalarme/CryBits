using CryBits.Core.Math;
using CryBits.Presentation.Interpolation;
using CryBits.Presentation.Views;

namespace CryBits.Client.Tests.Replication;

/// <summary>Interpolation between authoritative samples and the clamped render time.</summary>
public sealed class PositionInterpolatorTests
{
    private const int Units = PositionInterpolator.UnitsPerTick;

    [Fact]
    public void Interpolate_AtTheOlderSample_ReturnsItExactly()
    {
        var history = History();

        PositionView position = PositionInterpolator.Interpolate(history, 10 * Units, out int fraction);

        Assert.Equal(0, fraction);
        Assert.Equal(new TilePosition(2, 2), position.Tile);
        Assert.Equal(new WorldPosition(2560, 2560), position.World);
        Assert.Equal(Direction.Right, position.Facing);
    }

    [Fact]
    public void Interpolate_AtTheHalfwayPoint_ReturnsTheMidpoint()
    {
        var history = History();

        PositionView position = PositionInterpolator.Interpolate(history, (10 * Units) + (Units / 2), out int fraction);

        Assert.Equal(PositionInterpolator.FractionScale / 2, fraction);
        Assert.Equal(new WorldPosition(3072, 2560), position.World);
        Assert.Equal(new TilePosition(2, 2), position.Tile);
        Assert.Equal(Direction.Right, position.Facing);
    }

    [Fact]
    public void Interpolate_AtTheNewerSample_ReturnsItExactly()
    {
        var history = History();

        PositionView position = PositionInterpolator.Interpolate(history, 11 * Units, out int fraction);

        Assert.Equal(PositionInterpolator.FractionScale, fraction);
        Assert.Equal(new WorldPosition(3584, 2560), position.World);
        Assert.Equal(new TilePosition(3, 2), position.Tile);
    }

    [Fact]
    public void Interpolate_BeforeTheWindow_ClampsToTheOldestSample()
    {
        var history = History();

        PositionView position = PositionInterpolator.Interpolate(history, 0);

        Assert.Equal(history[0].Value, position);
    }

    [Fact]
    public void Interpolate_AfterTheWindow_ClampsAndNeverExtrapolates()
    {
        var history = History();

        PositionView position = PositionInterpolator.Interpolate(history, 1_000 * Units);

        Assert.Equal(history[^1].Value, position);
    }

    [Fact]
    public void Interpolate_WithOneSample_ReturnsIt()
    {
        IReadOnlyList<SnapshotSample<PositionView>> samples =
            [new SnapshotSample<PositionView>(4, 1, Sample(1, 1))];

        Assert.Equal(samples[0].Value, PositionInterpolator.Interpolate(samples, 0));
        Assert.Equal(samples[0].Value, PositionInterpolator.Interpolate(samples, 4 * Units));
        Assert.Equal(samples[0].Value, PositionInterpolator.Interpolate(samples, 100 * Units));
    }

    [Fact]
    public void Interpolate_WithNoSamples_Throws()
    {
        Assert.Throws<ArgumentException>(() => PositionInterpolator.Interpolate([], 0));
    }

    [Fact]
    public void Interpolate_UsesTheSegmentThatContainsTheRenderTime()
    {
        IReadOnlyList<SnapshotSample<PositionView>> samples =
        [
            new SnapshotSample<PositionView>(10, 1, Sample(0, 0)),
            new SnapshotSample<PositionView>(11, 2, Sample(1, 0)),
            new SnapshotSample<PositionView>(12, 3, Sample(1, 1)),
        ];

        PositionView position = PositionInterpolator.Interpolate(samples, (11 * Units) + (Units / 2), out int fraction);

        Assert.Equal(PositionInterpolator.FractionScale / 2, fraction);
        Assert.Equal(new TilePosition(1, 0), position.Tile);
        Assert.Equal(new WorldPosition(1536, 1024), position.World);
    }

    [Fact]
    public void Clock_TracksRenderTimeWithTheConfiguredDelay()
    {
        var clock = new InterpolationClock(delayTicks: 2);

        clock.Reset(50);
        Assert.Equal(48 * Units, clock.RenderTimeUnits);

        clock.Advance(3);
        Assert.Equal(51 * Units, clock.RenderTimeUnits);
    }

    [Fact]
    public void Clock_Clamp_BoundsTheRenderTimeToTheWindow()
    {
        var clock = new InterpolationClock(delayTicks: 2);
        var history = History();

        clock.Reset(10);
        Assert.Equal(10 * Units, clock.Clamp(history));

        clock.Advance(10);
        Assert.Equal(11 * Units, clock.Clamp(history));

        clock.Reset(0);
        Assert.Equal(10 * Units, clock.Clamp(history));
    }

    [Fact]
    public void Clock_Resolve_ClampsWhenTheStreamStalls()
    {
        var clock = new InterpolationClock(delayTicks: 1);
        var history = History();

        clock.Reset(100);

        Assert.Equal(history[^1].Value, clock.Resolve(history));
    }

    [Fact]
    public void HugeTicks_SaturateInsteadOfThrowing()
    {
        // The tick comes from the wire: a hostile value must clamp the render window, not fault a frame.
        long saturated = PositionInterpolator.TickToUnits(ulong.MaxValue);

        Assert.True(saturated <= long.MaxValue);
        Assert.Equal(PositionInterpolator.TickToUnits(PositionInterpolator.MaxTick), saturated);
        Assert.Equal(PositionInterpolator.MaxTick, (ulong)(saturated / Units));

        IReadOnlyList<SnapshotSample<PositionView>> samples =
        [
            new SnapshotSample<PositionView>(0, 1, Sample(0, 0)),
            new SnapshotSample<PositionView>(ulong.MaxValue, 2, Sample(4, 4)),
        ];

        PositionView clamped = PositionInterpolator.Interpolate(samples, long.MaxValue);
        Assert.Equal(samples[^1].Value, clamped);

        var clock = new InterpolationClock(delayTicks: 1);
        clock.Reset(ulong.MaxValue);
        Assert.True(clock.RenderTimeUnits <= long.MaxValue);

        clock.Advance(int.MaxValue);
        Assert.Equal(long.MaxValue, clock.RenderTimeUnits);
        Assert.Equal(PositionInterpolator.TickToUnits(ulong.MaxValue), clock.Clamp(samples));
        Assert.Equal(samples[^1].Value, clock.Resolve(samples));
    }

    [Fact]
    public void Clock_RejectsNegativeConfiguration()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new InterpolationClock(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new InterpolationClock().Advance(-1));
    }

    private static IReadOnlyList<SnapshotSample<PositionView>> History()
    {
        return
        [
            new SnapshotSample<PositionView>(10, 1, Sample(2, 2)),
            new SnapshotSample<PositionView>(11, 2, Sample(3, 2)),
        ];
    }

    private static PositionView Sample(int tileX, int tileY)
    {
        return new PositionView(
            new TilePosition(tileX, tileY),
            new WorldPosition((tileX * WorldUnits.PerTile) + 512, (tileY * WorldUnits.PerTile) + 512),
            Direction.Right);
    }
}
