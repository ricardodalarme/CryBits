using System.Buffers;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Server.Metrics;
using CryBits.Server.Options;
using CryBits.Server.Saving;
using CryBits.Server.Sessions.Commands;
using CryBits.Server.Sessions.Drain;
using CryBits.Server.Sessions.Handshake;
using CryBits.Server.Zones;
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
    private readonly ISessionCommandSink _commands;

    private readonly ILogger<SessionActor> _logger;

    private readonly ISessionHandshake? _handshake;

    private readonly SessionInbox _inbox;

    private readonly SessionStateMachine _machine;

    private readonly SessionCloser _closer;
    private readonly SessionEntry _entry;
    private readonly SessionDrain _drain;
    private readonly SessionAdminChannel _admin;
    private readonly SemaphoreSlim _processGate = new(1, 1);

    private readonly SemaphoreSlim _readGate = new(1, 1);
    private readonly Lock _mapGate = new();
    private int _clientHelloReceived;

    private int _abortReason;

    private int _faulted;

    private uint _commandSequence;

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
    /// <param name="adminCommands">What runs staff commands, or <see langword="null"/> when unavailable.</param>
    /// <param name="ingressOptions">
    /// The per-session ingress budget the administrative frame guard applies, or <see langword="null"/> for
    /// the same defaults <see cref="ServerIngress"/> uses.
    /// </param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="inboxCapacity"/> is not positive.</exception>
    // One session owns its transport, drain and handshake seams; they are passed once at creation.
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
        IStaffCommands? adminCommands = null,
        ServerIngressOptions? ingressOptions = null
    )
    {
        if (id.IsEmpty)
        {
            throw new ArgumentException("A session identity must not be empty.", nameof(id));
        }

        Id = id;
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        Frames = frames ?? throw new ArgumentNullException(nameof(frames));
        ArgumentNullException.ThrowIfNull(drainSteps);
        _commands = commands ?? throw new ArgumentNullException(nameof(commands));
        ArgumentNullException.ThrowIfNull(entryGate);
        _logger = logger ?? NullLogger<SessionActor>.Instance;
        Snapshots = snapshots;
        _handshake = handshake;
        RemoteAddress = remoteAddress;
        _inbox = new SessionInbox(inboxCapacity);
        _machine = new SessionStateMachine(timeouts ?? throw new ArgumentNullException(nameof(timeouts)));
        _closer = new SessionCloser(id, clock, frames, _logger, metrics, handshake, _inbox, _machine, reason =>
            Disconnected?.Invoke(this, reason)
        );
        _entry = new SessionEntry(
            id,
            clock,
            frames,
            entryGate,
            _logger,
            handshake,
            spawnRequests,
            accountGate,
            _machine,
            _closer,
            Observer
        );
        _drain = new SessionDrain(
            id,
            clock,
            drainSteps,
            _logger,
            _inbox,
            _machine,
            _closer,
            _entry,
            Observer,
            _processGate,
            _readGate
        );
        _admin = new SessionAdminChannel(
            id,
            clock,
            frames,
            _logger,
            metrics,
            adminCommands,
            ingressOptions ?? new ServerIngressOptions()
        );
    }

    /// <summary>The session identity.</summary>
    public SessionId Id { get; }

    /// <summary>The normalized peer address, or <see langword="null"/> when the transport did not report one.</summary>
    public string? RemoteAddress { get; }

    /// <summary>The current lifecycle state.</summary>
    public SessionState State => _machine.State;

    /// <summary>The observer state, including aliases and acknowledged sequences.</summary>
    public ObserverState Observer { get; } = new();

    /// <summary>The authenticated account, or <see cref="Guid.Empty"/> before login.</summary>
    public Guid AccountId => _entry.AccountId;

    /// <summary>
    /// The account version the session authenticated against, or -1 before login.
    /// </summary>
    /// <remarks>
    /// The version is published atomically with <see cref="AccountId"/> so a credential change can tell an
    /// older session apart from one established with the new credentials.
    /// </remarks>
    public long CredentialVersion => _entry.CredentialVersion;

    /// <summary>The selected character, or <see cref="Guid.Empty"/> before selection.</summary>
    public Guid CharacterId => _entry.CharacterId;

    /// <summary>The account access level published at login, or zero before login.</summary>
    public byte AccessLevel => _entry.AccessLevel;

    /// <summary>The zone-local handle of the spawned character, or <see cref="EntityHandle.None"/> before zone entry.</summary>
    public EntityHandle SpawnHandle => _entry.SpawnHandle;

    /// <summary>The loaded character snapshot, or <see langword="null"/> before load.</summary>
    public SessionCharacter? Character => _entry.Character;

    /// <summary>The map of the character at the last tick boundary, or <see cref="MapId.Empty"/> before one.</summary>
    public MapId CurrentMap
    {
        get
        {
            lock (_mapGate)
            {
                return field;
            }
        }
        private set;
    }

    /// <summary>Records the map the replication step read for this session at a tick boundary.</summary>
    /// <param name="map">The character's current map.</param>
    internal void SetCurrentMap(MapId map)
    {
        lock (_mapGate)
        {
            CurrentMap = map;
        }
    }

    /// <summary>
    /// Why the session closed. It is set before <see cref="State"/> reads <see cref="SessionState.Closed"/>,
    /// so a closed session never reports <see cref="SessionCloseReason.None"/>.
    /// </summary>
    public SessionCloseReason CloseReason => _closer.CloseReason;

    /// <summary>Returns whether <see cref="Disconnected"/> has fired.</summary>
    public bool HasDisconnected => _closer.HasDisconnected;

    /// <summary>
    /// Whether the session is on its way out, as when the server stops or reloads. What its client still sends
    /// is dropped without being reported as a fault.
    /// </summary>
    public bool IsLeaving =>
        AbortReason != SessionCloseReason.None || State is SessionState.Draining or SessionState.Closed;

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
    public ISessionFrames Frames { get; }

    /// <summary>
    /// The unframed snapshot-channel seam, or <see langword="null"/> when the host replicates nothing.
    /// </summary>
    /// <remarks>
    /// One snapshot is one complete unframed payload (ADR-039a), so it cannot travel through
    /// <see cref="Frames"/>. The transport keeps at most one pending snapshot per session, which is what
    /// lets the tick queue a payload without ever waiting for the client.
    /// </remarks>
    public ISessionTransport? Snapshots { get; }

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
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(spawn);

        await _processGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (
                State is not (SessionState.LoadingContent or SessionState.EnteringZone)
                || _drain.HasRun
                || _entry.Character is not null
            )
            {
                return false;
            }

            _entry.CharacterId = spawn.CharacterId;
            _entry.Character = new SessionCharacter(spawn);
            Observer.EnterZone(spawn.State.Zone);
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
        Persistence.Records.CharacterState state,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(state);

        await _processGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = _entry.Character;
            if (current is null || State == SessionState.Closed || _drain.HasRun)
            {
                return false;
            }

            _entry.Character = current with
            {
                Spawn = current.Spawn with
                {
                    Record = current.Record.WithState(
                        state,
                        current.Record.ContentRevision,
                        current.Record.UpdatedAt,
                        state.LastSeenAt
                    ),
                },
            };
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
            await RunPendingDrainAsync().ConfigureAwait(false);
            return State == SessionState.Closed ? SessionProcessResult.Closed : SessionProcessResult.Empty;
        }

        var result = await ProcessOneAsync(message, cancellationToken).ConfigureAwait(false);
        await RunPendingDrainAsync().ConfigureAwait(false);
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
                if (
                    AbortReason == SessionCloseReason.None
                    && State is not (SessionState.Draining or SessionState.Closed)
                )
                {
                    await ProcessAsync(message, cancellationToken).ConfigureAwait(false);
                    processed++;
                }
            }
            finally
            {
                _processGate.Release();
            }

            await RunPendingDrainAsync().ConfigureAwait(false);
            if (State == SessionState.Closed)
            {
                return processed;
            }
        }

        await RunPendingDrainAsync().ConfigureAwait(false);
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
                    var outcome = _handshake.CheckDeadline(_clock.NowMilliseconds);
                    if (outcome is not SessionHandshakeOutcome.None)
                    {
                        await _entry.ApplyHandshakeOutcomeAsync(outcome, cancellationToken).ConfigureAwait(false);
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
                await RunPendingDrainAsync().ConfigureAwait(false);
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
    public ValueTask DrainAsync(SessionCloseReason reason, CancellationToken cancellationToken = default) =>
        _drain.DrainAsync(reason, cancellationToken);

    /// <summary>Waits for the drain to finish.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>A task that completes when the session is closed.</returns>
    public ValueTask WaitForDrainAsync(CancellationToken cancellationToken = default) =>
        _drain.WaitForDrainAsync(cancellationToken);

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
        _drain.Dispose();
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
        CancellationToken cancellationToken
    )
    {
        await _processGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (State is SessionState.Draining or SessionState.Closed || AbortReason != SessionCloseReason.None)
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
                await _closer.ApplyAsync(SessionTrigger.TransportAccepted, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.ClientHelloReceived:
                if (Interlocked.Exchange(ref _clientHelloReceived, 1) != 0)
                {
                    await _closer
                        .CloseLocalAsync(
                            SessionCloseReason.ProtocolViolation,
                            sendProtocolError: true,
                            ProtocolErrorCode.InvalidState,
                            "The client opened the handshake more than once.",
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    break;
                }

                if (State == SessionState.Connecting)
                {
                    await _closer.ApplyAsync(SessionTrigger.TransportAccepted, cancellationToken).ConfigureAwait(false);
                }

                break;

            case SessionMessage.AuthenticationStarted:
                await _closer.ApplyAsync(SessionTrigger.AuthenticationStarted, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.AuthenticationSucceeded succeeded:
                if (!_entry.TryPublishIdentity(succeeded.AccountId, succeeded.CredentialVersion, succeeded.AccessLevel))
                {
                    await _closer
                        .CloseLocalAsync(
                            SessionCloseReason.AccountSecurityChanged,
                            sendProtocolError: false,
                            ProtocolErrorCode.None,
                            string.Empty,
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    break;
                }

                await _closer
                    .ApplyAsync(SessionTrigger.AuthenticationSucceeded, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case SessionMessage.AuthenticationFailed:
                await _entry.HandleAuthenticationFailedAsync(cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.CharacterSelectionStarted:
                await _closer
                    .ApplyAsync(SessionTrigger.CharacterSelectionStarted, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case SessionMessage.CharacterSelected selected:
                _entry.CharacterId = selected.CharacterId;
                await _closer.ApplyAsync(SessionTrigger.CharacterSelected, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.ContentLoaded:
                await _closer.ApplyAsync(SessionTrigger.ContentLoadCompleted, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.ZoneReadyReceived ready:
                await _entry.HandleZoneReadyAsync(ready.Ready.ZoneId, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.ZoneEntered:
                await _closer.ApplyAsync(SessionTrigger.ZoneEntered, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.CharacterSpawned spawned:
                await _entry.HandleCharacterSpawnedAsync(spawned, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.CharacterSpawnFailed failed:
                await _entry.HandleCharacterSpawnFailedAsync(failed, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.CommandPayload command:
                await HandleCommandAsync(command, cancellationToken).ConfigureAwait(false);
                break;

            case SessionMessage.SnapshotAcknowledged acknowledged:
                HandleSnapshotAcknowledged(acknowledged);
                break;

            case SessionMessage.PeerProtocolError peer:
                HandlePeerProtocolError(peer.Error);
                _closer.RequestPendingDrain(SessionCloseReason.PeerProtocolError);
                break;

            case SessionMessage.Disconnect disconnect:
                _closer.RequestPendingDrain(disconnect.Reason);
                break;

            case SessionMessage.TransportClosed:
                _closer.RequestPendingDrain(SessionCloseReason.TransportClosed);
                break;

            case SessionMessage.BeginDrain drain:
                _closer.RequestPendingDrain(drain.Reason);
                break;

            default:
                await _closer
                    .CloseLocalAsync(
                        SessionCloseReason.ProtocolViolation,
                        sendProtocolError: true,
                        ProtocolErrorCode.InvalidState,
                        "The session received an unhandled message type.",
                        cancellationToken
                    )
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
        _ = Observer.TryAcknowledge(acknowledged.SnapshotSequence, acknowledged.InputSequence, acknowledged.Zone);
    }

    private async ValueTask HandleCommandAsync(
        SessionMessage.CommandPayload payload,
        CancellationToken cancellationToken
    )
    {
        if (_handshake is not null && ShouldRouteToHandshake(payload))
        {
            var outcome = await _handshake
                .ReceiveAsync(payload.Channel, payload.Payload, cancellationToken)
                .ConfigureAwait(false);
            await _entry.ApplyHandshakeOutcomeAsync(outcome, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (
            State == SessionState.Active
            && payload.Channel == ChannelKind.Control
            && await _admin
                .TryHandleAsync(
                    payload.Payload,
                    AccountId,
                    AccessLevel,
                    () => _machine.Touch(_clock.NowMilliseconds),
                    cancellationToken
                )
                .ConfigureAwait(false)
        )
        {
            return;
        }

        if (IsLeaving)
        {
            return;
        }

        if (State != SessionState.Active)
        {
            _logger.LogWarning(
                "Session {SessionId} sent a command in state {State}; closing as a local invariant failure.",
                Id,
                State
            );

            await _closer
                .CloseLocalAsync(
                    SessionCloseReason.NotReady,
                    sendProtocolError: false,
                    ProtocolErrorCode.InvalidState,
                    "",
                    cancellationToken
                )
                .ConfigureAwait(false);
            return;
        }

        _machine.Touch(_clock.NowMilliseconds);

        var command = new SessionCommand(
            Id,
            payload.Channel,
            unchecked(Interlocked.Increment(ref _commandSequence) - 1),
            payload.Payload
        );

        if (!_commands.TryEnqueue(command))
        {
            _logger.LogWarning("Command ingress refused a command from session {SessionId}; draining as overload.", Id);

            // Overload is not a protocol violation: drain so the character snapshot and party leave
            // still run before the transport closes.
            _closer.RequestPendingDrain(SessionCloseReason.InternalError);
        }
    }

    private bool ShouldRouteToHandshake(SessionMessage.CommandPayload payload)
    {
        if (
            State
            is SessionState.Connecting
                or SessionState.Authenticating
                or SessionState.Authenticated
                or SessionState.SelectingCharacter
                or SessionState.LoadingContent
                or SessionState.EnteringZone
        )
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

        return frame.Header.MessageId
            is MessageIds.ClientHello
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

    private void HandlePeerProtocolError(ProtocolError message)
    {
        var rejection = ProtocolRejection.FromMessage(message);
        _logger.LogWarning(
            "Session {SessionId} was closed by a peer protocol error with code {Code}.",
            Id,
            (ushort)rejection.Code
        );
    }

    private async ValueTask RunPendingDrainAsync()
    {
        var pending = _closer.TakePendingDrain();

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
}
