using CryBits.Net.Abstractions;
using CryBits.Server.Admin;
using CryBits.Server.Content;
using CryBits.Server.Observability;
using CryBits.Server.Options;
using CryBits.Server.Persistence;
using CryBits.Server.Sessions;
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
    bool Accepting);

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
        TimeProvider? timeProvider = null)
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
    }

    /// <summary>The admin command service.</summary>
    public IAdminService Admin => _admin;

    /// <summary>The optional content agent seam.</summary>
    public IContentAgent? ContentAgent => _contentAgent;

    /// <summary>A point-in-time status view.</summary>
    public ServerRuntimeStatus Status => new(
        _started && !_stopping && !_sessions.HasFaulted && !_persistenceFailed,
        _stopping,
        _sessions.Count,
        _world.IsContentReady,
        _persistence.SavedCount,
        _persistence.FailedCount,
        _metrics.ProtocolErrorCount,
        _metrics.PersistenceFailureCount,
        _sessions.FaultedSessions,
        _started && !_stopping && !_sessions.HasFaulted);

    /// <summary>Starts the content agent, persistence worker, transport, and accept loop.</summary>
    /// <param name="cancellationToken">Cancels startup.</param>
    /// <returns>A task that completes when the graph is running.</returns>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_started)
        {
            return;
        }

        if (_contentAgent is not null)
        {
            await _contentAgent.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        else if (!string.IsNullOrWhiteSpace(_options.ContentServiceEndpoint))
        {
            // W7-G registers the gRPC agent. Until then an endpoint alone must not read as ready.
            _logger.LogWarning(
                "ContentServiceEndpoint is configured but no IContentAgent is registered; zone entry will stay closed until W7-G.");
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
