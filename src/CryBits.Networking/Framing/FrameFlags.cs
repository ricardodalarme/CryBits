namespace CryBits.Networking.Framing;

/// <summary>Transport-independent flags carried by a frame header.</summary>
/// <remarks>
/// The flags are a routing and integrity hint for the transport; the payload
/// codec never interprets them.
/// </remarks>
[Flags]
public enum FrameFlags : byte
{
    /// <summary>No flag is set.</summary>
    None = 0,

    /// <summary>The payload is compressed with the session's negotiated algorithm.</summary>
    Compressed = 1,

    /// <summary>The payload is one fragment of a larger message.</summary>
    Fragmented = 2,

    /// <summary>The sender expects a response for this message.</summary>
    ResponseRequired = 4,

    /// <summary>The payload is a snapshot keyframe and can be applied without a baseline.</summary>
    Keyframe = 8,
}
