using CryBits.Networking.Abstractions;
using CryBits.Networking.Channels;
using CryBits.Networking.Loopback;

namespace CryBits.Networking.Tests;

/// <summary>
/// Guards the option surface against values the deterministic loopback cannot honor.
/// </summary>
public sealed class OptionsValidationTests
{
    [Fact]
    public void NegativeLatency_IsRejected()
    {
        var options = new LoopbackNetworkOptions { Latency = TimeSpan.FromMilliseconds(-1) };

        Assert.Throws<ArgumentOutOfRangeException>(() => new LoopbackNetwork(options));
    }

    [Fact]
    public void NegativeJitter_IsRejected()
    {
        var options = new LoopbackNetworkOptions { Jitter = TimeSpan.FromMilliseconds(-1) };

        Assert.Throws<ArgumentOutOfRangeException>(() => new LoopbackNetwork(options));
    }

    [Fact]
    public void JitterThatOverflowsTheDrawRange_IsRejected()
    {
        var options = new LoopbackNetworkOptions { Jitter = TimeSpan.FromDays(30) };

        Assert.Throws<ArgumentOutOfRangeException>(() => new LoopbackNetwork(options));
    }

    [Fact]
    public void SubMillisecondJitter_IsValidAndBehavesAsZero()
    {
        var options = new LoopbackNetworkOptions { Jitter = TimeSpan.FromTicks(TimeSpan.TicksPerMillisecond - 1) };

        var network = new LoopbackNetwork(options);

        Assert.Equal(TimeSpan.Zero, network.Now);
    }

    [Fact]
    public void NegativeReorderDelay_IsRejected()
    {
        var options = new LoopbackNetworkOptions { ReorderDelay = TimeSpan.FromMilliseconds(-1) };

        Assert.Throws<ArgumentOutOfRangeException>(() => new LoopbackNetwork(options));
    }

    [Fact]
    public void ReorderProbabilityWithoutADelay_IsRejected()
    {
        var options = new LoopbackNetworkOptions
        {
            ReorderPermille = 1,
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => new LoopbackNetwork(options));
    }

    [Theory]
    [InlineData(1001)]
    [InlineData(-1)]
    public void LossPermilleOutsideTheValidRange_IsRejected(int permille)
    {
        var options = new LoopbackNetworkOptions { LossPermille = permille };

        Assert.Throws<ArgumentOutOfRangeException>(() => new LoopbackNetwork(options));
    }

    [Theory]
    [InlineData(1001)]
    [InlineData(-1)]
    public void DuplicationPermilleOutsideTheValidRange_IsRejected(int permille)
    {
        var options = new LoopbackNetworkOptions { DuplicationPermille = permille };

        Assert.Throws<ArgumentOutOfRangeException>(() => new LoopbackNetwork(options));
    }

    [Theory]
    [InlineData(1001)]
    [InlineData(-1)]
    public void ReorderPermilleOutsideTheValidRange_IsRejected(int permille)
    {
        var options = new LoopbackNetworkOptions
        {
            ReorderPermille = permille,
            ReorderDelay = TimeSpan.FromMilliseconds(1),
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => new LoopbackNetwork(options));
    }

    [Fact]
    public void ZeroMtu_IsRejected()
    {
        var options = new LoopbackNetworkOptions { MaxTransmissionUnit = 0 };

        Assert.Throws<ArgumentOutOfRangeException>(() => new LoopbackNetwork(options));
    }

    [Fact]
    public void ZeroTransmissionAttempts_IsRejected()
    {
        var options = new LoopbackNetworkOptions { MaxTransmissionAttempts = 0 };

        Assert.Throws<ArgumentOutOfRangeException>(() => new LoopbackNetwork(options));
    }

    [Fact]
    public void ZeroChannelCapacity_IsRejected()
    {
        var options = new LoopbackNetworkOptions
        {
            Snapshots = new ChannelQueueOptions(0, BackpressurePolicy.Await),
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => new LoopbackNetwork(options));
    }

    [Fact]
    public void NegativePumpDelta_IsRejected()
    {
        var network = new LoopbackNetwork();

        Assert.Throws<ArgumentOutOfRangeException>(() => network.Pump(TimeSpan.FromTicks(-1)));
    }
}
