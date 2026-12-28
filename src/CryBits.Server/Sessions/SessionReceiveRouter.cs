using System.Buffers;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Sessions;

/// <summary>
/// The transport receive policy for an already-accepted session.
/// </summary>
/// <remarks>
/// <para>
/// This is the callback body, kept separate so a test can assert its contract directly: it only copies
/// the payload into the bounded inbox and returns. It never drains, awaits a database, or touches party
/// or character services. A full inbox requests a non-blocking abort on the actor instead of draining
/// inline on the transport thread.
/// </para>
/// </remarks>
public sealed class SessionReceiveRouter
{
    private readonly ILogger _logger;

    /// <summary>Creates the router.</summary>
    /// <param name="logger">The logger.</param>
    /// <exception cref="ArgumentNullException"><paramref name="logger"/> is <see langword="null"/>.</exception>
    public SessionReceiveRouter(ILogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>Handles one receive result without blocking on session work.</summary>
    /// <param name="actor">The session that received the result.</param>
    /// <param name="received">The transport result.</param>
    /// <exception cref="ArgumentNullException"><paramref name="actor"/> is <see langword="null"/>.</exception>
    public void OnReceived(SessionActor actor, in TransportReceiveResult received)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!received.Success)
        {
            EnqueueOrAbort(
                actor,
                new SessionMessage.TransportClosed(SessionCloseReason.TransportClosed),
                SessionCloseReason.TransportClosed
            );
            return;
        }

        if (received.Channel == ChannelKind.Control && TryReadSnapshotAck(received.Payload, out var acknowledged))
        {
            // Not a command: it costs no command budget and never reaches the simulation.
            EnqueueOrAbort(actor, acknowledged, SessionCloseReason.InternalError);
            return;
        }

        EnqueueOrAbort(
            actor,
            SessionMessage.CommandPayload.CopyOf(received.Channel, received.Payload),
            SessionCloseReason.InternalError
        );
    }

    private static bool TryReadSnapshotAck(
        ReadOnlyMemory<byte> payload,
        out SessionMessage.SnapshotAcknowledged acknowledged
    )
    {
        acknowledged = null!;

        var frame = FrameCodec.Read(new ReadOnlySequence<byte>(payload));
        if (
            !frame.Success
            || frame.Header.MessageId != MessageIds.SnapshotAck
            || !MessageRegistry.TryRead(MessageIds.SnapshotAck, frame.Payload.ToArray(), out var decoded)
            || decoded is not SnapshotAck ack
        )
        {
            return false;
        }

        acknowledged = new SessionMessage.SnapshotAcknowledged(ack.SnapshotSequence, 0, new ZoneId(ack.ZoneId));
        return true;
    }

    private void EnqueueOrAbort(SessionActor actor, SessionMessage message, SessionCloseReason overloadReason)
    {
        if (actor.TryEnqueue(message))
        {
            return;
        }

        if (overloadReason == SessionCloseReason.TransportClosed)
        {
            actor.RequestAbort(overloadReason);
            return;
        }

        // The inbox of a session that is leaving refuses everything, which is not overload.
        if (actor.IsLeaving)
        {
            return;
        }

        _logger.LogWarning(
            "Session {SessionId} exceeded its inbox capacity and is being closed as overload.",
            actor.Id
        );
        actor.RequestAbort(overloadReason);
    }
}
