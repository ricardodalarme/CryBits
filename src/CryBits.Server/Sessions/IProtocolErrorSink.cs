using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;

namespace CryBits.Server.Sessions;

/// <summary>
/// Delivers a protocol-level command rejection to the peer as a framed <c>ProtocolError</c>.
/// </summary>
/// <remarks>
/// <para>
/// A rejection that names no acting entity — a malformed frame, a message on the wrong channel or lane, a
/// regressed sequence, a session that is not in a state to command — cannot travel as a
/// <c>CommandRejected</c> event: that event is addressed by the actor's wire alias, and there is no actor.
/// Without this seam the client would never learn why its command vanished, and would keep retrying a
/// payload the server will never accept.
/// </para>
/// <para>
/// Two classes are deliberately silent and stay silent:
/// </para>
/// <list type="bullet">
/// <item><description>
/// <b>Rate limiting.</b> The client is already over its budget, so answering every over-budget frame would
/// multiply the traffic the budget exists to bound. The drop is counted by ingress metrics instead.
/// </description></item>
/// <item><description>
/// <b>Gameplay rejections with a live actor.</b> Those carry the actor's alias and travel as a typed
/// <c>CommandRejected</c> event, which the client can correlate with the sequence it sent.
/// </description></item>
/// </list>
/// <para>
/// The detail is a fixed, non-sensitive sentence derived from the stable reason code. A peer detail is never
/// echoed, and the sink only frames; it never closes the session.
/// </para>
/// </remarks>
public interface IProtocolErrorSink
{
    /// <summary>Sends one framed protocol error to a session.</summary>
    /// <param name="session">The session that sent the rejected frame.</param>
    /// <param name="code">The stable protocol rejection code.</param>
    /// <param name="detail">A deterministic, non-sensitive explanation.</param>
    void Reject(SessionId session, ProtocolErrorCode code, string detail);
}

/// <summary>
/// The explicit "this host does not answer protocol-level rejections" sink.
/// </summary>
/// <remarks>
/// A host without a framed outbound seam (a unit test, a diagnostic harness) binds this sink. Ingress still
/// counts and logs every rejection, so nothing is lost silently at the metric level; the client simply gets
/// no answer.
/// </remarks>
public sealed class DiscardingProtocolErrorSink : IProtocolErrorSink
{
    /// <summary>The shared instance.</summary>
    public static DiscardingProtocolErrorSink Instance { get; } = new();

    /// <inheritdoc />
    public void Reject(SessionId session, ProtocolErrorCode code, string detail)
    {
    }
}
