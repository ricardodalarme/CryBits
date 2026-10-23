using ProtocolErrorMessage = CryBits.Protocol.Messages.ProtocolError;

namespace CryBits.Protocol.Errors;

/// <summary>
/// Stable protocol rejection codes. The numeric values are part of the wire
/// contract: they are written into the generated <c>ProtocolError</c> message and
/// must never be renumbered.
/// </summary>
public enum ProtocolErrorCode : ushort
{
    /// <summary>No failure. Never sent on the wire.</summary>
    None = 0,

    /// <summary>The frame header, payload bounds, or checksum was invalid.</summary>
    BadFrame = 1,

    /// <summary>The message id is not declared by the protocol schema.</summary>
    UnknownMessage = 2,

    /// <summary>The protocol major version or a required capability is missing.</summary>
    VersionMismatch = 3,

    /// <summary>The peers were built from different protocol schemas.</summary>
    SchemaMismatch = 4,

    /// <summary>The supplied credentials were rejected.</summary>
    AuthFailed = 5,

    /// <summary>The selected character does not belong to the account.</summary>
    CharacterNotFound = 6,

    /// <summary>The content revision cannot satisfy the requested zone.</summary>
    ContentMismatch = 7,

    /// <summary>The peer sent a message the handshake state does not accept.</summary>
    InvalidState = 8,

    /// <summary>The peer exceeds an agreed rate limit.</summary>
    RateLimited = 9,

    /// <summary>A caller-supplied deadline expired.</summary>
    Timeout = 10,

    /// <summary>The local side failed for a reason it does not expose.</summary>
    Internal = 11,
}

/// <summary>
/// A structured protocol rejection.
/// </summary>
/// <param name="Code">Stable rejection code.</param>
/// <param name="Detail">Deterministic, non-sensitive explanation.</param>
/// <remarks>
/// <para>
/// The detail is diagnostic text that a peer may display and a server may log, so
/// it must never contain credentials, session tokens, or other secrets. The
/// handshake state machines never copy an <c>Authenticate</c> payload into an
/// error.
/// </para>
/// <para>
/// This is the typed domain form of the generated wire message
/// <see cref="CryBits.Protocol.Messages.ProtocolError"/>; use
/// <see cref="ToMessage"/> and <see cref="FromMessage"/> to cross the boundary.
/// </para>
/// </remarks>
public readonly record struct ProtocolError(ProtocolErrorCode Code, string Detail)
{
    /// <summary>The numeric value written into the wire message.</summary>
    public ushort WireCode => (ushort)Code;

    /// <summary>Builds a rejection from a framing failure.</summary>
    /// <param name="error">Framing failure to translate.</param>
    /// <returns>A rejection whose code classifies the framing failure.</returns>
    public static ProtocolError FromFrame(in Framing.FrameError error)
    {
        ProtocolErrorCode code = error.Code switch
        {
            Framing.FrameErrorCode.UnknownMessage => ProtocolErrorCode.UnknownMessage,
            Framing.FrameErrorCode.UnknownChannel => ProtocolErrorCode.BadFrame,
            _ => ProtocolErrorCode.BadFrame,
        };

        return new ProtocolError(code, error.Detail);
    }

    /// <summary>Projects this rejection onto the generated wire message.</summary>
    /// <returns>The payload to send to the peer.</returns>
    public ProtocolErrorMessage ToMessage()
    {
        return new ProtocolErrorMessage(WireCode, Detail ?? string.Empty);
    }

    /// <summary>Reads a rejection received from a peer.</summary>
    /// <param name="message">Wire payload received from the peer.</param>
    /// <returns>
    /// The typed rejection. A code this build does not know is reported as
    /// <see cref="ProtocolErrorCode.Internal"/> so the value is never lost or
    /// mistaken for a known failure.
    /// </returns>
    public static ProtocolError FromMessage(in ProtocolErrorMessage message)
    {
        ushort wire = message.Code;
        ProtocolErrorCode code = wire is >= 1 and <= (ushort)ProtocolErrorCode.Internal
            ? (ProtocolErrorCode)wire
            : ProtocolErrorCode.Internal;

        return new ProtocolError(code, message.Detail ?? string.Empty);
    }

    /// <summary>Returns the code and detail.</summary>
    /// <returns>A deterministic description of the rejection.</returns>
    public override string ToString()
    {
        return Code.ToString() + ": " + (Detail ?? string.Empty);
    }
}
