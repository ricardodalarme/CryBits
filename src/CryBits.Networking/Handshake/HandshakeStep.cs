using ProtocolRejection = CryBits.Networking.Errors.ProtocolRejection;

namespace CryBits.Networking.Handshake;

/// <summary>Result of one handshake step.</summary>
/// <param name="Action">What the caller must do next.</param>
/// <param name="Error">
/// Rejection carried by the step. It is the payload to send when
/// <paramref name="Action"/> is <see cref="HandshakeAction.Reject"/>, and the
/// peer's reason when <paramref name="Action"/> is
/// <see cref="HandshakeAction.Terminated"/>.
/// </param>
/// <remarks>
/// Consumers branch on <see cref="Action"/>, never on <see cref="Error"/>: a step
/// can carry a recorded reason while still asking for a message to be written
/// (see <see cref="CloseAfterSend"/>), and a terminal step carries the peer's
/// reason without any reply being legal.
/// </remarks>
public readonly record struct HandshakeStep(HandshakeAction Action, ProtocolRejection? Error)
{
    /// <summary>A step that was accepted and needs no outbound message.</summary>
    public static HandshakeStep Continue => default;

    /// <summary>Returns whether the step rejected the peer and closed the session.</summary>
    public bool IsRejected => Action == HandshakeAction.Reject;

    /// <summary>
    /// Returns whether the peer rejected the session and the transport must be
    /// closed without a reply.
    /// </summary>
    public bool IsTerminated => Action == HandshakeAction.Terminated;

    /// <summary>Returns whether the handshake ended and no reply may be sent.</summary>
    /// <remarks>
    /// True for both <see cref="HandshakeAction.Reject"/> and
    /// <see cref="HandshakeAction.Terminated"/>; the transport edge uses it to
    /// stop producing frames for this session.
    /// </remarks>
    public bool IsTerminal => IsRejected || IsTerminated;

    /// <summary>
    /// Returns whether the caller must write the message named by
    /// <see cref="Action"/> and then close the transport, because the machine has
    /// already closed the session without a peer-facing rejection.
    /// </summary>
    /// <remarks>
    /// This covers local decisions that still owe the peer an answer, such as a
    /// server sending <c>AuthResult</c> for rejected credentials. The caller must
    /// not wait for a reply after writing that message.
    /// </remarks>
    public bool CloseAfterSend { get; init; }

    /// <summary>Returns whether the handshake reached its active state.</summary>
    public bool IsCompleted => Action == HandshakeAction.Completed;
}
