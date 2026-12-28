using System.Collections.Concurrent;
using CryBits.Networking.Abstractions;
using CryBits.Server.Accounts;
using CryBits.Server.Operations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Sessions;

/// <summary>
/// The default session manager.
/// </summary>
/// <remarks>
/// <para>
/// The accept loop and one receive loop per channel are the only transport callbacks. Both enqueue
/// immutable messages through <see cref="SessionReceiveRouter"/>; a full inbox requests a non-blocking
/// abort instead of draining on the transport thread.
/// </para>
/// <para>
/// A supervisor loop polls each session with <see cref="IServerClock"/>, so a lifecycle deadline closes a
/// stalled session even when the peer sends nothing. Receive and process loops are observed: a fault
/// aborts and drains the session and removes it from the registry instead of leaking an entry.
/// </para>
/// </remarks>
public sealed class SessionManager : ISessionManager, IAccountSessionTerminator
{
    private static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan SupervisorShutdownGrace = TimeSpan.FromSeconds(5);

    private readonly ISessionActorFactory _factory;
    private readonly int _maxSessions;
    private readonly ILogger<SessionManager> _logger;
    private readonly ServerMetrics? _metrics;
    private readonly SessionReceiveRouter _receiveRouter;
    private readonly TimeSpan _pollInterval;
    private readonly AccountSessionGate _accountGate;
    private readonly ConcurrentDictionary<SessionId, SessionActor> _sessions = new();

    private CancellationTokenSource? _acceptLifetime;
    private CancellationTokenSource? _ingressLifetime;
    private Task? _acceptLoop;
    private Task? _supervisorLoop;
    private Task? _supervisorObservation;
    private int _acceptFaulted;
    private int _faultedSessions;

    /// <summary>Creates the manager.</summary>
    /// <param name="factory">The actor factory.</param>
    /// <param name="maxSessions">The maximum number of accepted sessions.</param>
    /// <param name="clock">The monotonic clock used to poll session timeouts.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <param name="pollInterval">The timeout poll interval, or <see langword="null"/> for the default.</param>
    /// <param name="metrics">The metrics recorder, or <see langword="null"/> when none is configured.</param>
    /// <param name="accountGate">
    /// The gate shared with the session actors that serializes identity publication against credential
    /// changes, or <see langword="null"/> to create a private gate.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="factory"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxSessions"/> is not positive.</exception>
    public SessionManager(
        ISessionActorFactory factory,
        int maxSessions,
        IServerClock? clock = null,
        ILogger<SessionManager>? logger = null,
        TimeSpan? pollInterval = null,
        ServerMetrics? metrics = null,
        AccountSessionGate? accountGate = null
    )
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSessions);
        _maxSessions = maxSessions;
        _logger = logger ?? NullLogger<SessionManager>.Instance;
        _metrics = metrics;
        _receiveRouter = new SessionReceiveRouter(_logger);
        _pollInterval = pollInterval ?? DefaultPollInterval;
        _accountGate = accountGate ?? new AccountSessionGate();
    }

    /// <inheritdoc />
    public int Count => _sessions.Count;

    /// <inheritdoc />
    public IReadOnlyCollection<SessionActor> Sessions => _sessions.Values.ToArray();

    /// <inheritdoc />
    public bool HasFaulted => Volatile.Read(ref _acceptFaulted) != 0;

    /// <inheritdoc />
    public int FaultedSessions => Volatile.Read(ref _faultedSessions);

    /// <inheritdoc />
    public int EndSessions(Guid accountId, long credentialVersion)
    {
        if (accountId == Guid.Empty)
        {
            return 0;
        }

        var ended = 0;

        // The account gate serializes this iteration with identity publication: a login either published
        // before this point (and is aborted here) or publishes after it and is refused because the version
        // it authenticated against is older than the credential change.
        _accountGate.Terminate(accountId, credentialVersion, () =>
        {
            foreach (var actor in _sessions.Values)
            {
                if (actor.AccountId != accountId || actor.CredentialVersion >= credentialVersion)
                {
                    continue;
                }

                // RequestAbort is non-blocking and completes the inbox; the actor owner loop drains, so a
                // caller inside one session's processing path never waits on its own process gate.
                actor.RequestAbort(SessionCloseReason.AccountSecurityChanged);
                ended++;
            }
        });

        return ended;
    }

    /// <inheritdoc />
    public bool TryGet(SessionId id, out SessionActor actor) => _sessions.TryGetValue(id, out actor!);

    /// <inheritdoc />
    public bool TryGetFrames(SessionId id, out ISessionFrames frames)
    {
        if (_sessions.TryGetValue(id, out var actor))
        {
            frames = actor.Frames;
            return true;
        }

        frames = null!;
        return false;
    }

    /// <inheritdoc />
    public Task RunAsync(ITransportListener listener, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listener);

        _acceptLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _ingressLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _acceptLoop = AcceptLoopAsync(listener, _acceptLifetime.Token, _ingressLifetime.Token);
        _supervisorLoop = SupervisorLoopAsync(_acceptLifetime.Token);
        _supervisorObservation = null;
        return _acceptLoop;
    }

    /// <inheritdoc />
    public async ValueTask StopAcceptingAsync()
    {
        if (_acceptLifetime is { } acceptLifetime)
        {
            await acceptLifetime.CancelAsync().ConfigureAwait(false);
        }

        await ObserveAsync(_acceptLoop, "accept").ConfigureAwait(false);
        _acceptLoop = null;

        // Never await the supervisor here. It may be inside a timeout drain, and the ingress deadline
        // does not exist until StopIngressAsync starts; awaiting it would block shutdown. Observation
        // continues in the background and is bounded when ingress stops.
        var supervisor = _supervisorLoop;
        _supervisorLoop = null;
        _supervisorObservation ??= ObserveSupervisorAsync(supervisor);
    }

    /// <inheritdoc />
    public async Task StopIngressAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (_ingressLifetime is { } ingressLifetime)
        {
            await ingressLifetime.CancelAsync().ConfigureAwait(false);
        }

        var sessions = Sessions;
        if (sessions.Count == 0)
        {
            await AwaitSupervisorAsync(timeout).ConfigureAwait(false);
            _ingressLifetime?.Dispose();
            _ingressLifetime = null;
            return;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);

        // The deadline token is passed into the drain itself, so expired drain steps are cancelled rather
        // than merely abandoned by the wait.
        var drain = sessions
            .Select(actor => actor.DrainAsync(SessionCloseReason.ServerShutdown, deadline.Token).AsTask())
            .ToArray();

        try
        {
            await Task.WhenAll(drain).WaitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning(
                "Session drain did not finish within {Timeout}; remaining sessions are being closed by the transport.",
                timeout
            );
        }
        finally
        {
            await AwaitSupervisorAsync(timeout).ConfigureAwait(false);
            _ingressLifetime?.Dispose();
            _ingressLifetime = null;
        }
    }

    /// <inheritdoc />
    public async ValueTask PollTimeoutsAsync(CancellationToken cancellationToken = default)
    {
        var sessions = Sessions;
        if (sessions.Count == 0)
        {
            return;
        }

        // One slow drain must not delay every other session's deadline. Each poll runs independently
        // with a bounded degree of concurrency.
        var options = new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = Math.Clamp(sessions.Count, 1, 8),
        };

        await Parallel
            .ForEachAsync(sessions, options, async (actor, token) =>
            {
                try
                {
                    await actor.PollTimeoutAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Polling was cancelled; the session owner keeps its own state.
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    _logger.LogError(
                        exception,
                        "Polling the timeout for session {SessionId} failed; the session is being closed.",
                        actor.Id
                    );
                    actor.RequestAbort(SessionCloseReason.InternalError);
                }
            })
            .ConfigureAwait(false);
    }

    private async Task ObserveSupervisorAsync(Task? supervisor)
    {
        try
        {
            await ObserveAsync(supervisor, "supervisor").ConfigureAwait(false);
        }
        finally
        {
            _acceptLifetime?.Dispose();
            _acceptLifetime = null;
        }
    }

    private async Task AwaitSupervisorAsync(TimeSpan grace)
    {
        var observation = _supervisorObservation;
        _supervisorObservation = null;
        if (observation is null)
        {
            return;
        }

        var bound = grace < SupervisorShutdownGrace ? grace : SupervisorShutdownGrace;
        try
        {
            await observation.WaitAsync(bound, CancellationToken.None).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _logger.LogWarning(
                "The session timeout supervisor did not stop within {Grace}; it remains observed in the background.",
                bound
            );
        }
    }

    private async Task AcceptLoopAsync(
        ITransportListener listener,
        CancellationToken acceptToken,
        CancellationToken ingressToken
    )
    {
        while (!acceptToken.IsCancellationRequested)
        {
            ISessionChannel channel;
            try
            {
                channel = await listener.AcceptAsync(acceptToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (TransportException exception)
            {
                if (acceptToken.IsCancellationRequested)
                {
                    return;
                }

                Volatile.Write(ref _acceptFaulted, 1);
                _logger.LogCritical(
                    "The transport listener stopped accepting with {ErrorCode}; the server is unhealthy.",
                    (int)exception.TransportErrorValue.Code
                );
                return;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                Volatile.Write(ref _acceptFaulted, 1);
                _logger.LogCritical(exception, "The accept loop faulted; the server is unhealthy.");
                return;
            }

            if (Count >= _maxSessions)
            {
                _logger.LogWarning(
                    "Refusing a session because the {MaxSessions} session limit is reached.",
                    _maxSessions
                );
                await CloseQuietlyAsync(channel).ConfigureAwait(false);
                continue;
            }

            var actor = _factory.Create(channel);
            if (!_sessions.TryAdd(channel.Id, actor))
            {
                _logger.LogWarning("Refusing a duplicate session identity {SessionId}.", channel.Id);
                await actor.DisposeAsync().ConfigureAwait(false);
                continue;
            }

            actor.Disconnected += OnDisconnected;

            if (!actor.TryEnqueue(new SessionMessage.TransportAccepted()))
            {
                actor.RequestAbort(SessionCloseReason.InternalError);
            }

            _ = ReceiveLoopAsync(actor, channel, ingressToken);
            _ = ProcessLoopAsync(actor, ingressToken);
        }
    }

    private async Task ReceiveLoopAsync(
        SessionActor actor,
        ISessionChannel channel,
        CancellationToken cancellationToken
    )
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var received = await channel.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                _receiveRouter.OnReceived(actor, received);

                if (!received.Success)
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Cancellation is the requested ingress stop.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(exception, "The receive loop for session {SessionId} faulted.", actor.Id);
            actor.RequestAbort(SessionCloseReason.InternalError);
        }
    }

    private async Task ProcessLoopAsync(SessionActor actor, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var result = await actor.ProcessNextAsync(cancellationToken).ConfigureAwait(false);
                if (result is SessionProcessResult.Empty or SessionProcessResult.Closed)
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Cancellation is the requested ingress stop.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            actor.MarkFaulted();
            Interlocked.Increment(ref _faultedSessions);
            _metrics?.SessionFault();
            _logger.LogError(
                exception,
                "The process loop for session {SessionId} faulted; the session is being drained.",
                actor.Id
            );
            actor.RequestAbort(SessionCloseReason.InternalError);

            try
            {
                await actor.DrainAsync(SessionCloseReason.InternalError, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception drainException) when (drainException is not OutOfMemoryException)
            {
                _logger.LogError(drainException, "Draining the faulted session {SessionId} also failed.", actor.Id);
            }
        }
    }

    private async Task SupervisorLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_pollInterval, cancellationToken).ConfigureAwait(false);
                await PollTimeoutsAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // A poll failure is per-tick, not terminal: the next tick retries.
                _logger.LogError(
                    exception,
                    "The session timeout supervisor faulted; polling continues on the next tick."
                );
            }
        }
    }

    private async Task ObserveAsync(Task? task, string name)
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
            _logger.LogError(exception, "The {Loop} loop ended with a fault.", name);
        }
    }

    private static async ValueTask CloseQuietlyAsync(ISessionChannel channel)
    {
        try
        {
            await channel.CloseAsync(TransportCloseReason.Normal).ConfigureAwait(false);
        }
        catch (OutOfMemoryException)
        {
            throw;
        }
        catch (Exception)
        {
            // The session is already gone; there is nothing left to close.
        }
    }

    private void OnDisconnected(SessionActor actor, SessionCloseReason reason)
    {
        _sessions.TryRemove(actor.Id, out _);
        _logger.LogDebug("Session {SessionId} closed with {Reason}.", actor.Id, reason);
    }
}
