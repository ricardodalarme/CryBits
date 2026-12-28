using CryBits.Networking.Messages;

namespace CryBits.Networking.Framing;

/// <summary>
/// One monotonic sequence counter per channel, as required by the frame header.
/// </summary>
/// <remarks>
/// The counter starts at zero. Wrapping is an error in protocol v1, so the last
/// value that can be handed out is <see cref="uint.MaxValue"/> minus one; a lane
/// that has reached <see cref="uint.MaxValue"/> throws instead of wrapping.
/// Instances are not thread-safe; a channel owns exactly one instance.
/// </remarks>
public sealed class FrameSequence
{
    private const int LaneCount = 4;

    private readonly uint[] _lanes = new uint[LaneCount];

    /// <summary>Initializes every channel lane at zero.</summary>
    public FrameSequence() { }

    /// <summary>Initializes every channel lane at an explicit starting value.</summary>
    /// <param name="initialSequence">Sequence number the next frame on each channel uses.</param>
    public FrameSequence(uint initialSequence)
    {
        Array.Fill(_lanes, initialSequence);
    }

    /// <summary>Returns the sequence number for the next frame on <paramref name="channel"/>.</summary>
    /// <param name="channel">Channel whose lane advances.</param>
    /// <returns>
    /// The sequence number the caller must write into the frame header. The last
    /// value ever returned is <see cref="uint.MaxValue"/> minus one.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="channel"/> is not a declared channel.</exception>
    /// <exception cref="InvalidOperationException">The lane is exhausted and would wrap.</exception>
    public uint Next(MessageChannel channel)
    {
        var lane = GetLane(channel);
        var current = _lanes[lane];
        if (current == uint.MaxValue)
        {
            throw new InvalidOperationException(
                "Frame sequence for channel " + channel + " is exhausted; wrapping is not allowed in protocol v1."
            );
        }

        _lanes[lane] = current + 1;
        return current;
    }

    /// <summary>Returns the sequence number the next call to <see cref="Next"/> would produce.</summary>
    /// <param name="channel">Channel whose lane is inspected.</param>
    /// <returns>
    /// The next sequence number for <paramref name="channel"/>. Once a lane has
    /// reached <see cref="uint.MaxValue"/> it stays there and the following
    /// <see cref="Next"/> throws instead of wrapping.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="channel"/> is not a declared channel.</exception>
    public uint Peek(MessageChannel channel)
    {
        return _lanes[GetLane(channel)];
    }

    /// <summary>Resets every channel lane to zero. For tests and reconnects only.</summary>
    public void Reset()
    {
        Array.Clear(_lanes);
    }

    private static int GetLane(MessageChannel channel)
    {
        var lane = (int)channel;
        if (lane is < 0 or >= LaneCount)
        {
            throw new ArgumentOutOfRangeException(nameof(channel), channel, "Unknown message channel.");
        }

        return lane;
    }
}
