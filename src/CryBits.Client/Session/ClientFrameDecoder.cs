using CryBits.Client.Connection;
using CryBits.Networking.Messages;

namespace CryBits.Client.Session;

/// <summary>Decodes received messages and counts the ones that could not be read or kept.</summary>
public sealed class ClientFrameDecoder
{
    private long _failures;

    /// <summary>The number of frames that failed to decode or were dropped.</summary>
    public long Failures => Interlocked.Read(ref _failures);

    // The receive loop and the client loop both report failures.
    internal void Fail() => Interlocked.Increment(ref _failures);

    internal bool TryRead<T>(ClientInboundFrame frame, out T message)
        where T : struct
    {
        if (MessageRegistry.TryRead(frame.MessageId, frame.Payload.Span, out object? decoded)
            && decoded is T typed)
        {
            message = typed;
            return true;
        }

        Fail();
        message = default;
        return false;
    }
}
