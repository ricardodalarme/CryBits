using CryBits.Networking.Framing;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Tests.Framing;

/// <summary>Per-channel sequence accounting.</summary>
public sealed class FrameSequenceTests
{
    [Fact]
    public void Next_IsMonotonicPerChannel()
    {
        var sequence = new FrameSequence();

        Assert.Equal(0u, sequence.Next(MessageChannel.Control));
        Assert.Equal(1u, sequence.Next(MessageChannel.Control));
        Assert.Equal(2u, sequence.Next(MessageChannel.Control));

        // Other channels have independent lanes.
        Assert.Equal(0u, sequence.Next(MessageChannel.Commands));
        Assert.Equal(0u, sequence.Next(MessageChannel.Bulk));
        Assert.Equal(0u, sequence.Next(MessageChannel.Snapshots));
        Assert.Equal(3u, sequence.Peek(MessageChannel.Control));
    }

    [Fact]
    public void Peek_DoesNotAdvance()
    {
        var sequence = new FrameSequence();

        Assert.Equal(0u, sequence.Peek(MessageChannel.Bulk));
        Assert.Equal(0u, sequence.Peek(MessageChannel.Bulk));
        Assert.Equal(0u, sequence.Next(MessageChannel.Bulk));
        Assert.Equal(1u, sequence.Peek(MessageChannel.Bulk));
    }

    [Fact]
    public void Next_WrapIsAnError()
    {
        var sequence = new FrameSequence(uint.MaxValue);

        Assert.Throws<InvalidOperationException>(() => sequence.Next(MessageChannel.Control));
        Assert.Equal(uint.MaxValue, sequence.Peek(MessageChannel.Control));
    }

    [Fact]
    public void Next_LastHandOutIsMaxValueMinusOne()
    {
        var sequence = new FrameSequence(uint.MaxValue - 1);

        Assert.Equal(uint.MaxValue - 1, sequence.Next(MessageChannel.Control));
        Assert.Equal(uint.MaxValue, sequence.Peek(MessageChannel.Control));
        Assert.Throws<InvalidOperationException>(() => sequence.Next(MessageChannel.Control));
    }

    [Fact]
    public void Reset_RestartsEveryLane()
    {
        var sequence = new FrameSequence();
        sequence.Next(MessageChannel.Control);
        sequence.Next(MessageChannel.Snapshots);

        sequence.Reset();

        Assert.Equal(0u, sequence.Peek(MessageChannel.Control));
        Assert.Equal(0u, sequence.Peek(MessageChannel.Snapshots));
    }

    [Fact]
    public void Next_RejectsUnknownChannel()
    {
        var sequence = new FrameSequence();

        Assert.Throws<ArgumentOutOfRangeException>(() => sequence.Next((MessageChannel)11));
    }
}
