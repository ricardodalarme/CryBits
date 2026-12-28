using CryBits.Networking.Abstractions;
using CryBits.Server.Sessions.Commands;

namespace CryBits.Server.Sessions;

/// <summary>
/// Receives the keyframe requests a client sent on the control channel.
/// </summary>
/// <remarks>
/// <para>
/// A keyframe request is not a gameplay command: it names a zone and asks for a full snapshot of it. It is
/// therefore routed here instead of into <see cref="ICommandMessageDecoder"/>, and the replication host
/// answers it at the next snapshot point of the observer's <b>current</b> zone.
/// </para>
/// <para>
/// The sink only records the request. It must not build or send a snapshot: ingress runs at the start of
/// the tick, before any zone has committed a frame, so an encoder there would read a world that is still
/// being simulated (or a tick that is still open).
/// </para>
/// <para>
/// A request can name a zone the session already left — a queued control frame can outlive a zone change by
/// one tick. That stale request is dropped by the host, never turned into a session-fatal protocol error:
/// the client's zone change already forced a keyframe, so it loses nothing.
/// </para>
/// </remarks>
public interface IKeyframeRequestSink
{
    /// <summary>Records one keyframe request for the session.</summary>
    /// <param name="session">The requesting session.</param>
    /// <param name="payload">
    /// A private copy of the generated <c>KeyframeRequest</c> payload (wire id <c>9</c>), without the frame
    /// header.
    /// </param>
    void Request(SessionId session, ReadOnlyMemory<byte> payload);
}

/// <summary>
/// The explicit "this host does not serve keyframe requests" sink.
/// </summary>
/// <remarks>
/// Discarding is deliberate: a host without replication has no snapshot to resend, and silently accepting
/// the request would let a client wait forever for an answer that cannot come. The ingress metrics still
/// count the request.
/// </remarks>
public sealed class DiscardingKeyframeRequestSink : IKeyframeRequestSink
{
    /// <summary>The shared instance.</summary>
    public static DiscardingKeyframeRequestSink Instance { get; } = new();

    /// <inheritdoc />
    public void Request(SessionId session, ReadOnlyMemory<byte> payload) { }
}
