namespace CryBits.Protocol.Framing;

/// <summary>Classifies why a frame could not be decoded.</summary>
public enum FrameErrorCode : byte
{
    /// <summary>No failure occurred.</summary>
    None = 0,

    /// <summary>The input is shorter than a complete header.</summary>
    TruncatedHeader = 1,

    /// <summary>The header declares more payload bytes than the input contains.</summary>
    TruncatedPayload = 2,

    /// <summary>The declared payload exceeds the limit of its channel.</summary>
    OversizePayload = 3,

    /// <summary>The CRC32C in the header does not match the payload.</summary>
    CrcMismatch = 4,

    /// <summary>The channel byte is not a declared <see cref="CryBits.Protocol.Messages.MessageChannel"/>.</summary>
    UnknownChannel = 5,

    /// <summary>The message id is not declared by the protocol schema.</summary>
    UnknownMessage = 6,

    /// <summary>The flags byte sets a bit this protocol version does not define.</summary>
    UnknownFlags = 7,

    /// <summary>The input contains bytes after the declared frame.</summary>
    TrailingBytes = 8,
}
