using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Server.Sessions;

namespace CryBits.Server.Tests.Sessions;

/// <summary>Verifies observer baselines, bandwidth, and alias release.</summary>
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
    public void Aliases_and_reservations_are_released()
    {
        var observer = new ObserverState();
        var zone = new ZoneId(Guid.CreateVersion7());
        observer.EnterZone(zone);
        observer.SetVisibleChunks([new ChunkCoord(0, 0), new ChunkCoord(1, 0)]);
        observer.Aliases.Set(new WireEntityId(1), EntityKey.New());
        observer.AcknowledgeSnapshot(9);

        observer.Release();

        Assert.Empty(observer.VisibleChunks);
        Assert.Equal(0, observer.Aliases.Count);
        Assert.Equal(ZoneId.Empty, observer.Zone);
        Assert.Equal(0u, observer.LastAckedSnapshot);
    }
}
