using CryBits.Core.Ids;
using CryBits.Net.Abstractions;
using CryBits.Server.Admin;
using CryBits.Server.Content;
using CryBits.Server.Ingress;
using CryBits.Server.Observability;
using CryBits.Server.Options;
using CryBits.Server.Persistence;
using CryBits.Server.Sessions;
using CryBits.Server.Ticking;
using CryBits.Server.Snapshots;
using CryBits.Server.World;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Composition;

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
    bool Accepting)
{
    /// <summary>The number of authoritative ticks that faulted since startup.</summary>
    /// <remarks>
    /// A tick that faults on every iteration must not leave the process reading as healthy. The value is
    /// additive so existing status construction keeps working; <see cref="IsRunning"/> already folds the
    /// latch in when the runtime produced the status.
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

    /// <summary>
    /// Whether the content agent is degraded: the last activation attempt failed and the previous
    /// revision stays live.
    /// </summary>
    public bool ContentDegraded { get; init; }

    /// <summary>The number of failed content activation attempts since startup.</summary>
    public long ContentActivationFailures { get; init; }
}

/// <summary>
/// The composed server graph and its ordered lifecycle.
/// </summary>
/// <remarks>
/// <para>
/// The runtime owns the transport, sessions, world, snapshots, persistence worker, optional content
/// agent, and admin service. It is the only component that starts and stops them, and it does so in the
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
    private readonly IAdminService _admin;
    private readonly ServerMetrics _metrics;
    private readonly IReadOnlyList<IContentAgent> _contentAgents;
    private readonly ILogger<ServerRuntime> _logger;
    private readonly ServerOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ITickHealth[] _tickHealth;
    private readonly ICommandMessageDecoder[] _commandDecoders;
    private bool _commandDecoderBound;

    private ITransportListener? _listener;
    private IContentAgent? _contentAgent;
    private CancellationTokenSource? _lifetime;
    private CancellationTokenSource? _workerLifetime;
    private Task? _acceptLoop;
    private Task? _workerLoop;
    private bool _started;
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
    /// <param name="contentAgents">The registered content agents; empty until W7-G registers one.</param>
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
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public ServerRuntime(
        IServerTransportFactory transportFactory,
        ISessionManager sessions,
        IWorldRuntime world,
        ISnapshotService snapshots,
        ICharacterPersistenceWorker persistence,
        IAdminService admin,
        ServerMetrics metrics,
        IEnumerable<IContentAgent> contentAgents,
        IOptions<ServerOptions> options,
        ILogger<ServerRuntime> logger,
        TimeProvider? timeProvider = null,
        IEnumerable<ITickHealth>? tickHealth = null,
        IEnumerable<ICommandMessageDecoder>? commandDecoders = null)
    {
        _transportFactory = transportFactory ?? throw new ArgumentNullException(nameof(transportFactory));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
        _persistence = persistence ?? throw new ArgumentNullException(nameof(persistence));
        _admin = admin ?? throw new ArgumentNullException(nameof(admin));
        _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));
        _contentAgents = (contentAgents ?? throw new ArgumentNullException(nameof(contentAgents))).ToArray();
        _contentAgent = _contentAgents.FirstOrDefault();
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _tickHealth = tickHealth is null ? [] : [.. tickHealth];
        _commandDecoders = commandDecoders is null ? [] : [.. commandDecoders];

        // The unbound decoder is a placeholder, not a decoder: every command frame it sees is rejected.
        _commandDecoderBound = _commandDecoders.Any(static decoder => decoder is not UnboundCommandMessageDecoder);
    }

    /// <summary>The admin command service.</summary>
    public IAdminService Admin => _admin;

    /// <summary>The optional content agent seam.</summary>
    public IContentAgent? ContentAgent => _contentAgent;

    /// <summary>A point-in-time status view.</summary>
    /// <remarks>
    /// A faulted tick loop is latched into the running flag as well as reported through
    /// <see cref="ServerRuntimeStatus.TickFaults"/>, so health evaluation cannot report a healthy server
    /// whose world stopped ticking.
    /// </remarks>
    public ServerRuntimeStatus Status
    {
        get
        {
            var tickFaults = 0L;
            var tickFaulted = false;

            for (var index = 0; index < _tickHealth.Length; index++)
            {
                tickFaults += _tickHealth[index].FaultedTickCount;

                if (_tickHealth[index].HasFaulted)
                {
                    tickFaulted = true;
                }
            }

            var contentHealth = (_contentAgent as IContentAgentHealth)?.Health;

            return new ServerRuntimeStatus(
                _started && !_stopping && !_sessions.HasFaulted && !_persistenceFailed && !tickFaulted,
                _stopping,
                _sessions.Count,
                _world.IsContentReady,
                _persistence.SavedCount,
                _persistence.FailedCount,
                _metrics.ProtocolErrorCount,
                _metrics.PersistenceFailureCount,
                _sessions.FaultedSessions,
                _started && !_stopping && !_sessions.HasFaulted && !tickFaulted)
            {
                TickFaults = tickFaults,
                CommandDecoderBound = _commandDecoderBound,
                ContentRevision = _world.ContentRevision,
                ContentDegraded = contentHealth?.IsDegraded ?? false,
                ContentActivationFailures = contentHealth?.FailureCount ?? 0,
            };
        }
    }

    /// <summary>Starts the content agent, persistence worker, transport, and accept loop.</summary>
    /// <param name="cancellationToken">Cancels startup.</param>
    /// <returns>A task that completes when the graph is running.</returns>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_started)
        {
            return;
        }

        // A host must not discover at the first client command that the command channel was never bound.
        // The unbound decoder is the documented transitional state until W5-H declares the command
        // messages; once a generated decoder exists, registering it clears the warning and readiness.
        _commandDecoderBound = _commandDecoders.Any(static decoder => decoder is not UnboundCommandMessageDecoder);

        if (!_commandDecoderBound)
        {
            _logger.LogWarning(
                "No gameplay command decoder is bound; the server will reject every command frame as an unknown message until W5-H declares the command messages. Compose every frame except authentication and selection as unavailable.");
        }

        if (_contentAgent is not null)
        {
            await _contentAgent.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        else if (!string.IsNullOrWhiteSpace(_options.ContentServiceEndpoint))
        {
            // A configured endpoint without a registered agent must not read as ready.
            _logger.LogWarning(
                "ContentServiceEndpoint is configured but no IContentAgent is registered; zone entry will stay closed.");
        }

        _workerLifetime = new CancellationTokenSource();
        _workerLoop = _persistence.RunAsync(_workerLifetime.Token);

        try
        {
            _listener = await _transportFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _workerLifetime.Cancel();
            await ObserveBackgroundTaskAsync(_workerLoop, "persistence worker").ConfigureAwait(false);
            _workerLoop = null;
            _workerLifetime.Dispose();
            _workerLifetime = null;

            if (_contentAgent is not null)
            {
                await _contentAgent.StopAsync(CancellationToken.None).ConfigureAwait(false);
            }

            throw;
        }

        _lifetime = new CancellationTokenSource();
        _acceptLoop = _sessions.RunAsync(_listener, _lifetime.Token);
        _started = true;
    }

    /// <summary>Runs the ordered graceful shutdown.</summary>
    /// <param name="cancellationToken">Cancels shutdown after the configured timeout.</param>
    /// <returns>A task that completes when every step has run.</returns>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (!_started)
        {
            return;
        }

        _started = false;
        _stopping = true;
        var timeout = TimeSpan.FromSeconds(_options.ShutdownTimeoutSeconds);

        await RunStepAsync("stop accepting", () => _sessions.StopAcceptingAsync().AsTask(), cancellationToken)
            .ConfigureAwait(false);
        await RunStepAsync("stop ingress", () => _sessions.StopIngressAsync(timeout, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        await RunStepAsync("drain snapshots", () => _snapshots.DrainAsync(cancellationToken).AsTask(), cancellationToken)
            .ConfigureAwait(false);
        await RunStepAsync("stop zones", () => _world.StopAsync(cancellationToken).AsTask(), cancellationToken)
            .ConfigureAwait(false);

        if (_listener is not null)
        {
            await RunStepAsync(
                    "stop transport",
                    () => _listener.DisposeAsync().AsTask(),
                    cancellationToken)
                .ConfigureAwait(false);
            _listener = null;
        }

        if (_contentAgent is not null)
        {
            await RunStepAsync(
                    "stop content agent",
                    () => _contentAgent.StopAsync(cancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }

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
                                "The persistence worker did not flush every character snapshot within {Timeout}.",
                                timeout);
                        }
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        MarkPersistenceFailed(
                            "The persistence flush was cancelled before every character snapshot was written.");
                    }
                    catch (Exception exception) when (exception is not OutOfMemoryException)
                    {
                        MarkPersistenceFailed(exception, "The persistence flush threw during shutdown.");
                    }
                },
                cancellationToken)
            .ConfigureAwait(false);

        _workerLifetime?.Cancel();
        await ObserveBackgroundTaskAsync(_workerLoop, "persistence worker").ConfigureAwait(false);
        _workerLoop = null;

        _lifetime?.Cancel();
        await ObserveBackgroundTaskAsync(_acceptLoop, "session accept").ConfigureAwait(false);
        _acceptLoop = null;

        _stopping = false;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _lifetime?.Dispose();
        _workerLifetime?.Dispose();
        _metrics.Dispose();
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

    private void MarkPersistenceFailed(string message, params object?[] args)
    {
        _persistenceFailed = true;
        _metrics.PersistenceFailure();
        _logger.LogError(message, args);
    }

    private void MarkPersistenceFailed(Exception exception, string message)
    {
        _persistenceFailed = true;
        _metrics.PersistenceFailure();
        _logger.LogError(exception, message);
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
