using System.Diagnostics.CodeAnalysis;
using CryBits.Networking.Abstractions;

namespace CryBits.Server.Sessions;

/// <summary>
/// Creates the actor for one accepted transport session.
/// </summary>
/// <remarks>
/// The factory is the composition seam between the transport and the actor graph. It binds the channel's
/// outbound adapter and the drain/entry seams exactly once per session.
/// </remarks>
public interface ISessionActorFactory
{
    /// <summary>Creates an actor for a transport channel.</summary>
    /// <param name="channel">The accepted transport session.</param>
    /// <returns>The actor in <see cref="SessionState.Connecting"/>.</returns>
    SessionActor Create(ISessionChannel channel);
}

/// <summary>
/// Owns the accepted sessions and their receive/process loops.
/// </summary>
/// <remarks>
/// <para>
/// The manager is the only component that accepts transport sessions. A receive callback enqueues an
/// immutable message; it never decodes into world state, never touches the database, and never mutates
/// the content catalog.
/// </para>
/// <para>
/// Shutdown is staged so the host can assert the order: stop accepting, stop ingress (which drains each
/// session), then let the runtime drain snapshots, stop zones, and close the transport.
/// </para>
/// </remarks>
public interface ISessionManager
{
    /// <summary>The number of accepted sessions that are not closed.</summary>
    int Count { get; }

    /// <summary>A snapshot of the accepted sessions.</summary>
    IReadOnlyCollection<SessionActor> Sessions { get; }

    /// <summary>Returns whether the accept loop ended because of a fault.</summary>
    /// <remarks>
    /// A faulted accept loop must read as unhealthy: the server is still running but can no longer admit
    /// a peer.
    /// </remarks>
    bool HasFaulted { get; }

    /// <summary>The number of sessions whose process loop faulted since startup.</summary>
    /// <remarks>
    /// A per-session fault is not a host failure: the session is aborted and drained. The count surfaces
    /// the condition for health and diagnostics instead of hiding it in a log line.
    /// </remarks>
    int FaultedSessions { get; }

    /// <summary>Looks up a live session.</summary>
    /// <param name="id">The session identity.</param>
    /// <param name="actor">The session when it is still accepted.</param>
    /// <returns><see langword="true"/> when the session is live.</returns>
    bool TryGet(SessionId id, out SessionActor actor);

    /// <summary>Looks up the framed outbound seam of a live session.</summary>
    /// <param name="id">The session identity.</param>
    /// <param name="frames">The session's framed seam when it is still accepted.</param>
    /// <returns><see langword="true"/> when the session is live.</returns>
    /// <remarks>W7-D/E use this to send handshake replies and replication frames.</remarks>
    bool TryGetFrames(SessionId id, [NotNullWhen(true)] out ISessionFrames? frames);

    /// <summary>Accepts sessions until the token is cancelled.</summary>
    /// <param name="listener">The transport listener.</param>
    /// <param name="cancellationToken">Stops the accept loop.</param>
    /// <returns>A task that completes when the accept loop exits.</returns>
    Task RunAsync(ITransportListener listener, CancellationToken cancellationToken);

    /// <summary>Polls every session's lifecycle deadline against the server clock.</summary>
    /// <param name="cancellationToken">Cancels the poll.</param>
    /// <returns>A task that completes when every session was polled.</returns>
    ValueTask PollTimeoutsAsync(CancellationToken cancellationToken = default);

    /// <summary>Stops accepting new sessions.</summary>
    /// <returns>A task that completes when the accept loop has stopped.</returns>
    ValueTask StopAcceptingAsync();

    /// <summary>Stops ingress and drains every accepted session.</summary>
    /// <param name="timeout">The drain deadline.</param>
    /// <param name="cancellationToken">Cancels the drain.</param>
    /// <returns>A task that completes when every session is closed or the deadline passes.</returns>
    Task StopIngressAsync(TimeSpan timeout, CancellationToken cancellationToken = default);
}
