using System.Buffers;
using CryBits.Net.Abstractions;
using CryBits.Protocol.Errors;
using CryBits.Server.Characters;
using CryBits.Server.Options;
using CryBits.Server.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WireProtocolError = CryBits.Protocol.Messages.ProtocolError;

namespace CryBits.Server.Sessions;

/// <summary>
/// The outcome of one actor processing step.
/// </summary>
public enum SessionProcessResult
{
    /// <summary>One message was processed and the session is still open.</summary>
    Processed = 0,

    /// <summary>The inbox was empty.</summary>
    Empty = 1,

    /// <summary>The session is terminal.</summary>
    Closed = 2,
}

/// <summary>
/// One session actor: its state machine, bounded inbox, observer state, and drain sequence.
/// </summary>
/// <remarks>
/// <para>
/// The actor is the only writer of its state. Transport callbacks enqueue immutable messages; they never
/// mutate the world, the database, or the content catalog. The actor processes messages one at a time,
/// and every await after the state transition is off the simulation tick.
/// </para>
/// <para>
/// A peer protocol error is terminal and is never answered. A local violation sends exactly one
/// <c>ProtocolError</c> and closes once. <see cref="Disconnected"/> fires exactly once for every session,
/// including an explicit client disconnect and a drain triggered by shutdown.
/// </para>
/// <para>
/// Timeouts read <see cref="IServerClock"/> only. There is no wall clock in the state machine, so a test
/// advances time and observes the same transition the server makes.
/// </para>
/// </remarks>
public sealed class SessionActor : IAsyncDisposable
{
    private readonly IServerClock _clock;
    private readonly ISessionTransport _transport;
    private readonly ISessionDrainSteps _drainSteps;
    private readonly IWorldEntryGate _entryGate;
    private readonly ILogger<SessionActor> _logger;
    private readonly SessionInbox _inbox;
    private readonly SessionStateMachine _machine;
    private readonly SemaphoreSlim _processGate = new(1, 1);
    private readonly object _drainSync = new();
    private readonly ObserverState _observer = new();

    private Task? _drainTask;
    private int _disconnected;
    private int _transportClosed;
    private int _protocolErrorSent;
    private Guid _accountId;
    private Guid _characterId;
    private CharacterSnapshot? _character;
    private SessionCloseReason _closeReason = SessionCloseReason.None;

    /// <summary>Creates a session actor.</summary>
    /// <param name="id">The transport session identity.</param>
    /// <param name="clock">The monotonic server clock.</param>
    /// <param name="transport">The outbound transport seam.</param>
    /// <param name="drainSteps">The ordered drain sequence.</param>
    /// <param name="entryGate">The content and baseline entry gate.</param>
    /// <param name="timeouts">The lifecycle timeouts.</param>
    /// <param name="inboxCapacity">The bounded inbox capacity.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="inboxCapacity"/> is not positive.</exception>
    public SessionActor(
        SessionId id,
        IServerClock clock,
        ISessionTransport transport,
        ISessionDrainSteps drainSteps,
        IWorldEntryGate entryGate,
        SessionTimeoutOptions timeouts,
        int inboxCapacity,
        ILogger<SessionActor>? logger = null)
    {
        if (id.IsEmpty)
        {
            throw new ArgumentException("A session identity must not be empty.", nameof(id));
        }

        Id = id;
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _drainSteps = drainSteps ?? throw new ArgumentNullException(nameof(drainSteps));
        _entryGate = entryGate ?? throw new ArgumentNullException(nameof(entryGate));
        _logger = logger ?? NullLogger<SessionActor>.Instance;
        _inbox = new SessionInbox(inboxCapacity);
        _machine = new SessionStateMachine(timeouts ?? throw new ArgumentNullException(nameof(timeouts)));
    }

    /// <summary>The session identity.</summary>
    public SessionId Id { get; }

    /// <summary>The current lifecycle state.</summary>
    public SessionState State => _machine.State;

    /// <summary>The observer state, including aliases and acknowledged sequences.</summary>
    public ObserverState Observer => _observer;

    /// <summary>The authenticated account, or <see cref="Guid.Empty"/> before login.</summary>
    public Guid AccountId => _accountId;

    /// <summary>The selected character, or <see cref="Guid.Empty"/> before selection.</summary>
    public Guid CharacterId => _characterId;

    /// <summary>The loaded character snapshot, or <see langword="null"/> before load.</summary>
    public CharacterSnapshot? Character => _character;

    /// <summary>The reason the session closed, or <see cref="SessionCloseReason.None"/>.</summary>
    public SessionCloseReason CloseReason => _closeReason;

    /// <summary>Returns whether <see cref="Disconnected"/> has fired.</summary>
    public bool HasDisconnected => Volatile.Read(ref _disconnected) != 0;

    /// <summary>The number of messages waiting in the bounded inbox.</summary>
    public int InboxCount => _inbox.Count;

    /// <summary>Fires exactly once when the session is finished, drain included.</summary>
    public event Action<SessionActor, SessionCloseReason>? Disconnected;

    /// <summary>Attempts to enqueue one immutable message without blocking.</summary>
    /// <param name="message">The message.</param>
    /// <returns><see langword="false"/> when the session is closed or the inbox is full.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is <see langword="null"/>.</exception>
    public bool TryEnqueue(SessionMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return State != SessionState.Closed && _inbox.TryEnqueue(message);
    }

    /// <summary>Attaches the loaded character to the session.</summary>
    /// <param name="spawn">The validated spawn request.</param>
    /// <returns><see langword="false"/> when a character is already attached.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="spawn"/> is <see langword="null"/>.</exception>
    public bool AttachCharacter(CharacterSpawnRequest spawn)
    {
        ArgumentNullException.ThrowIfNull(spawn);

        if (_character is not null)
        {
            return false;
        }

        _characterId = spawn.CharacterId;
        _character = CharacterStateMapper.ToSnapshot(spawn);
        _observer.EnterZone(spawn.State.Zone);
        return true;
    }

    /// <summary>Processes at most one queued message.</summary>
    /// <param name="cancellationToken">Cancels the wait for a message.</param>
    /// <returns>What the processing step did.</returns>
    public async ValueTask<SessionProcessResult> ProcessNextAsync(CancellationToken cancellationToken = default)
    {
        await _processGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var message = await _inbox.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (message is null)
            {
                return SessionProcessResult.Empty;
            }

            await ProcessAsync(message, cancellationToken).ConfigureAwait(false);
            return State == SessionState.Closed
                ? SessionProcessResult.Closed
                : SessionProcessResult.Processed;
        }
        finally
        {
            _processGate.Release();
        }
    }

    /// <summary>Processes every message already queued.</summary>
    /// <param name="cancellationToken">Cancels the processing.</param>
    /// <returns>The number of messages processed.</returns>
    public async ValueTask<int> ProcessAllAsync(CancellationToken cancellationToken = default)
    {
        var processed = 0;
        while (_inbox.TryDequeue(out var message) && message is not null)
        {
            await _processGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await ProcessAsync(message, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _processGate.Release();
            }

            processed++;
        }

        return processed;
    }

    /// <summary>Closes the session if its current deadline has expired.</summary>
    /// <param name="cancellationToken">Cancels the drain.</param>
    /// <returns>A task that completes when the timeout is handled.</returns>
    public async ValueTask PollTimeoutAsync(CancellationToken cancellationToken = default)
    {
        if (State == SessionState.Closed || !_machine.IsExpired(_clock.NowMilliseconds))
        {
            return;
        }

        if (State == SessionState.Draining)
        {
            _machine.Apply(SessionTrigger.Close, _clock.NowMilliseconds);
            await FinishCloseAsync(SessionCloseReason.Timeout, cancellationToken).ConfigureAwait(false);
            return;
        }

        await DrainAsync(SessionCloseReason.Timeout, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Starts a graceful drain, or joins the drain already in progress.</summary>
    /// <param name="reason">Why the session is draining.</param>
    /// <param name="cancellationToken">Cancels the drain steps.</param>
    /// <returns>A task that completes when the session is closed.</returns>
    public ValueTask DrainAsync(SessionCloseReason reason, CancellationToken cancellationToken = default)
    {
        lock (_drainSync)
        {
            _drainTask ??= DrainCoreAsync(reason, cancellationToken);
            return new ValueTask(_drainTask);
        }
    }

    /// <summary>Waits for the drain to finish.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>A task that completes when the session is closed.</returns>
    public async ValueTask WaitForDrainAsync(CancellationToken cancellationToken = default)
    {
        Task? drain;
        lock (_drainSync)
        {
            drain = _drainTask;
        }

        if (drain is not null)
        {
            await drain.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Disposes the actor and closes a session that was never drained.</summary>
    /// <returns>A task that completes when the actor is released.</returns>
    public async ValueTask DisposeAsync()
    {
        _inbox.Complete();

        if (State != SessionState.Closed)
        {
            await DrainAsync(SessionCloseReason.InternalError, CancellationToken.None).ConfigureAwait(false);
        }

        _processGate.Dispose();
    }

    private async ValueTask ProcessAsync(SessionMessage message, CancellationToken cancellationToken)
    {
        switch (message)
        {
            case SessionMessage.TransportAccepted:
                await ApplyAsync(SessionTrigger.TransportAccepted, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.ClientHelloReceived:
                if (State == SessionState.Connecting)
                {
                    await ApplyAsync(SessionTrigger.TransportAccepted, cancellationToken).ConfigureAwait(false);
                }

                break;

            case SessionMessage.AuthenticationStarted:
                await ApplyAsync(SessionTrigger.AuthenticationStarted, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.AuthenticationSucceeded succeeded:
                _accountId = succeeded.AccountId;
                await ApplyAsync(SessionTrigger.AuthenticationSucceeded, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.AuthenticationFailed:
                var refusal = _machine.Apply(SessionTrigger.AuthenticationFailed, _clock.NowMilliseconds);
                if (!refusal.Success)
                {
                    await CloseLocalAsync(
                            SessionCloseReason.ProtocolViolation,
                            sendProtocolError: true,
                            refusal.ErrorCode,
                            refusal.Detail,
                            cancellationToken)
                        .ConfigureAwait(false);
                    break;
                }

                await FinishCloseAsync(SessionCloseReason.AuthenticationRejected, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case SessionMessage.CharacterSelectionStarted:
                await ApplyAsync(SessionTrigger.CharacterSelectionStarted, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.CharacterSelected selected:
                _characterId = selected.CharacterId;
                await ApplyAsync(SessionTrigger.CharacterSelected, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.ContentLoaded:
                await ApplyAsync(SessionTrigger.ContentLoadCompleted, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.ZoneReadyReceived ready:
                await HandleZoneReadyAsync(ready.Ready.ZoneId, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.ZoneEntered:
                await ApplyAsync(SessionTrigger.ZoneEntered, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.CommandPayload:
                await HandleCommandAsync(cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.PeerProtocolError peer:
                HandlePeerProtocolError(peer.Error);
                await DrainAsync(SessionCloseReason.PeerProtocolError, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.Disconnect disconnect:
                await DrainAsync(disconnect.Reason, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.TransportClosed:
                await DrainAsync(SessionCloseReason.TransportClosed, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.BeginDrain drain:
                await DrainAsync(drain.Reason, cancellationToken).ConfigureAwait(false);
                break;

            default:
                await CloseLocalAsync(
                        SessionCloseReason.ProtocolViolation,
                        sendProtocolError: true,
                        ProtocolErrorCode.InvalidState,
                        "The session received an unhandled message type.",
                        cancellationToken)
                    .ConfigureAwait(false);
                break;
        }
    }

    private async ValueTask HandleZoneReadyAsync(Guid zone, CancellationToken cancellationToken)
    {
        if (State != SessionState.EnteringZone)
        {
            await ApplyAsync(SessionTrigger.ZoneEntered, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (zone == Guid.Empty || !_entryGate.CanEnter(new CryBits.Core.Ids.ZoneId(zone)))
        {
            _logger.LogWarning(
                "Session {SessionId} attempted to enter zone {ZoneId} before content or a baseline was ready.",
                Id,
                zone);

            await CloseLocalAsync(
                    SessionCloseReason.NotReady,
                    sendProtocolError: false,
                    ProtocolErrorCode.Internal,
                    "",
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        _observer.EnterZone(new CryBits.Core.Ids.ZoneId(zone));
        await ApplyAsync(SessionTrigger.ZoneEntered, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask HandleCommandAsync(CancellationToken cancellationToken)
    {
        if (State == SessionState.Active)
        {
            // Ingress is a local queue, not a world mutation. The ingress package applies the command
            // at the tick boundary; this actor only records that a command arrived.
            return;
        }

        _logger.LogWarning(
            "Session {SessionId} sent a command in state {State}; closing as a local invariant failure.",
            Id,
            State);

        await CloseLocalAsync(
                SessionCloseReason.NotReady,
                sendProtocolError: false,
                ProtocolErrorCode.InvalidState,
                "",
                cancellationToken)
            .ConfigureAwait(false);
    }

    private void HandlePeerProtocolError(WireProtocolError message)
    {
        var rejection = ProtocolRejection.FromMessage(message);
        _logger.LogWarning(
            "Session {SessionId} was closed by a peer protocol error with code {Code}.",
            Id,
            (ushort)rejection.Code);
    }

    private async ValueTask ApplyAsync(SessionTrigger trigger, CancellationToken cancellationToken)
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

    private async ValueTask CloseLocalAsync(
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

        try
        {
            var writer = new ArrayBufferWriter<byte>(64);
            new WireProtocolError((ushort)code, detail).WriteTo(writer);
            await _transport
                .SendAsync(writer.WrittenMemory, ChannelKind.Control, DeliveryMode.ReliableOrdered, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TransportException exception)
        {
            _logger.LogDebug(
                "Sending the protocol error for session {SessionId} failed with {ErrorCode}.",
                Id,
                (int)exception.TransportErrorValue.Code);
        }
    }

    private async Task DrainCoreAsync(SessionCloseReason reason, CancellationToken cancellationToken)
    {
        if (State == SessionState.Closed)
        {
            await FinishCloseAsync(reason, cancellationToken).ConfigureAwait(false);
            return;
        }

        _inbox.Complete();
        _machine.Apply(SessionTrigger.BeginDrain, _clock.NowMilliseconds);

        var context = new SessionDrainContext(Id, reason, _accountId, _character, _observer);

        await RunDrainStepAsync(
                "stop commands",
                () => _drainSteps.StopCommandsAsync(context, cancellationToken))
            .ConfigureAwait(false);
        await RunDrainStepAsync(
                "flush character",
                () => _drainSteps.FlushCharacterSnapshotAsync(context, cancellationToken))
            .ConfigureAwait(false);
        await RunDrainStepAsync(
                "release aliases",
                () => _drainSteps.ReleaseAliasesAsync(context, cancellationToken))
            .ConfigureAwait(false);
        await RunDrainStepAsync(
                "leave party",
                () => _drainSteps.LeavePartyAsync(context, cancellationToken))
            .ConfigureAwait(false);
        await RunDrainStepAsync(
                "cancel trade",
                () => _drainSteps.CancelTradeAsync(context, cancellationToken))
            .ConfigureAwait(false);

        _observer.Release();
        _machine.Apply(SessionTrigger.DrainCompleted, _clock.NowMilliseconds);
        await FinishCloseAsync(reason, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask RunDrainStepAsync(string name, Func<ValueTask> step)
    {
        try
        {
            await step().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(
                exception,
                "Drain step {DrainStep} failed for session {SessionId}.",
                name,
                Id);
        }
    }

    private async ValueTask FinishCloseAsync(SessionCloseReason reason, CancellationToken cancellationToken)
    {
        _inbox.Complete();

        if (Interlocked.Exchange(ref _transportClosed, 1) == 0)
        {
            try
            {
                await _transport.CloseAsync(reason, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _logger.LogDebug(
                    exception,
                    "Closing the transport for session {SessionId} failed.",
                    Id);
            }
        }

        if (Interlocked.Exchange(ref _disconnected, 1) == 0)
        {
            _closeReason = reason;
            Disconnected?.Invoke(this, reason);
        }
    }
}
