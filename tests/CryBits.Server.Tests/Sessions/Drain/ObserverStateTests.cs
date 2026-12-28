using CryBits.Core.Ids;
using CryBits.Server.Sessions.Drain;

namespace CryBits.Server.Tests.Sessions.Drain;

/// <summary>Verifies the session facts: zone, acknowledgement baselines, and bandwidth.</summary>
public sealed class ObserverStateTests
{
    [Fact]
    public void Acknowledgements_only_advance()
    {
        var observer = new ObserverState();

        Assert.True(observer.AcknowledgeSnapshot(5));
        Assert.False(observer.AcknowledgeSnapshot(4));
        Assert.False(observer.AcknowledgeSnapshot(5));
        Assert.Equal(5u, observer.LastAckedSnapshot);

        Assert.True(observer.AcknowledgeInput(3));
        Assert.False(observer.AcknowledgeInput(2));
        Assert.Equal(3u, observer.LastAckedInput);
    }

    [Fact]
    public void Round_trip_records_jitter_and_bandwidth()
    {
        var observer = new ObserverState();

        observer.RecordRoundTrip(40);
        observer.RecordRoundTrip(55);
        observer.RecordBandwidth(4096);

        Assert.Equal(55, observer.RoundTripMilliseconds);
        Assert.Equal(15, observer.JitterMilliseconds);
        Assert.Equal(4096, observer.BytesPerSecond);
    }

    [Fact]
    public void Entering_a_different_zone_clears_the_baseline()
    {
        var observer = new ObserverState();
        var first = new ZoneId(Guid.CreateVersion7());
        var second = new ZoneId(Guid.CreateVersion7());

        observer.EnterZone(first);
        observer.AcknowledgeSnapshot(9);
        observer.AcknowledgeInput(4);

        observer.EnterZone(first);
        Assert.Equal(9u, observer.LastAckedSnapshot);
        Assert.Equal(4u, observer.LastAckedInput);

        observer.EnterZone(second);
        Assert.Equal(second, observer.Zone);
        Assert.Equal(0u, observer.LastAckedSnapshot);
        Assert.Equal(0u, observer.LastAckedInput);
        Assert.False(observer.HasAckedSnapshot);
    }

    [Fact]
    public void Release_clears_every_session_fact()
    {
        var observer = new ObserverState();
        var zone = new ZoneId(Guid.CreateVersion7());
        observer.EnterZone(zone);
        observer.AcknowledgeSnapshot(9);
        observer.AcknowledgeInput(3);
        observer.RecordRoundTrip(40);
        observer.RecordBandwidth(2048);

        observer.Release();

        Assert.Equal(ZoneId.Empty, observer.Zone);
        Assert.Equal(0u, observer.LastAckedSnapshot);
        Assert.Equal(0u, observer.LastAckedInput);
        Assert.Equal(0, observer.RoundTripMilliseconds);
        Assert.Equal(0, observer.JitterMilliseconds);
        Assert.Equal(0, observer.BytesPerSecond);
    }

    [Fact]
    public void An_empty_zone_is_rejected()
    {
        var observer = new ObserverState();

        _ = Assert.Throws<ArgumentException>(() => observer.EnterZone(ZoneId.Empty));
    }

    [Fact]
    public void An_acknowledgement_from_the_previous_zone_cannot_become_the_new_baseline()
    {
        var observer = new ObserverState();
        var first = new ZoneId(Guid.CreateVersion7());
        var second = new ZoneId(Guid.CreateVersion7());

        observer.EnterZone(first);
        Assert.True(observer.TryAcknowledge(9, 4, first));
        var firstGeneration = observer.ZoneGeneration;

        // The tick thread performs the warp handoff.
        observer.EnterZone(second);

        Assert.Equal(second, observer.Zone);
        Assert.True(observer.ZoneGeneration > firstGeneration);
        Assert.Equal(0u, observer.LastAckedSnapshot);
        Assert.Equal(0u, observer.LastAckedInput);

        // A delayed acknowledgement naming the zone the session left is rejected atomically.
        Assert.False(observer.TryAcknowledge(9, 4, first));
        Assert.Equal(0u, observer.LastAckedSnapshot);
        Assert.Equal(0u, observer.LastAckedInput);

        // The new zone's acknowledgement is accepted.
        Assert.True(observer.TryAcknowledge(3, 2, second));
        Assert.Equal(3u, observer.LastAckedSnapshot);
        Assert.Equal(2u, observer.LastAckedInput);
    }

    [Fact]
    public void Entering_the_same_zone_again_keeps_the_generation()
    {
        var observer = new ObserverState();
        var zone = new ZoneId(Guid.CreateVersion7());

        observer.EnterZone(zone);
        var generation = observer.ZoneGeneration;
        observer.EnterZone(zone);

        Assert.Equal(generation, observer.ZoneGeneration);
    }
}
