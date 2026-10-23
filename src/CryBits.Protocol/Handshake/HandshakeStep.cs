using ProtocolError = CryBits.Protocol.Errors.ProtocolError;

namespace CryBits.Protocol.Handshake;

/// <summary>Result of one handshake step.</summary>
/// <param name="Action">What the caller must do next.</param>
/// <param name="Error">Rejection to send when <paramref name="Action"/> is <see cref="HandshakeAction.Reject"/>.</param>
public readonly record struct HandshakeStep(HandshakeAction Action, ProtocolError? Error)
{
    /// <summary>A step that was accepted and needs no outbound message.</summary>
    public static HandshakeStep Continue => default;

    /// <summary>Returns whether the step rejected the peer and closed the session.</summary>
    public bool IsRejected => Action == HandshakeAction.Reject;

    /// <summary>Returns whether the handshake reached its active state.</summary>
    public bool IsCompleted => Action == HandshakeAction.Completed;
}
