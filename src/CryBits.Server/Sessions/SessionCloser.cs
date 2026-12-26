using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Server.Admin;
using CryBits.Server.Characters;
using CryBits.Server.Ingress;
using CryBits.Server.Observability;
using CryBits.Server.Options;
using CryBits.Server.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Buffers;

namespace CryBits.Server.Sessions;

/// <summary>
/// Moves one session through its state machine and closes it exactly once: one close reason, at most one
/// protocol error, one transport close and one disconnect notification.
/// </summary>
internal sealed class SessionCloser
{
    private readonly IServerClock _clock;
    private readonly ISessionFrames _frames;
    private readonly ILogger<SessionActor> _logger;
    private readonly ServerMetrics? _metrics;
    private readonly ISessionHandshake? _handshake;
    private readonly SessionInbox _inbox;
    private readonly SessionStateMachine _machine;
    private readonly Action<SessionCloseReason> _disconnect;
    private int _disconnected;
    private int _transportClosed;
    private int _protocolErrorSent;
    private int _pendingDrain;
    private int _closeReason;

    public SessionCloser(
        SessionId id,
        IServerClock clock,
        ISessionFrames frames,
        ILogger<SessionActor> logger,
        ServerMetrics? metrics,
        ISessionHandshake? handshake,
        SessionInbox inbox,
        SessionStateMachine machine,
        Action<SessionCloseReason> disconnect)
    {
        Id = id;
        _clock = clock;
        _frames = frames;
        _logger = logger;
        _metrics = metrics;
        _handshake = handshake;
        _inbox = inbox;
        _machine = machine;
        _disconnect = disconnect;
    }

    private SessionId Id { get; }

    private SessionState State => _machine.State;

    /// <summary>The first recorded close reason.</summary>
    public SessionCloseReason CloseReason => (SessionCloseReason)Volatile.Read(ref _closeReason);

    /// <summary>Whether the disconnect notification has fired.</summary>
    public bool HasDisconnected => Volatile.Read(ref _disconnected) != 0;

    /// <summary>Takes the drain a processing step asked for, if any.</summary>
    public SessionCloseReason TakePendingDrain() =>
        (SessionCloseReason)Interlocked.Exchange(ref _pendingDrain, (int)SessionCloseReason.None);

    internal async ValueTask ApplyAsync(SessionTrigger trigger, CancellationToken cancellationToken)
    {
        var transition = _machine.Apply(trigger, _clock.NowMilliseconds);
        if (!transition.Success)
        {
            await CloseLocalAsync(
                    SessionCloseReason.ProtocolViolation,
                    sendProtocolError: true,
                    transition.ErrorCode,
                    transition.Detail,
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (transition.Current == SessionState.Closed)
        {
            await FinishCloseAsync(SessionCloseReason.ProtocolViolation, cancellationToken).ConfigureAwait(false);
        }
    }

    internal void RequestPendingDrain(SessionCloseReason reason)
    {
        if (reason == SessionCloseReason.None)
        {
            reason = SessionCloseReason.InternalError;
        }

        Interlocked.CompareExchange(ref _pendingDrain, (int)reason, (int)SessionCloseReason.None);
    }

    internal async ValueTask CloseLocalAsync(
        SessionCloseReason reason,
        bool sendProtocolError,
        ProtocolErrorCode code,
        string detail,
        CancellationToken cancellationToken)
    {
        if (State == SessionState.Closed)
        {
            return;
        }

        if (sendProtocolError)
        {
            await SendProtocolErrorOnceAsync(code, detail, cancellationToken).ConfigureAwait(false);
        }

        RecordCloseReason(reason);
        _machine.Apply(SessionTrigger.Close, _clock.NowMilliseconds);
        await FinishCloseAsync(reason, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask SendProtocolErrorOnceAsync(
        ProtocolErrorCode code,
        string detail,
        CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _protocolErrorSent, 1) != 0)
        {
            return;
        }

        _metrics?.ProtocolError((ushort)code);

        try
        {
            await _frames.SendProtocolErrorAsync(code, detail, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogDebug(
                exception,
                "Sending the protocol error for session {SessionId} failed.",
                Id);
        }
    }

    internal void RecordCloseReason(SessionCloseReason reason) =>
        Interlocked.CompareExchange(ref _closeReason, (int)reason, (int)SessionCloseReason.None);

    internal async ValueTask FinishCloseAsync(SessionCloseReason reason, CancellationToken cancellationToken)
    {
        _inbox.Complete();

        // The first recorded reason wins, so the transport and subscribers hear the same one.
        RecordCloseReason(reason);
        reason = CloseReason;

        if (Interlocked.Exchange(ref _transportClosed, 1) == 0)
        {
            try
            {
                await _frames.CloseAsync(reason, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _logger.LogDebug(
                    exception,
                    "Closing the transport for session {SessionId} failed.",
                    Id);
            }
        }

        // The drain has queued the last save by now, so the next claim will wait for it.
        _handshake?.ReleaseClaim();

        if (Interlocked.Exchange(ref _disconnected, 1) == 0)
        {
            _disconnect(reason);
        }
    }
}
