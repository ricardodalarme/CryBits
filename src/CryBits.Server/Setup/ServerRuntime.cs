using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Server.Accounts;
using CryBits.Server.Admin;
using CryBits.Server.Operations;
using CryBits.Server.Replication;
using CryBits.Server.Saving;
using CryBits.Server.Sessions;
using CryBits.Server.Ticking;
using CryBits.Server.Zones;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Setup;

/// <summary>
/// A point-in-time view of the server for health checks and the admin command.
/// </summary>
/// <param name="IsRunning">Whether the listener and session loops are running.</param>
/// <param name="IsStopping">Whether a graceful shutdown is in progress.</param>
/// <param name="ActiveSessions">The number of accepted sessions.</param>
/// <param name="ContentReady">Whether live content is published.</param>
/// <param name="SavedCharacters">The number of character snapshots written.</param>
/// <param name="FailedCharacters">The number of character snapshots that failed to write.</param>
/// <param name="ProtocolErrors">The number of protocol errors emitted since startup.</param>
/// <param name="PersistenceFailures">The number of persistence failures recorded since startup.</param>
/// <param name="FaultedSessions">The number of sessions whose process loop faulted since startup.</param>
/// <param name="Accepting">Whether the accept loop is still admitting sessions.</param>
public sealed record ServerRuntimeStatus(
    bool IsRunning,
    bool IsStopping,
    int ActiveSessions,
    bool ContentReady,
    int SavedCharacters,
    int FailedCharacters,
    long ProtocolErrors,
    long PersistenceFailures,
    int FaultedSessions,
    bool Accepting
)
{
    /// <summary>The saves that are failing now and will be retried.</summary>
    public int FailingSaves { get; init; }

    /// <summary>The number of authoritative ticks that faulted since startup.</summary>
    /// <remarks>
    /// A faulted tick is recovered by discarding and rebuilding the faulted zone (ADR-069), not a dead
    /// server (ADR-055): it degrades the health verdict and is reported here, but it does not set
    /// <see cref="IsRunning"/> or <see cref="Accepting"/>,
    /// which describe the listener and the session loops only. The value is additive so existing status
    /// construction keeps working.
    /// </remarks>
    public long TickFaults { get; init; }

    /// <summary>
    /// Whether a gameplay command decoder is bound.
    /// </summary>
    /// <remarks>
    /// The unbound decoder is the explicit transitional state: the server can authenticate and load a
    /// client, but every command frame is rejected until W5-H declares the command messages. Defaults to
    /// <see langword="true"/> so a hand-built status is not degraded by omission.
    /// </remarks>
    public bool CommandDecoderBound { get; init; } = true;

    /// <summary>The live content revision, or <see cref="ContentRevision.Empty"/> before the first publish.</summary>
    public ContentRevision ContentRevision { get; init; }

    /// <summary>The client commands accepted by ingress since startup.</summary>
    public long CommandsAccepted { get; init; }

    /// <summary>The client commands rejected by ingress since startup.</summary>
    public long CommandsRejected { get; init; }

    /// <summary>The snapshots queued for a session since startup.</summary>
    public long SnapshotsSent { get; init; }

    /// <summary>The entity records a bandwidth budget deferred since startup.</summary>
    public long SnapshotsDeferred { get; init; }

    /// <summary>The snapshots a slow client coalesced since startup.</summary>
    public long SnapshotsCoalesced { get; init; }

    /// <summary>The number of observations of a spent lifetime alias budget.</summary>
    public long AliasExhaustions { get; init; }

    /// <summary>The observers the tick currently replicates.</summary>
    public int Observers { get; init; }

    /// <summary>The keyframe requests received since startup.</summary>
    public long KeyframeRequests { get; init; }

    /// <summary>The keyframes served since startup.</summary>
    public long KeyframesServed { get; init; }

    /// <summary>The keyframe requests dropped because they named a zone the session already left.</summary>
    public long KeyframesDropped { get; init; }

    /// <summary>The tick facts the event fan-out drained from the zone batches since startup.</summary>
    /// <remarks>
    /// A fact is counted once per tick, not once per observer: how many sessions receive it depends on their
    /// area of interest. See <see cref="EventsEmitted"/> for the per-observer emissions.
    /// </remarks>
    public long EventsConsumed { get; init; }

    /// <summary>The event frames queued for a session since startup.</summary>
    public long EventsEmitted { get; init; }

    /// <summary>The facts skipped because the observer cannot resolve their subject.</summary>
    /// <remarks>
    /// A skip is the area-of-interest rule, not a fault: an event naming an entity the observer has no alias
    /// for must not be encoded (ADR-057). It is separate from <see cref="EventsDropped"/>, which is the tick
    /// batch refusing a fact before any observer sees it.
    /// </remarks>
    public long EventsSkipped { get; init; }

    /// <summary>The facts a tick batch's per-type capacity refused since startup.</summary>
    public long EventsDropped { get; init; }

    /// <summary>The observer emissions that threw since startup.</summary>
    /// <remarks>
    /// A fan-out fault does not abort the tick and does not make the process read as "not running"
    /// (ADR-055): the zone committed its tick, the other observers received their facts, and the loop keeps
    /// its cadence. The count is here so an operator can see one session's outbound lane is broken.
    /// </remarks>
    public long EventFanOutFaults { get; init; }

    /// <summary>When the last known backup was taken, or <see langword="null"/> when none is known.</summary>
    public DateTimeOffset? LastBackupAt { get; init; }

    /// <summary>The size in bytes of the last known backup, or zero.</summary>
    public long LastBackupBytes { get; init; }

    /// <summary>The path of the last known backup, or an empty string.</summary>
    public string LastBackupPath { get; init; } = string.Empty;

    /// <summary>The last backup problem, or an empty string when the last backup succeeded.</summary>
    public string LastBackupProblem { get; init; } = string.Empty;
}

/// <summary>
/// The composed server graph and its ordered lifecycle.
/// </summary>
/// <remarks>
/// <para>
/// The runtime owns the transport, sessions, world, snapshots, persistence worker, and admin service. It is the only component that starts and stops them, and it does so in the
/// documented order: stop accepting, stop ingress and drain sessions, drain snapshots, stop zones, stop
/// transport, flush persistence.
/// </para>
/// <para>
/// One failed shutdown step does not skip the rest: a session flush failure must not leave zones running
/// or a transport open.
/// </para>
/// </remarks>
public sealed class ServerRuntime : IHostedService, IAsyncDisposable
{
    private readonly IServerTransportFactory _transportFactory;
    private readonly ISessionManager _sessions;
    private readonly IWorldRuntime _world;
    private readonly ISnapshotService _snapshots;
    private readonly ICharacterPersistenceWorker _persistence;
    private readonly ServerMetrics _metrics;
    private readonly ILogger<ServerRuntime> _logger;
    private readonly ServerOptions _options;
    private readonly ITickHealth[] _tickHealth;
    private readonly ICommandMessageDecoder[] _commandDecoders;
    private readonly IServerTickHost? _tick;
    private readonly ISessionCommandIngress? _commandIngress;
    private readonly TickMetrics? _tickMetrics;
    private readonly ServerTelemetry? _telemetry;
    private readonly IBackupStatusSource? _backups;
    private readonly IServerLoginEndpoint? _loginEndpoint;
    private readonly SavedStateService? _savedStates;
    private bool _commandDecoderBound;

    private ITransportListener? _listener;
    private CancellationTokenSource? _lifetime;
    private CancellationTokenSource? _workerLifetime;
    private Task? _acceptLoop;
    private Task? _workerLoop;
    private bool _started;
    private bool _stopped;
    private bool _stopping;
    private bool _persistenceFailed;

    /// <summary>Creates the runtime.</summary>
    /// <param name="transportFactory">The inbound transport factory.</param>
    /// <param name="sessions">The session manager.</param>
    /// <param name="world">The world runtime.</param>
    /// <param name="snapshots">The snapshot service.</param>
    /// <param name="persistence">The character persistence worker.</param>
    /// <param name="admin">The admin command service.</param>
    /// <param name="metrics">The server metrics.</param>
    /// <param name="options">The server options.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <param name="tickHealth">
    /// The registered tick loops, or <see langword="null"/> when the host runs no authoritative tick. The
    /// hosted service reads them directly; the container resolves an empty sequence when nothing is
    /// registered, so the parameter never forces a tick registration.
    /// </param>
    /// <param name="commandDecoders">
    /// The registered gameplay command decoders. A host that has not bound a generated decoder still
    /// composes; the runtime reports the command channel as unavailable instead of pretending otherwise.
    /// </param>
    /// <param name="tick">
    /// The composed authoritative tick host, or <see langword="null"/> when the host runs no tick. The
    /// runtime owns its lifecycle: it starts the loop before the listener binds and stops it before the
    /// sessions drain, so no tick can snapshot a session that is closing.
    /// </param>
    /// <param name="commandIngress">
    /// The command-ingress lifecycle seam, or <see langword="null"/> when the host has no ingress. Shutdown
    /// completes it before the tick stops, so a late transport callback is refused instead of queued.
    /// </param>
    /// <param name="tickMetrics">
    /// The tick recorder the runtime disposes with the graph, or <see langword="null"/> when no tick meter is
    /// composed. Lag, catch-up, and faulted-tick instruments live on it.
    /// </param>
    /// <param name="telemetry">
    /// The optional OpenTelemetry-compatible telemetry, or <see langword="null"/> when export is off.
    /// </param>
    /// <param name="backups">
    /// The backup status source health reports through, or <see langword="null"/> when backups are not composed.
    /// </param>
    /// <param name="loginEndpoint">
    /// The TLS login listener, or <see langword="null"/> when the host runs no login endpoint.
    /// </param>
    /// <param name="savedStates">
    /// The saver of the world's state, or <see langword="null"/> when the host saves none.
    /// </param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public ServerRuntime(
        IServerTransportFactory transportFactory,
        ISessionManager sessions,
        IWorldRuntime world,
        ISnapshotService snapshots,
        ICharacterPersistenceWorker persistence,
        IAdminService admin,
        ServerMetrics metrics,
        IOptions<ServerOptions> options,
        ILogger<ServerRuntime> logger,
        TimeProvider? timeProvider = null,
        IEnumerable<ITickHealth>? tickHealth = null,
        IEnumerable<ICommandMessageDecoder>? commandDecoders = null,
        IServerTickHost? tick = null,
        ISessionCommandIngress? commandIngress = null,
        TickMetrics? tickMetrics = null,
        ServerTelemetry? telemetry = null,
        IBackupStatusSource? backups = null,
        IServerLoginEndpoint? loginEndpoint = null,
        SavedStateService? savedStates = null
    )
    {
        _transportFactory = transportFactory ?? throw new ArgumentNullException(nameof(transportFactory));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
        _persistence = persistence ?? throw new ArgumentNullException(nameof(persistence));
        Admin = admin ?? throw new ArgumentNullException(nameof(admin));
        _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _tickHealth = tickHealth is null ? [] : [.. tickHealth];
        _commandDecoders = commandDecoders is null ? [] : [.. commandDecoders];
        _tick = tick;
        _commandIngress = commandIngress;
        _tickMetrics = tickMetrics;
        _telemetry = telemetry;
        _backups = backups;
        _loginEndpoint = loginEndpoint;
        _savedStates = savedStates;

        // The unbound decoder is a placeholder, not a decoder: every command frame it sees is rejected.
        _commandDecoderBound = _commandDecoders.Any(static decoder => decoder is not UnboundCommandMessageDecoder);
    }

    /// <summary>The admin command service.</summary>
    public IAdminService Admin { get; }

    /// <summary>The bound game listener address after startup, or <see langword="null"/> before it binds.</summary>
    public TransportAddress? GameAddress => _listener?.LocalAddress;

    /// <summary>The bound TLS login address after startup, or <see langword="null"/> when login is disabled or not started.</summary>
    public TransportAddress? LoginAddress => _loginEndpoint?.LocalAddress;

    /// <summary>The login certificate SHA-256 fingerprint after startup, or <see langword="null"/>.</summary>
    public string? LoginFingerprint => _loginEndpoint?.Fingerprint;

    /// <summary>A point-in-time status view.</summary>
    /// <remarks>
    /// <para>
    /// <see cref="ServerRuntimeStatus.IsRunning"/> and <see cref="ServerRuntimeStatus.Accepting"/> describe the
    /// listener and the session loops only (ADR-055). A faulted tick does not make the process read as
    /// "not running": it is reported through <see cref="ServerRuntimeStatus.TickFaults"/> and degrades the
    /// health verdict, while the loop keeps its cadence and other zones keep simulating.
    /// </para>
    /// <para>
    /// A faulted accept loop or a failed shutdown flush does latch the runtime unhealthy: the server can no
    /// longer admit a peer or is known to have lost a durable write, which is not a degraded capability.
    /// </para>
    /// </remarks>
    public ServerRuntimeStatus Status
    {
        get
        {
            var tickFaults = 0L;

            for (var index = 0; index < _tickHealth.Length; index++)
            {
                tickFaults += _tickHealth[index].FaultedTickCount;
            }

            return new ServerRuntimeStatus(
                _started && !_stopping && !_sessions.HasFaulted && !_persistenceFailed,
                _stopping,
                _sessions.Count,
                _world.IsContentReady,
                _persistence.SavedCount,
                _persistence.FailedCount,
                _metrics.ProtocolErrorCount,
                _metrics.PersistenceFailureCount,
                _sessions.FaultedSessions,
                _started && !_stopping && !_sessions.HasFaulted
            )
            {
                TickFaults = tickFaults,
                FailingSaves = _persistence.FailingCount + (_savedStates?.IsFailing == true ? 1 : 0),
                CommandDecoderBound = _commandDecoderBound,
                ContentRevision = _world.ContentRevision,
                CommandsAccepted = _metrics.CommandsAcceptedCount,
                CommandsRejected = _metrics.CommandsRejectedCount,
                SnapshotsSent = _metrics.SnapshotsSentCount,
                SnapshotsDeferred = _metrics.SnapshotsDeferredCount,
                SnapshotsCoalesced = _metrics.SnapshotsCoalescedCount,
                AliasExhaustions = _metrics.AliasExhaustionCount,
                Observers = _tick?.ObserverCount ?? 0,
                KeyframeRequests = _metrics.KeyframeRequestCount,
                KeyframesServed = _metrics.KeyframeServedCount,
                KeyframesDropped = _metrics.KeyframeDroppedCount,
                EventsConsumed = _metrics.EventsConsumedCount,
                EventsEmitted = _metrics.EventsEmittedCount,
                EventsSkipped = _metrics.EventsSkippedCount,
                EventsDropped = _metrics.EventsDroppedCount,
                EventFanOutFaults = _metrics.EventFanOutFaultCount,
                LastBackupAt = _backups?.Snapshot.LastBackupAt,
                LastBackupBytes = _backups?.Snapshot.LastBackupBytes ?? 0,
                LastBackupPath = _backups?.Snapshot.LastBackupPath ?? string.Empty,
                LastBackupProblem = _backups?.Snapshot.LastBackupProblem ?? string.Empty,
            };
        }
    }

    /// <summary>Starts the persistence worker, tick loop, transport, and accept loop.</summary>
    /// <param name="cancellationToken">Cancels startup.</param>
    /// <returns>A task that completes when the graph is running.</returns>
    /// <exception cref="InvalidOperationException">The runtime was already stopped; a runtime is single-use.</exception>
    /// <remarks>
    /// <para>
    /// The order is the reverse of shutdown where it matters: the persistence worker accepts snapshots before the tick can produce one, and the tick
    /// loop runs before the listener admits a session. A transport failure stops everything already started,
    /// so a failed startup never leaves a tick loop behind.
    /// </para>
    /// <para>
    /// A stopped runtime cannot start again: its persistence boundary is sealed, its tick host released its
    /// zones, and the world runtime cleared them. The guard runs before anything is started, so a refused
    /// restart leaves no half-started worker or loop behind. A startup that failed to bind the
    /// listener is terminal for the same reason: the graph it already started was torn down.
    /// </para>
    /// </remarks>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_started)
        {
            return;
        }

        if (_stopped)
        {
            throw new InvalidOperationException(
                "The server runtime is single-use: it was stopped, and its persistence boundary, tick host, and zones were released. Compose a fresh runtime to start the server again."
            );
        }

        using var startActivity = _telemetry?.StartRuntimeActivity("start");

        // A host must not discover at the first client command that the command channel was never bound.
        _commandDecoderBound = _commandDecoders.Any(static decoder => decoder is not UnboundCommandMessageDecoder);

        if (!_commandDecoderBound)
        {
            _logger.LogWarning(
                "No gameplay command decoder is bound; the server will reject every command frame as an unknown message. Compose every frame except authentication and selection as unavailable."
            );
        }

        _workerLifetime = new CancellationTokenSource();
        _workerLoop = _persistence.RunAsync(_workerLifetime.Token);

        if (_tick is not null)
        {
            await _tick.StartAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            _listener = await _transportFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
            if (_loginEndpoint is not null)
            {
                await _loginEndpoint
                    .StartAsync(ResolvePublicGameEndpoint(_listener.LocalAddress), cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch
        {
            // The pieces already started are torn down, and the runtime joins the tick host in being
            // single-use: a half-started graph that lost its listener cannot be restarted safely.
            _stopped = true;
            if (_loginEndpoint is not null)
            {
                await _loginEndpoint.DisposeAsync().ConfigureAwait(false);
            }

            if (_listener is not null)
            {
                await _listener.DisposeAsync().ConfigureAwait(false);
                _listener = null;
            }

            await StopStartedGraphAsync().ConfigureAwait(false);
            throw;
        }

        _lifetime = new CancellationTokenSource();
        _acceptLoop = _sessions.RunAsync(_listener, _lifetime.Token);
        _started = true;
        _telemetry?.RecordRuntimeStarted();
    }

    /// <summary>Runs the ordered graceful shutdown.</summary>
    /// <param name="cancellationToken">Cancels shutdown after the configured timeout.</param>
    /// <returns>A task that completes when every step has run.</returns>
    /// <remarks>
    /// <para>The contract, in this order and no other:</para>
    /// <list type="number">
    /// <item><description>stop accepting new sessions;</description></item>
    /// <item><description>complete command ingress, so a late transport callback is refused, not queued;</description></item>
    /// <item><description>stop the authoritative tick loop, so no tick can observe a closing session;</description></item>
    /// <item><description>drain every session, then release its observer, builder ledger, and character binding;</description></item>
    /// <item><description>drain the snapshot seam;</description></item>
    /// <item><description>flush character persistence and mark the runtime unhealthy when the flush is incomplete;</description></item>
    /// <item><description>stop the zones;</description></item>
    /// <item><description>dispose the transport.</description></item>
    /// </list>
    /// <para>
    /// A failed step does not skip the rest: a session flush failure must not leave a zone running, a
    /// content subscription open, or a transport bound.
    /// </para>
    /// </remarks>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (!_started)
        {
            return;
        }

        _started = false;
        _stopped = true;
        _stopping = true;
        using var stopActivity = _telemetry?.StartRuntimeActivity("stop");
        var timeout = TimeSpan.FromSeconds(_options.ShutdownTimeoutSeconds);

        if (_loginEndpoint is not null)
        {
            await RunStepAsync("stop login", () => _loginEndpoint.StopAsync(cancellationToken), cancellationToken)
                .ConfigureAwait(false);
        }

        await RunStepAsync("stop accepting", () => _sessions.StopAcceptingAsync().AsTask(), cancellationToken)
            .ConfigureAwait(false);

        if (_commandIngress is not null)
        {
            await RunStepAsync(
                    "stop ingress",
                    () =>
                    {
                        _commandIngress.Complete();
                        return Task.CompletedTask;
                    },
                    cancellationToken
                )
                .ConfigureAwait(false);
        }

        if (_tick is not null)
        {
            await RunStepAsync("stop tick", () => _tick.StopAsync(cancellationToken), cancellationToken)
                .ConfigureAwait(false);
        }

        await RunStepAsync(
                "drain sessions",
                async () =>
                {
                    await _sessions.StopIngressAsync(timeout, cancellationToken).ConfigureAwait(false);

                    if (_tick is not null)
                    {
                        await _tick.ReleaseSessionsAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        await RunStepAsync(
                "drain snapshots",
                () => _snapshots.DrainAsync(cancellationToken).AsTask(),
                cancellationToken
            )
            .ConfigureAwait(false);

        if (_tick is not null)
        {
            await RunStepAsync(
                    "flush persistence",
                    async () =>
                    {
                        try
                        {
                            var flushed = await _tick
                                .FlushPersistenceAsync(timeout, cancellationToken)
                                .ConfigureAwait(false);
                            if (!flushed)
                            {
                                MarkPersistenceFailed(
                                    FormattableString.Invariant(
                                        $"The persistence boundary did not flush every character snapshot within {timeout}."
                                    )
                                );
                            }
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                        {
                            MarkPersistenceFailed(
                                "The persistence flush was cancelled before every character snapshot was written."
                            );
                        }
                        catch (Exception exception) when (exception is not OutOfMemoryException)
                        {
                            MarkPersistenceFailed(exception, "The persistence flush threw during shutdown.");
                        }
                    },
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        else
        {
            await RunStepAsync(
                    "flush persistence",
                    async () =>
                    {
                        try
                        {
                            var flushed = await _persistence
                                .FlushAsync(timeout, cancellationToken)
                                .ConfigureAwait(false);
                            if (!flushed)
                            {
                                MarkPersistenceFailed(
                                    FormattableString.Invariant(
                                        $"The persistence worker did not flush every character snapshot within {timeout}."
                                    )
                                );
                            }
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                        {
                            MarkPersistenceFailed(
                                "The persistence flush was cancelled before every character snapshot was written."
                            );
                        }
                        catch (Exception exception) when (exception is not OutOfMemoryException)
                        {
                            MarkPersistenceFailed(exception, "The persistence flush threw during shutdown.");
                        }
                    },
                    cancellationToken
                )
                .ConfigureAwait(false);
        }

        await RunStepAsync("stop zones", () => _world.StopAsync(cancellationToken).AsTask(), cancellationToken)
            .ConfigureAwait(false);

        if (_listener is not null)
        {
            await RunStepAsync("stop transport", () => _listener.DisposeAsync().AsTask(), cancellationToken)
                .ConfigureAwait(false);
            _listener = null;
        }

        if (_workerLifetime is { } workerLifetime)
        {
            await workerLifetime.CancelAsync().ConfigureAwait(false);
        }
        await ObserveBackgroundTaskAsync(_workerLoop, "persistence worker").ConfigureAwait(false);
        _workerLoop = null;

        if (_lifetime is { } lifetime)
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
        }
        await ObserveBackgroundTaskAsync(_acceptLoop, "session accept").ConfigureAwait(false);
        _acceptLoop = null;

        _stopping = false;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        if (_loginEndpoint is not null)
        {
            await _loginEndpoint.DisposeAsync().ConfigureAwait(false);
        }

        _lifetime?.Dispose();
        _workerLifetime?.Dispose();
        _tickMetrics?.Dispose();
        _metrics.Dispose();
    }

    /// <summary>Stops everything a failed startup already started.</summary>
    /// <returns>A task that completes when the started pieces are stopped.</returns>
    /// <remarks>
    /// A failure to bind the listener must not leave the content subscription open or the tick loop running.
    /// Every stop is attempted; one failing stop never masks the startup failure the caller is about to see.
    /// </remarks>
    private async Task StopStartedGraphAsync()
    {
        if (_tick is not null)
        {
            await RunStepAsync("stop tick", () => _tick.StopAsync(CancellationToken.None), CancellationToken.None)
                .ConfigureAwait(false);
            await RunStepAsync(
                    "release sessions",
                    () => _tick.ReleaseSessionsAsync(CancellationToken.None).AsTask(),
                    CancellationToken.None
                )
                .ConfigureAwait(false);
        }

        if (_workerLifetime is { } workerLifetime)
        {
            await workerLifetime.CancelAsync().ConfigureAwait(false);
        }
        await ObserveBackgroundTaskAsync(_workerLoop, "persistence worker").ConfigureAwait(false);
        _workerLoop = null;
        _workerLifetime?.Dispose();
        _workerLifetime = null;
    }

    private TransportAddress ResolvePublicGameEndpoint(TransportAddress listenerAddress)
    {
        var host = _options.Network.EffectivePublicGameHost;
        var port = _options.Network.PublicGamePort != 0 ? _options.Network.PublicGamePort : listenerAddress.Port;
        return new TransportAddress(host, port);
    }

    private async Task RunStepAsync(string name, Func<Task> step, CancellationToken cancellationToken)
    {
        try
        {
            await step().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Shutdown step {ShutdownStep} was cancelled.", name);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(exception, "Shutdown step {ShutdownStep} failed.", name);
        }
    }

    private void MarkPersistenceFailed(string message)
    {
        _persistenceFailed = true;
        _metrics.PersistenceFailure();
        _logger.LogError("{PersistenceFailure}", message);
    }

    private void MarkPersistenceFailed(Exception exception, string message)
    {
        _persistenceFailed = true;
        _metrics.PersistenceFailure();
        _logger.LogError(exception, "{PersistenceFailure}", message);
    }

    private async Task ObserveBackgroundTaskAsync(Task? task, string name)
    {
        if (task is null)
        {
            return;
        }

        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Cancellation is the requested stop.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(exception, "The {BackgroundTask} faulted during shutdown.", name);
        }
    }
}
