using System.Buffers;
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
/// The actor is the only writer of its state. Transport callbacks enqueue immutable messages through
/// <see cref="TryEnqueue"/>; they never mutate the world, the database, or the content catalog.
/// </para>
/// <para>
/// One owner gate serializes processing and draining. When a drain starts, the inbox is completed,
/// pending messages are discarded, every drain step runs exactly once, the transport closes once, and
/// <see cref="Disconnected"/> fires once. A queued command can therefore never be applied after the
/// character snapshot is flushed.
/// </para>
/// <para>
/// A peer protocol error is terminal and is never answered. A local violation sends exactly one framed
/// <c>ProtocolError</c> and closes once.
/// </para>
/// <para>
/// Timeouts read <see cref="IServerClock"/> only. There is no wall clock in the state machine, so a test
/// advances time and observes the same transition the server makes.
/// </para>
/// </remarks>
public sealed class SessionActor : IAsyncDisposable
{
    private readonly IServerClock _clock;
    private readonly ISessionFrames _frames;
    private readonly ISessionDrainSteps _drainSteps;
    private readonly ISessionCommandSink _commands;
    private readonly IWorldEntryGate _entryGate;
    private readonly ILogger<SessionActor> _logger;
    private readonly ServerMetrics? _metrics;
    private readonly ISessionTransport? _snapshots;
    private readonly ISessionHandshake? _handshake;
    private readonly ICharacterSpawnRequestSink? _spawnRequests;
    private readonly AccountSessionGate? _accountGate;
    private readonly IAdminService? _adminCommands;
    private readonly ServerIngressOptions _adminIngressOptions;
    private int _adminTokens;
    private long _adminRefillRemainder;
    private long _adminRefillStamp;
    private uint _adminLastSequence;
    private readonly SessionInbox _inbox;
    private readonly SessionStateMachine _machine;
    private readonly SemaphoreSlim _processGate = new(1, 1);
    private readonly SemaphoreSlim _readGate = new(1, 1);
    private readonly Lock _drainSync = new();
    private readonly ObserverState _observer = new();

    private Task? _drainTask;
    private CancellationTokenSource? _drainCancellation;
    private int _disconnected;
    private int _transportClosed;
    private int _protocolErrorSent;
    private int _authRefusalSent;
    private int _clientHelloReceived;
    private EntityHandle _spawnHandle = EntityHandle.None;
    private int _pendingDrain;
    private int _abortReason;
    private int _drainRan;
    private int _faulted;
    private uint _commandSequence;
    private AuthenticatedIdentity? _identity;
    private Guid _characterId;
    private CharacterSnapshot? _character;
    private EntityKey _pendingSpawnKey = EntityKey.Empty;
    private int _closeReason;

    /// <summary>Creates a session actor.</summary>
    /// <param name="id">The transport session identity.</param>
    /// <param name="clock">The monotonic server clock.</param>
    /// <param name="frames">The framed outbound seam.</param>
    /// <param name="drainSteps">The ordered drain sequence.</param>
    /// <param name="commands">The command-ingress sink.</param>
    /// <param name="entryGate">The content and baseline entry gate.</param>
    /// <param name="timeouts">The lifecycle timeouts.</param>
    /// <param name="inboxCapacity">The bounded inbox capacity.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <param name="metrics">The metrics recorder, or <see langword="null"/> when none is configured.</param>
    /// <param name="snapshots">
    /// The outbound seam of the snapshot channel, or <see langword="null"/> when the host replicates nothing.
    /// The snapshot lane is unframed (ADR-039a), so it cannot share <see cref="ISessionFrames"/>; a host that
    /// binds replication supplies the same transport adapter it framed the control lane with.
    /// </param>
    /// <param name="handshake">
    /// The per-session wire handshake pipeline, or <see langword="null"/> when the host drives the actor
    /// lifecycle directly with already-decoded facts.
    /// </param>
    /// <param name="spawnRequests">
    /// The tick-boundary character spawn sink, or <see langword="null"/> when the host cannot spawn a
    /// handshake-selected character.
    /// </param>
    /// <param name="accountGate">
    /// The gate that serializes identity publication against credential changes, or <see langword="null"/>
    /// when the actor is driven directly without a session manager.
    /// </param>
    /// <param name="remoteAddress">The normalized peer address, or <see langword="null"/> when unknown.</param>
    /// <param name="adminCommands">The administrative command service, or <see langword="null"/> when unavailable.</param>
    /// <param name="ingressOptions">
    /// The per-session ingress budget the administrative frame guard applies, or <see langword="null"/> for
    /// the same defaults <see cref="ServerIngress"/> uses.
    /// </param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="inboxCapacity"/> is not positive.</exception>
    public SessionActor(
        SessionId id,
        IServerClock clock,
        ISessionFrames frames,
        ISessionDrainSteps drainSteps,
        ISessionCommandSink commands,
        IWorldEntryGate entryGate,
        SessionTimeoutOptions timeouts,
        int inboxCapacity,
        ILogger<SessionActor>? logger = null,
        ServerMetrics? metrics = null,
        ISessionTransport? snapshots = null,
        ISessionHandshake? handshake = null,
        ICharacterSpawnRequestSink? spawnRequests = null,
        AccountSessionGate? accountGate = null,
        string? remoteAddress = null,
        IAdminService? adminCommands = null,
        ServerIngressOptions? ingressOptions = null)
    {
        if (id.IsEmpty)
        {
            throw new ArgumentException("A session identity must not be empty.", nameof(id));
        }

        Id = id;
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _frames = frames ?? throw new ArgumentNullException(nameof(frames));
        _drainSteps = drainSteps ?? throw new ArgumentNullException(nameof(drainSteps));
        _commands = commands ?? throw new ArgumentNullException(nameof(commands));
        _entryGate = entryGate ?? throw new ArgumentNullException(nameof(entryGate));
        _logger = logger ?? NullLogger<SessionActor>.Instance;
        _metrics = metrics;
        _snapshots = snapshots;
        _handshake = handshake;
        _spawnRequests = spawnRequests;
        _accountGate = accountGate;
        RemoteAddress = remoteAddress;
        _adminCommands = adminCommands;
        _adminIngressOptions = ingressOptions ?? new ServerIngressOptions();
        _adminIngressOptions.Validate();
        _adminTokens = _adminIngressOptions.BurstCapacity;
        _adminRefillStamp = clock.NowMilliseconds;
        _inbox = new SessionInbox(inboxCapacity);
        _machine = new SessionStateMachine(timeouts ?? throw new ArgumentNullException(nameof(timeouts)));
    }

    /// <summary>The session identity.</summary>
    public SessionId Id { get; }

    /// <summary>The normalized peer address, or <see langword="null"/> when the transport did not report one.</summary>
    public string? RemoteAddress { get; }

    /// <summary>The current lifecycle state.</summary>
    public SessionState State => _machine.State;

    /// <summary>The observer state, including aliases and acknowledged sequences.</summary>
    public ObserverState Observer => _observer;

    /// <summary>The authenticated account, or <see cref="Guid.Empty"/> before login.</summary>
    public Guid AccountId => Volatile.Read(ref _identity)?.AccountId ?? Guid.Empty;

    /// <summary>
    /// The account version the session authenticated against, or -1 before login.
    /// </summary>
    /// <remarks>
    /// The version is published atomically with <see cref="AccountId"/> so a credential change can tell an
    /// older session apart from one established with the new credentials.
    /// </remarks>
    public long CredentialVersion => Volatile.Read(ref _identity)?.CredentialVersion ?? -1;

    /// <summary>The selected character, or <see cref="Guid.Empty"/> before selection.</summary>
    public Guid CharacterId => _characterId;

    /// <summary>The account access level published at login, or zero before login.</summary>
    public byte AccessLevel => Volatile.Read(ref _identity)?.AccessLevel ?? 0;

    /// <summary>The zone-local handle of the spawned character, or <see cref="EntityHandle.None"/> before zone entry.</summary>
    public EntityHandle SpawnHandle => _spawnHandle;

    /// <summary>The loaded character snapshot, or <see langword="null"/> before load.</summary>
    public CharacterSnapshot? Character => Volatile.Read(ref _character);

    /// <summary>
    /// Why the session closed. It is set before <see cref="State"/> reads <see cref="SessionState.Closed"/>,
    /// so a closed session never reports <see cref="SessionCloseReason.None"/>.
    /// </summary>
    public SessionCloseReason CloseReason => (SessionCloseReason)Volatile.Read(ref _closeReason);

    /// <summary>Returns whether <see cref="Disconnected"/> has fired.</summary>
    public bool HasDisconnected => Volatile.Read(ref _disconnected) != 0;

    /// <summary>The number of messages waiting in the bounded inbox.</summary>
    public int InboxCount => _inbox.Count;

    /// <summary>The reason a non-blocking abort was requested, or <see cref="SessionCloseReason.None"/>.</summary>
    public SessionCloseReason AbortReason => (SessionCloseReason)Volatile.Read(ref _abortReason);

    /// <summary>Returns whether the owner loop observed a processing fault for this session.</summary>
    /// <remarks>
    /// A fault is recorded by the process-loop supervisor before it aborts and drains the session. It is
    /// diagnostic data; the session is already terminal when this is set.
    /// </remarks>
    public bool IsFaulted => Volatile.Read(ref _faulted) != 0;

    /// <summary>The framed outbound seam W7-D/E may resolve through the session manager.</summary>
    public ISessionFrames Frames => _frames;

    /// <summary>
    /// The unframed snapshot-channel seam, or <see langword="null"/> when the host replicates nothing.
    /// </summary>
    /// <remarks>
    /// One snapshot is one complete unframed payload (ADR-039a), so it cannot travel through
    /// <see cref="Frames"/>. The transport keeps at most one pending snapshot per session, which is what
    /// lets the tick queue a payload without ever waiting for the client.
    /// </remarks>
    public ISessionTransport? Snapshots => _snapshots;

    /// <summary>Records that the owner loop faulted while processing this session.</summary>
    /// <remarks>Called by <see cref="SessionManager"/> before it aborts and drains the session.</remarks>
    public void MarkFaulted() => Volatile.Write(ref _faulted, 1);

    /// <summary>Fires exactly once when the session is finished, drain included.</summary>
    public event Action<SessionActor, SessionCloseReason>? Disconnected;

    /// <summary>Attempts to enqueue one immutable message without blocking.</summary>
    /// <param name="message">The message.</param>
    /// <returns><see langword="false"/> when the session is closed or the inbox is full.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is <see langword="null"/>.</exception>
    public bool TryEnqueue(SessionMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return State != SessionState.Closed
            && Volatile.Read(ref _abortReason) == (int)SessionCloseReason.None
            && _inbox.TryEnqueue(message);
    }

    /// <summary>
    /// Requests a non-blocking abort from a transport callback.
    /// </summary>
    /// <param name="reason">Why the session must stop.</param>
    /// <remarks>
    /// The callback only records the reason and completes the inbox; the drain runs on the actor owner
    /// loop. This is the overload path, so it must never await persistence or party work.
    /// </remarks>
    public void RequestAbort(SessionCloseReason reason)
    {
        if (reason == SessionCloseReason.None)
        {
            return;
        }

        Interlocked.CompareExchange(ref _abortReason, (int)reason, (int)SessionCloseReason.None);
        _inbox.Complete();
    }

    /// <summary>Attaches the loaded character to the session.</summary>
    /// <param name="spawn">The validated spawn request.</param>
    /// <param name="cancellationToken">Cancels the wait for the actor gate.</param>
    /// <returns><see langword="false"/> when a character is already attached, the state is wrong, or the
    /// session is draining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="spawn"/> is <see langword="null"/>.</exception>
    public async ValueTask<bool> AttachCharacterAsync(
        CharacterSpawnRequest spawn,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(spawn);

        await _processGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (State is not (SessionState.LoadingContent or SessionState.EnteringZone)
                || Volatile.Read(ref _drainRan) != 0
                || _character is not null)
            {
                return false;
            }

            _characterId = spawn.CharacterId;
            Volatile.Write(ref _character, CharacterStateMapper.ToSnapshot(spawn));
            _observer.EnterZone(spawn.State.Zone);
            return true;
        }
        finally
        {
            _processGate.Release();
        }
    }

    /// <summary>
    /// Projects the latest simulated character state onto the snapshot the drain will persist.
    /// </summary>
    /// <param name="state">The state read from the simulation after a tick.</param>
    /// <param name="cancellationToken">Cancels the wait for the actor gate.</param>
    /// <returns><see langword="false"/> when no character is attached or the session is draining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// W7-D calls this after applying simulation results. The drain persists whatever the last projection
    /// wrote, so position, vitals, and inventory are the state the player left, not selection-time state.
    /// </remarks>
    public async ValueTask<bool> ProjectCharacterStateAsync(
        CryBits.Persistence.Models.CharacterState state,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);

        await _processGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = _character;
            if (current is null || State == SessionState.Closed || Volatile.Read(ref _drainRan) != 0)
            {
                return false;
            }

            Volatile.Write(ref _character, CharacterStateMapper.ToSnapshot(current, state));
            return true;
        }
        finally
        {
            _processGate.Release();
        }
    }

    /// <summary>Processes at most one queued message.</summary>
    /// <param name="cancellationToken">Cancels the wait for a message.</param>
    /// <returns>What the processing step did.</returns>
    public async ValueTask<SessionProcessResult> ProcessNextAsync(CancellationToken cancellationToken = default)
    {
        var message = await ReadMessageAsync(wait: true, cancellationToken).ConfigureAwait(false);
        if (message is null)
        {
            await RunPendingDrainAsync(cancellationToken).ConfigureAwait(false);
            return State == SessionState.Closed ? SessionProcessResult.Closed : SessionProcessResult.Empty;
        }

        var result = await ProcessOneAsync(message, cancellationToken).ConfigureAwait(false);
        await RunPendingDrainAsync(cancellationToken).ConfigureAwait(false);
        return State == SessionState.Closed ? SessionProcessResult.Closed : result;
    }

    /// <summary>Processes every message already queued.</summary>
    /// <param name="cancellationToken">Cancels the processing.</param>
    /// <returns>The number of messages processed.</returns>
    /// <remarks>
    /// This is the tick-side drain. It never waits for the inbox: if a concurrent
    /// <see cref="ProcessNextAsync"/> currently owns the read gate, it processes nothing and returns
    /// zero promptly instead of blocking the tick or a drain. The owner loop keeps making progress, so a
    /// caller may treat a zero result as "the owner already has the inbox".
    /// </remarks>
    public async ValueTask<int> ProcessAllAsync(CancellationToken cancellationToken = default)
    {
        var processed = 0;
        while (true)
        {
            // Never wait for the read gate while holding the process gate: a concurrent ProcessNextAsync
            // may be parked in a blocking read, and a drain must still be able to take the process gate.
            if (!_readGate.Wait(0, CancellationToken.None))
            {
                break;
            }

            SessionMessage? message;
            try
            {
                if (!_inbox.TryDequeue(out message))
                {
                    break;
                }
            }
            finally
            {
                _readGate.Release();
            }

            if (message is null)
            {
                break;
            }

            await _processGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (AbortReason == SessionCloseReason.None
                    && State is not (SessionState.Draining or SessionState.Closed))
                {
                    await ProcessAsync(message, cancellationToken).ConfigureAwait(false);
                    processed++;
                }
            }
            finally
            {
                _processGate.Release();
            }

            await RunPendingDrainAsync(cancellationToken).ConfigureAwait(false);
            if (State == SessionState.Closed)
            {
                return processed;
            }
        }

        await RunPendingDrainAsync(cancellationToken).ConfigureAwait(false);
        return processed;
    }

    /// <summary>Closes the session if its current deadline has expired.</summary>
    /// <param name="cancellationToken">Cancels the drain.</param>
    /// <returns>A task that completes when the timeout is handled.</returns>
    public async ValueTask PollTimeoutAsync(CancellationToken cancellationToken = default)
    {
        if (State == SessionState.Closed)
        {
            return;
        }

        if (_handshake is not null)
        {
            var handled = false;

            await _processGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (State != SessionState.Closed && AbortReason == SessionCloseReason.None)
                {
                    SessionHandshakeOutcome outcome = _handshake.CheckDeadline(_clock.NowMilliseconds);
                    if (outcome is not SessionHandshakeOutcome.None)
                    {
                        await ApplyHandshakeOutcomeAsync(outcome, cancellationToken).ConfigureAwait(false);
                        handled = true;
                    }
                }
            }
            finally
            {
                _processGate.Release();
            }

            if (handled)
            {
                await RunPendingDrainAsync(cancellationToken).ConfigureAwait(false);
                return;
            }

            if (!_handshake.IsActive && State != SessionState.Active)
            {
                // Before ZoneReady the handshake owns the deadline. After it, the zone-entry wait for the
                // tick-boundary spawn result uses the actor lifecycle deadline, and once Active the idle
                // deadline applies.
                return;
            }
        }

        if (!_machine.IsExpired(_clock.NowMilliseconds))
        {
            return;
        }

        await DrainAsync(SessionCloseReason.Timeout, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Starts a graceful drain, or joins the drain already in progress.</summary>
    /// <param name="reason">Why the session is draining.</param>
    /// <param name="cancellationToken">Cancels the drain steps.</param>
    /// <returns>A task that completes when the session is closed.</returns>
    /// <remarks>
    /// Every caller's cancellation token is linked into the one drain, so a shutdown deadline can cancel
    /// a drain that another caller started earlier. The drain still closes the transport and reaches the
    /// terminal state when cancelled.
    /// </remarks>
    public ValueTask DrainAsync(SessionCloseReason reason, CancellationToken cancellationToken = default)
    {
        Task drain;
        lock (_drainSync)
        {
            if (_drainTask is null)
            {
                _drainCancellation = new CancellationTokenSource();
                if (cancellationToken.CanBeCanceled)
                {
                    cancellationToken.Register(static state => CancelDrain((CancellationTokenSource)state!), _drainCancellation);
                }

                _drainTask = DrainSerializedAsync(reason, _drainCancellation.Token);
            }
            else if (cancellationToken.CanBeCanceled)
            {
                cancellationToken.Register(static state => CancelDrain((CancellationTokenSource)state!), _drainCancellation);
            }

            drain = _drainTask;
        }

        return new ValueTask(drain);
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
        _readGate.Dispose();
        _drainCancellation?.Dispose();
    }

    private async ValueTask<SessionMessage?> ReadMessageAsync(bool wait, CancellationToken cancellationToken)
    {
        await _readGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (wait)
            {
                return await _inbox.ReadAsync(cancellationToken).ConfigureAwait(false);
            }

            return _inbox.TryDequeue(out var message) ? message : null;
        }
        finally
        {
            _readGate.Release();
        }
    }

    private async ValueTask<SessionProcessResult> ProcessOneAsync(
        SessionMessage message,
        CancellationToken cancellationToken)
    {
        await _processGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (State is SessionState.Draining or SessionState.Closed
                || AbortReason != SessionCloseReason.None)
            {
                return State == SessionState.Closed ? SessionProcessResult.Closed : SessionProcessResult.Empty;
            }

            await ProcessAsync(message, cancellationToken).ConfigureAwait(false);
            return State == SessionState.Closed ? SessionProcessResult.Closed : SessionProcessResult.Processed;
        }
        finally
        {
            _processGate.Release();
        }
    }

    private async ValueTask ProcessAsync(SessionMessage message, CancellationToken cancellationToken)
    {
        switch (message)
        {
            case SessionMessage.TransportAccepted:
                await ApplyAsync(SessionTrigger.TransportAccepted, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.ClientHelloReceived:
                if (Interlocked.Exchange(ref _clientHelloReceived, 1) != 0)
                {
                    await CloseLocalAsync(
                            SessionCloseReason.ProtocolViolation,
                            sendProtocolError: true,
                            ProtocolErrorCode.InvalidState,
                            "The client opened the handshake more than once.",
                            cancellationToken)
                        .ConfigureAwait(false);
                    break;
                }

                if (State == SessionState.Connecting)
                {
                    await ApplyAsync(SessionTrigger.TransportAccepted, cancellationToken).ConfigureAwait(false);
                }

                break;

            case SessionMessage.AuthenticationStarted:
                await ApplyAsync(SessionTrigger.AuthenticationStarted, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.AuthenticationSucceeded succeeded:
                if (!TryPublishIdentity(succeeded.AccountId, succeeded.CredentialVersion, succeeded.AccessLevel))
                {
                    await CloseLocalAsync(
                            SessionCloseReason.AccountSecurityChanged,
                            sendProtocolError: false,
                            ProtocolErrorCode.None,
                            string.Empty,
                            cancellationToken)
                        .ConfigureAwait(false);
                    break;
                }

                await ApplyAsync(SessionTrigger.AuthenticationSucceeded, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.AuthenticationFailed:
                await HandleAuthenticationFailedAsync(cancellationToken).ConfigureAwait(false);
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

            case SessionMessage.CharacterSpawned spawned:
                await HandleCharacterSpawnedAsync(spawned, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.CharacterSpawnFailed failed:
                await HandleCharacterSpawnFailedAsync(failed, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.CommandPayload command:
                await HandleCommandAsync(command, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.SnapshotAcknowledged acknowledged:
                HandleSnapshotAcknowledged(acknowledged);
                break;

            case SessionMessage.PeerProtocolError peer:
                HandlePeerProtocolError(peer.Error);
                RequestPendingDrain(SessionCloseReason.PeerProtocolError);
                break;

            case SessionMessage.Disconnect disconnect:
                RequestPendingDrain(disconnect.Reason);
                break;

            case SessionMessage.TransportClosed:
                RequestPendingDrain(SessionCloseReason.TransportClosed);
                break;

            case SessionMessage.BeginDrain drain:
                RequestPendingDrain(drain.Reason);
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

    /// <summary>Applies one acknowledgement to the session's replica state.</summary>
    /// <param name="acknowledged">The sequences the client adopted.</param>
    /// <remarks>
    /// An acknowledgement is accepted in every live state: a peer that is draining still reports what it
    /// received, and a stale or zero sequence is ignored by the observer itself. It is never a reason to
    /// close a session.
    /// </remarks>
    private void HandleSnapshotAcknowledged(SessionMessage.SnapshotAcknowledged acknowledged)
    {
        // Sequences restart per zone, so an acknowledgement still in flight from the zone the character just
        // left must not become the baseline of the new one. The zone check and the update are one atomic step.
        _ = _observer.TryAcknowledge(
            acknowledged.SnapshotSequence,
            acknowledged.InputSequence,
            acknowledged.Zone);
    }

    private async ValueTask HandleAuthenticationFailedAsync(CancellationToken cancellationToken)
    {
        if (SessionStateMachine.IsLegal(State, SessionTrigger.AuthenticationFailed))
        {
            RecordCloseReason(SessionCloseReason.AuthenticationRejected);
        }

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
            return;
        }

        if (Interlocked.Exchange(ref _authRefusalSent, 1) == 0)
        {
            try
            {
                await _frames
                    .SendAuthResultRefusalAsync((ushort)ProtocolErrorCode.AuthFailed, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _logger.LogDebug(
                    exception,
                    "Sending the authentication refusal for session {SessionId} failed.",
                    Id);
            }
        }

        await FinishCloseAsync(SessionCloseReason.AuthenticationRejected, cancellationToken)
            .ConfigureAwait(false);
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

    private async ValueTask HandleCharacterSpawnedAsync(
        SessionMessage.CharacterSpawned spawned,
        CancellationToken cancellationToken)
    {
        if (State == SessionState.Closed)
        {
            return;
        }

        if (State != SessionState.EnteringZone
            || _character is null
            || !_pendingSpawnKey.Equals(spawned.Key)
            || !_pendingSpawnKey.Equals(_character.Key))
        {
            await CloseLocalAsync(
                    SessionCloseReason.ProtocolViolation,
                    sendProtocolError: true,
                    ProtocolErrorCode.InvalidState,
                    "The spawn confirmation did not match the pending zone entry.",
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        _pendingSpawnKey = EntityKey.Empty;
        _spawnHandle = spawned.Handle;
        _observer.EnterZone(spawned.Zone);
        await ApplyAsync(SessionTrigger.ZoneEntered, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask HandleCharacterSpawnFailedAsync(
        SessionMessage.CharacterSpawnFailed failed,
        CancellationToken cancellationToken)
    {
        if (State == SessionState.Closed)
        {
            return;
        }

        _pendingSpawnKey = EntityKey.Empty;
        ProtocolErrorCode code = failed.Code == CharacterErrors.AlreadyOnline
            ? ProtocolErrorCode.InvalidState
            : ProtocolErrorCode.Internal;
        _logger.LogWarning(
            "Session {SessionId} character spawn in zone {ZoneId} failed with {ErrorCode}.",
            Id,
            failed.Zone,
            failed.Code);
        await CloseLocalAsync(
                SessionCloseReason.NotReady,
                sendProtocolError: true,
                code,
                failed.Detail,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static bool TryReadAdminCommand(
        ReadOnlyMemory<byte> payload,
        out AdminCommandRequest request,
        out uint sequence)
    {
        request = default;
        sequence = 0;
        FrameReadResult frame;
        try
        {
            frame = FrameCodec.Read(new ReadOnlySequence<byte>(payload));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }

        if (!frame.Success
            || frame.Header.MessageId != MessageIds.AdminCommandRequest
            || frame.Header.Channel != MessageChannel.Control)
        {
            return false;
        }

        byte[] body = frame.Payload.IsSingleSegment
            ? frame.Payload.FirstSpan.ToArray()
            : frame.Payload.ToArray();
        if (!MessageRegistry.TryRead(MessageIds.AdminCommandRequest, body, out object? decoded)
            || decoded is not AdminCommandRequest typed)
        {
            return false;
        }

        request = typed;
        sequence = frame.Header.Sequence;
        return true;
    }

    /// <summary>Refills the administrative frame budget from elapsed server time.</summary>
    private void RefillAdminBudget()
    {
        var now = _clock.NowMilliseconds;
        if (now <= _adminRefillStamp)
        {
            return;
        }

        var elapsed = Math.Min(now - _adminRefillStamp, 60_000);
        _adminRefillStamp = now;
        var numerator = (elapsed * _adminIngressOptions.CommandsPerSecond) + _adminRefillRemainder;
        var added = numerator / 1000;
        _adminRefillRemainder = numerator % 1000;
        if (added > 0)
        {
            _adminTokens = (int)Math.Min(
                _adminIngressOptions.BurstCapacity,
                _adminTokens + Math.Min(added, int.MaxValue));
        }
    }

    private AdminFrameAdmission AdmitAdminFrame(uint sequence)
    {
        RefillAdminBudget();
        if (_adminTokens <= 0)
        {
            _metrics?.CommandsRejected(1);
            _logger.LogDebug(
                "Session {SessionId} admin frame was rate limited.",
                Id);
            return AdminFrameAdmission.RateLimited;
        }

        _adminTokens--;
        if (sequence == 0 || sequence <= _adminLastSequence)
        {
            _metrics?.CommandsRejected(1);
            _logger.LogDebug(
                "Session {SessionId} admin frame sequence {Sequence} is zero, repeated, or regressed.",
                Id,
                sequence);
            return AdminFrameAdmission.InvalidSequence;
        }

        _adminLastSequence = sequence;
        _metrics?.CommandsAccepted(1);
        return AdminFrameAdmission.Admitted;
    }

    private async ValueTask SendAdminFrameSequenceErrorAsync(CancellationToken cancellationToken)
    {
        _metrics?.ProtocolError((ushort)ProtocolErrorCode.InvalidState);
        try
        {
            await _frames.SendProtocolErrorAsync(
                    ProtocolErrorCode.InvalidState,
                    "The frame sequence is zero, repeated, or regressed.",
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogDebug(
                exception,
                "Sending the admin frame sequence error for session {SessionId} failed.",
                Id);
        }
    }

    private enum AdminFrameAdmission
    {
        Admitted = 0,
        RateLimited = 1,
        InvalidSequence = 2,
    }

    private async ValueTask HandleAdminCommandAsync(
        AdminCommandRequest request,
        CancellationToken cancellationToken)
    {
        if (_adminCommands is null)
        {
            await SendAdminResultAsync(
                    4,
                    "Administration is not available on this server.",
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var accountId = AccountId;
        var requestedBy = accountId == Guid.Empty
            ? "session:" + Id.Value.ToString("D", System.Globalization.CultureInfo.InvariantCulture)
            : "account:" + accountId.ToString("D", System.Globalization.CultureInfo.InvariantCulture);
        var command = BuildAdminCommand(request, requestedBy, accountId, AccessLevel);
        var result = await _adminCommands.ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            await SendAdminResultAsync(0, result.Value.Message, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await SendAdminResultAsync(
                    AdminWireErrors.CodeFor(result.Error.Code),
                    result.Error.Message,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static AdminCommand BuildAdminCommand(
        AdminCommandRequest request,
        string requestedBy,
        Guid accountId,
        byte accessLevel)
    {
        var arguments = request.Action switch
        {
            AdminActionKind.Kick or AdminActionKind.Ban =>
                string.IsNullOrEmpty(request.Text)
                    ? new[] { request.Target }
                    : new[] { request.Target, request.Text },
            AdminActionKind.Unban or AdminActionKind.Mute or AdminActionKind.Unmute =>
                new[] { request.Target },
            AdminActionKind.Teleport =>
                new[]
                {
                    request.Target,
                    request.Map.ToString("D", System.Globalization.CultureInfo.InvariantCulture),
                    request.X.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    request.Y.ToString(System.Globalization.CultureInfo.InvariantCulture),
                },
            AdminActionKind.Announce => new[] { request.Text },
            _ => Array.Empty<string>(),
        };
        var name = request.Action switch
        {
            AdminActionKind.Kick => "kick",
            AdminActionKind.Ban => "ban",
            AdminActionKind.Unban => "unban",
            AdminActionKind.Mute => "mute",
            AdminActionKind.Unmute => "unmute",
            AdminActionKind.Teleport => "teleport",
            AdminActionKind.Announce => "announce",
            AdminActionKind.SaveAll => "save-all",
            AdminActionKind.ReloadContent => "reload-content",
            _ => "unknown",
        };
        return new AdminCommand(name, arguments, requestedBy)
        {
            RequesterAccountId = accountId,
            AccessLevel = accessLevel,
        };
    }

    private async ValueTask SendAdminResultAsync(
        ushort errorCode,
        string message,
        CancellationToken cancellationToken)
    {
        byte[] payload;
        try
        {
            var writer = new ArrayBufferWriter<byte>(128);
            if (!MessageRegistry.TryWrite(
                    MessageIds.AdminCommandResult,
                    new CryBits.Networking.Messages.AdminCommandResult(errorCode, message),
                    writer))
            {
                return;
            }

            payload = writer.WrittenSpan.ToArray();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogDebug(exception, "Encoding the admin command result for session {SessionId} failed.", Id);
            return;
        }

        try
        {
            await _frames
                .SendAsync(MessageIds.AdminCommandResult, MessageChannel.Control, payload, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
        {
            _logger.LogDebug(exception, "Sending the admin command result for session {SessionId} failed.", Id);
        }
    }

    private static class AdminWireErrors
    {
        public static ushort CodeFor(string code) => code switch
        {
            AdminErrors.Unauthorized => 2,
            AdminErrors.NotFound or AdminErrors.UnknownCommand => 3,
            AdminErrors.Unavailable or AdminErrors.ReloadUnavailable => 4,
            AdminErrors.PersistenceFailed => 5,
            AdminErrors.SaveFailed => 6,
            AdminErrors.ReloadFailed => 7,
            AdminErrors.DevelopmentOnly => 8,
            _ => 1,
        };
    }

    private async ValueTask HandleCommandAsync(
        SessionMessage.CommandPayload payload,
        CancellationToken cancellationToken)
    {
        if (_handshake is not null && ShouldRouteToHandshake(payload))
        {
            SessionHandshakeOutcome outcome = await _handshake
                .ReceiveAsync(payload.Channel, payload.Payload, cancellationToken)
                .ConfigureAwait(false);
            await ApplyHandshakeOutcomeAsync(outcome, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (State == SessionState.Active
            && payload.Channel == ChannelKind.Control
            && TryReadAdminCommand(payload.Payload, out var adminRequest, out var adminSequence))
        {
            _machine.Touch(_clock.NowMilliseconds);
            switch (AdmitAdminFrame(adminSequence))
            {
                case AdminFrameAdmission.Admitted:
                    await HandleAdminCommandAsync(adminRequest, cancellationToken).ConfigureAwait(false);
                    break;
                case AdminFrameAdmission.InvalidSequence:
                    await SendAdminFrameSequenceErrorAsync(cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    break;
            }

            return;
        }

        if (State != SessionState.Active)
        {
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
            return;
        }

        _machine.Touch(_clock.NowMilliseconds);

        var command = new SessionCommand(
            Id,
            payload.Channel,
            unchecked((uint)Interlocked.Increment(ref _commandSequence) - 1),
            payload.Payload);

        if (!_commands.TryEnqueue(command))
        {
            _logger.LogWarning(
                "Command ingress refused a command from session {SessionId}; draining as overload.",
                Id);

            // Overload is not a protocol violation: drain so the character snapshot, party leave, and
            // trade cancel still run before the transport closes.
            RequestPendingDrain(SessionCloseReason.InternalError);
        }
    }

    private bool ShouldRouteToHandshake(SessionMessage.CommandPayload payload)
    {
        if (State is SessionState.Connecting
            or SessionState.Authenticating
            or SessionState.Authenticated
            or SessionState.SelectingCharacter
            or SessionState.LoadingContent
            or SessionState.EnteringZone)
        {
            return true;
        }

        return State == SessionState.Active
            && payload.Channel == ChannelKind.Control
            && IsHandshakeMessage(payload.Payload);
    }

    private static bool IsHandshakeMessage(ReadOnlyMemory<byte> payload)
    {
        FrameReadResult frame;
        try
        {
            frame = FrameCodec.Read(new ReadOnlySequence<byte>(payload));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }

        if (!frame.Success)
        {
            return false;
        }

        return frame.Header.MessageId is MessageIds.ClientHello
            or MessageIds.ServerHello
            or MessageIds.Authenticate
            or MessageIds.LoginHello
            or MessageIds.LoginResult
            or MessageIds.AccountActionAuthenticate
            or MessageIds.AccountActionAuthenticated
            or MessageIds.AuthResult
            or MessageIds.SelectCharacter
            or MessageIds.ContentManifest
            or MessageIds.ZoneReady
            or MessageIds.ProtocolError
            or MessageIds.RequestPasswordReset
            or MessageIds.ResetPassword
            or MessageIds.ChangePassword
            or MessageIds.DeleteAccount
            or MessageIds.DeleteAccountWithToken;
    }

    private async ValueTask ApplyHandshakeOutcomeAsync(
        SessionHandshakeOutcome outcome,
        CancellationToken cancellationToken)
    {
        switch (outcome)
        {
            case SessionHandshakeOutcome.None:
                return;

            case SessionHandshakeOutcome.Send send:
                await SendHandshakeMessageAsync(send.MessageId, send.Payload, cancellationToken).ConfigureAwait(false);
                if (send.CloseAfterSend)
                {
                    await CloseLocalAsync(
                            send.CloseReason,
                            sendProtocolError: false,
                            ProtocolErrorCode.None,
                            string.Empty,
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                return;

            case SessionHandshakeOutcome.ServerHelloThenAuthResult tokenAuthenticated:
                await SendHandshakeMessageAsync(MessageIds.ServerHello, tokenAuthenticated.Hello, cancellationToken)
                    .ConfigureAwait(false);
                if (tokenAuthenticated.CloseAfterSend)
                {
                    await SendHandshakeMessageAsync(
                            MessageIds.AuthResult,
                            tokenAuthenticated.Result,
                            cancellationToken)
                        .ConfigureAwait(false);
                    await CloseLocalAsync(
                            tokenAuthenticated.CloseReason,
                            sendProtocolError: false,
                            ProtocolErrorCode.None,
                            string.Empty,
                            cancellationToken)
                        .ConfigureAwait(false);
                    return;
                }

                if (State == SessionState.Closed)
                {
                    return;
                }

                if (!TryPublishIdentity(
                        tokenAuthenticated.AccountId,
                        tokenAuthenticated.CredentialVersion,
                        tokenAuthenticated.AccessLevel))
                {
                    await CloseLocalAsync(
                            SessionCloseReason.AccountSecurityChanged,
                            sendProtocolError: false,
                            ProtocolErrorCode.None,
                            string.Empty,
                            cancellationToken)
                        .ConfigureAwait(false);
                    return;
                }

                if (await CloseIfBannedAsync(tokenAuthenticated.AccountId, Guid.Empty, cancellationToken)
                        .ConfigureAwait(false))
                {
                    return;
                }

                await ApplyAsync(SessionTrigger.AuthenticationSucceeded, cancellationToken).ConfigureAwait(false);
                if (State == SessionState.Closed)
                {
                    return;
                }

                await SendHandshakeMessageAsync(
                        MessageIds.AuthResult,
                        tokenAuthenticated.Result,
                        cancellationToken)
                    .ConfigureAwait(false);
                return;

            case SessionHandshakeOutcome.Authenticated authenticated:
                if (State == SessionState.Closed)
                {
                    return;
                }

                if (!TryPublishIdentity(
                        authenticated.AccountId,
                        authenticated.CredentialVersion,
                        authenticated.AccessLevel))
                {
                    // A credential change superseded this login while it was authenticating. Closing here
                    // without publishing the identity means no live session survives the race.
                    await CloseLocalAsync(
                            SessionCloseReason.AccountSecurityChanged,
                            sendProtocolError: false,
                            ProtocolErrorCode.None,
                            string.Empty,
                            cancellationToken)
                        .ConfigureAwait(false);
                    return;
                }

                if (await CloseIfBannedAsync(authenticated.AccountId, Guid.Empty, cancellationToken)
                        .ConfigureAwait(false))
                {
                    return;
                }

                await ApplyAsync(SessionTrigger.AuthenticationSucceeded, cancellationToken).ConfigureAwait(false);
                if (State == SessionState.Closed)
                {
                    return;
                }

                await SendHandshakeMessageAsync(MessageIds.AuthResult, authenticated.Result, cancellationToken)
                    .ConfigureAwait(false);
                return;

            case SessionHandshakeOutcome.CharacterSelected selected:
                if (State == SessionState.Closed)
                {
                    return;
                }

                await ApplyAsync(SessionTrigger.CharacterSelectionStarted, cancellationToken).ConfigureAwait(false);
                if (State == SessionState.Closed)
                {
                    return;
                }

                _characterId = selected.Spawn.CharacterId;
                Volatile.Write(ref _character, CharacterStateMapper.ToSnapshot(selected.Spawn));
                if (await CloseIfBannedAsync(AccountId, _characterId, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                await ApplyAsync(SessionTrigger.CharacterSelected, cancellationToken).ConfigureAwait(false);
                if (State == SessionState.Closed)
                {
                    return;
                }

                await SendHandshakeMessageAsync(MessageIds.ContentManifest, selected.Manifest, cancellationToken)
                    .ConfigureAwait(false);
                SessionHandshakeOutcome acknowledged =
                    _handshake!.AcknowledgeContent(_clock.NowMilliseconds);
                await ApplyHandshakeOutcomeAsync(acknowledged, cancellationToken).ConfigureAwait(false);
                return;

            case SessionHandshakeOutcome.Completed completed:
                if (State == SessionState.Closed)
                {
                    return;
                }

                _characterId = completed.Spawn.CharacterId;
                if (Volatile.Read(ref _character) is null)
                {
                    Volatile.Write(ref _character, CharacterStateMapper.ToSnapshot(completed.Spawn));
                }

                if (State == SessionState.LoadingContent)
                {
                    await ApplyAsync(SessionTrigger.ContentLoadCompleted, cancellationToken).ConfigureAwait(false);
                }

                if (State != SessionState.EnteringZone)
                {
                    if (State != SessionState.Closed)
                    {
                        await CloseLocalAsync(
                                SessionCloseReason.ProtocolViolation,
                                sendProtocolError: true,
                                ProtocolErrorCode.InvalidState,
                                "ZoneReady arrived while the session was not loading content.",
                                cancellationToken)
                            .ConfigureAwait(false);
                    }

                    return;
                }

                var ticket = new CharacterSpawnTicket(Id, completed.Zone, completed.Content, completed.Spawn);
                if (_spawnRequests is null || !_spawnRequests.TryEnqueue(ticket))
                {
                    _logger.LogWarning(
                        "Session {SessionId} could not enqueue its character spawn request for zone {ZoneId}.",
                        Id,
                        completed.Zone);
                    await CloseLocalAsync(
                            SessionCloseReason.NotReady,
                            sendProtocolError: false,
                            ProtocolErrorCode.None,
                            string.Empty,
                            cancellationToken)
                        .ConfigureAwait(false);
                    return;
                }

                _pendingSpawnKey = completed.Spawn.Key;
                return;

            case SessionHandshakeOutcome.Reject reject:
                SessionCloseReason reason = reject.Rejection.Code == ProtocolErrorCode.Timeout
                    ? SessionCloseReason.Timeout
                    : SessionCloseReason.ProtocolViolation;
                await CloseLocalAsync(
                        reason,
                        sendProtocolError: true,
                        reject.Rejection.Code,
                        reject.Rejection.Detail,
                        cancellationToken)
                    .ConfigureAwait(false);
                return;

            case SessionHandshakeOutcome.Terminate terminate:
                _logger.LogWarning(
                    "Session {SessionId} is closing because the peer ended the handshake.",
                    Id);
                RequestPendingDrain(
                    terminate.Reason == SessionCloseReason.None
                        ? SessionCloseReason.PeerProtocolError
                        : terminate.Reason);
                return;

            case SessionHandshakeOutcome.LocalClose close:
                await CloseLocalAsync(
                        close.Reason,
                        sendProtocolError: false,
                        ProtocolErrorCode.None,
                        string.Empty,
                        cancellationToken)
                    .ConfigureAwait(false);
                return;

            default:
                await CloseLocalAsync(
                        SessionCloseReason.InternalError,
                        sendProtocolError: false,
                        ProtocolErrorCode.None,
                        string.Empty,
                        cancellationToken)
                    .ConfigureAwait(false);
                return;
        }
    }

    private async ValueTask SendHandshakeMessageAsync(
        ushort messageId,
        object payload,
        CancellationToken cancellationToken)
    {
        var encoded = new ArrayBufferWriter<byte>(128);
        if (!MessageRegistry.TryWrite(messageId, payload, encoded))
        {
            _logger.LogWarning(
                "Session {SessionId} could not encode handshake message {MessageId}.",
                Id,
                messageId);
            return;
        }

        try
        {
            await _frames
                .SendAsync(messageId, MessageChannel.Control, encoded.WrittenMemory, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogDebug(
                exception,
                "Sending handshake message {MessageId} for session {SessionId} failed.",
                messageId,
                Id);
        }
    }

    private void HandlePeerProtocolError(CryBits.Networking.Messages.ProtocolError message)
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

    private void RequestPendingDrain(SessionCloseReason reason)
    {
        if (reason == SessionCloseReason.None)
        {
            reason = SessionCloseReason.InternalError;
        }

        Interlocked.CompareExchange(ref _pendingDrain, (int)reason, (int)SessionCloseReason.None);
    }

    private async ValueTask RunPendingDrainAsync(CancellationToken cancellationToken)
    {
        var pending = (SessionCloseReason)Interlocked.Exchange(
            ref _pendingDrain,
            (int)SessionCloseReason.None);

        if (pending == SessionCloseReason.None)
        {
            pending = AbortReason;
        }

        if (pending != SessionCloseReason.None && State != SessionState.Closed)
        {
            // The drain owns its cancellation: lifecycle tokens do not cancel it accidentally. A shutdown
            // deadline links into the drain through DrainAsync.
            await DrainAsync(pending, CancellationToken.None).ConfigureAwait(false);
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

    private async Task DrainSerializedAsync(SessionCloseReason reason, CancellationToken cancellationToken)
    {
        try
        {
            await _processGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // A caller canceled before the gate was acquired. The session still has to reach the terminal
            // state and arm the drain guard so a late attach or projection is rejected.
            _inbox.Complete();
            Volatile.Write(ref _drainRan, 1);
            RecordCloseReason(reason);
            _machine.Apply(SessionTrigger.Close, _clock.NowMilliseconds);
            await FinishCloseAsync(reason, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        try
        {
            await DrainCoreLockedAsync(reason, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _processGate.Release();
        }
    }

    private async Task DrainCoreLockedAsync(SessionCloseReason reason, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _drainRan) != 0)
        {
            if (State != SessionState.Closed)
            {
                await FinishCloseAsync(reason, CancellationToken.None).ConfigureAwait(false);
            }

            return;
        }

        Volatile.Write(ref _drainRan, 1);
        _inbox.Complete();

        // Discard anything already queued; a drain never applies a command or state trigger. The read gate
        // is taken after completion so a blocked reader wakes, releases, and the queue can be drained.
        await _readGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            while (_inbox.TryDequeue(out _))
            {
            }
        }
        finally
        {
            _readGate.Release();
        }

        if (State != SessionState.Draining)
        {
            _machine.Apply(SessionTrigger.BeginDrain, _clock.NowMilliseconds);
        }

        var context = new SessionDrainContext(Id, reason, AccountId, _character, _observer);
        using var deadline = CreateDrainDeadline(cancellationToken);

        try
        {
            await RunDrainStepAsync(
                    "stop commands",
                    () => _drainSteps.StopCommandsAsync(context, deadline.Token))
                .ConfigureAwait(false);
            await RunDrainStepAsync(
                    "enqueue character snapshot",
                    () => _drainSteps.EnqueueCharacterSnapshotAsync(context, deadline.Token))
                .ConfigureAwait(false);
            await RunDrainStepAsync(
                    "release aliases",
                    () => _drainSteps.ReleaseAliasesAsync(context, deadline.Token))
                .ConfigureAwait(false);
            await RunDrainStepAsync(
                    "leave party",
                    () => _drainSteps.LeavePartyAsync(context, deadline.Token))
                .ConfigureAwait(false);
            await RunDrainStepAsync(
                    "cancel trade",
                    () => _drainSteps.CancelTradeAsync(context, deadline.Token))
                .ConfigureAwait(false);
        }
        finally
        {
            _observer.Release();
            RecordCloseReason(reason);
            _machine.Apply(SessionTrigger.DrainCompleted, _clock.NowMilliseconds);
            await FinishCloseAsync(reason, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async ValueTask<bool> CloseIfBannedAsync(
        Guid accountId,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        if (!await _handshake!.IsBannedAsync(accountId, characterId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        await CloseLocalAsync(
                SessionCloseReason.Banned,
                sendProtocolError: false,
                ProtocolErrorCode.None,
                string.Empty,
                cancellationToken)
            .ConfigureAwait(false);
        return true;
    }

    private bool TryPublishIdentity(Guid accountId, long credentialVersion, byte accessLevel = 0)
    {
        if (accountId == Guid.Empty)
        {
            return true;
        }

        var identity = new AuthenticatedIdentity(accountId, credentialVersion, accessLevel);
        var gate = _accountGate;
        if (gate is null)
        {
            Volatile.Write(ref _identity, identity);
            return true;
        }

        return gate.TryEstablish(
            accountId,
            credentialVersion,
            () => Volatile.Write(ref _identity, identity));
    }

    private sealed record AuthenticatedIdentity(Guid AccountId, long CredentialVersion, byte AccessLevel);

    private static void CancelDrain(CancellationTokenSource cancellation)
    {
        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The drain already finished and its lifetime was released.
        }
    }

    private CancellationTokenSource CreateDrainDeadline(CancellationToken cancellationToken)
    {
        var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_machine.Deadline == long.MaxValue)
        {
            return linked;
        }

        var remaining = _machine.Deadline - _clock.NowMilliseconds;
        linked.CancelAfter(remaining <= 0 ? 0 : (int)Math.Min(remaining, int.MaxValue));
        return linked;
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

    private void RecordCloseReason(SessionCloseReason reason) =>
        Interlocked.CompareExchange(ref _closeReason, (int)reason, (int)SessionCloseReason.None);

    private async ValueTask FinishCloseAsync(SessionCloseReason reason, CancellationToken cancellationToken)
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
            Disconnected?.Invoke(this, reason);
        }
    }
}
