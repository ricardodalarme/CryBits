using System.Collections.Concurrent;
using CryBits.Net.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Sessions;

/// <summary>
/// The default session manager.
/// </summary>
/// <remarks>
/// The accept loop and one receive loop per channel are the only transport callbacks. Both enqueue
/// immutable messages through <see cref="SessionActor.TryEnqueue"/>; a full inbox closes the session
/// instead of blocking the transport thread.
/// </remarks>
public sealed class SessionManager : ISessionManager
{
    private readonly ISessionActorFactory _factory;
    private readonly int _maxSessions;
    private readonly ILogger<SessionManager> _logger;
    private readonly ConcurrentDictionary<SessionId, SessionActor> _sessions = new();

    private CancellationTokenSource? _acceptLifetime;
    private CancellationTokenSource? _ingressLifetime;
    private Task? _acceptLoop;

    /// <summary>Creates the manager.</summary>
    /// <param name="factory">The actor factory.</param>
    /// <param name="maxSessions">The maximum number of accepted sessions.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <exception cref="ArgumentNullException"><paramref name="factory"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxSessions"/> is not positive.</exception>
    public SessionManager(
        ISessionActorFactory factory,
        int maxSessions,
        ILogger<SessionManager>? logger = null)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSessions);
        _maxSessions = maxSessions;
        _logger = logger ?? NullLogger<SessionManager>.Instance;
    }

    /// <inheritdoc />
    public int Count => _sessions.Count;

    /// <inheritdoc />
    public IReadOnlyCollection<SessionActor> Sessions => _sessions.Values.ToArray();

    /// <inheritdoc />
    public Task RunAsync(ITransportListener listener, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listener);

        _acceptLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _ingressLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _acceptLoop = AcceptLoopAsync(listener, _acceptLifetime.Token, _ingressLifetime.Token);
        return _acceptLoop;
    }

    /// <inheritdoc />
    public async ValueTask StopAcceptingAsync()
    {
        _acceptLifetime?.Cancel();

        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Cancellation is the requested stop.
            }
        }

        _acceptLoop = null;
        _acceptLifetime?.Dispose();
        _acceptLifetime = null;
    }

    /// <inheritdoc />
    public async Task StopIngressAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        _ingressLifetime?.Cancel();

        var drain = Sessions
            .Select(actor => actor.DrainAsync(SessionCloseReason.ServerShutdown, cancellationToken).AsTask())
            .ToArray();

        if (drain.Length == 0)
        {
            return;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);

        try
        {
            await Task.WhenAll(drain).WaitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning(
                "Session drain did not finish within {Timeout}; remaining sessions will be closed by the transport.",
                timeout);
        }
        finally
        {
            _ingressLifetime?.Dispose();
            _ingressLifetime = null;
        }
    }

    private async Task AcceptLoopAsync(
        ITransportListener listener,
        CancellationToken acceptToken,
        CancellationToken ingressToken)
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

                _logger.LogWarning(
                    "The transport listener stopped accepting with {ErrorCode}.",
                    (int)exception.TransportErrorValue.Code);
                return;
            }

            if (Count >= _maxSessions)
            {
                _logger.LogWarning("Refusing a session because the {MaxSessions} session limit is reached.", _maxSessions);
                await channel.CloseAsync(TransportCloseReason.Normal).ConfigureAwait(false);
                continue;
            }

            var actor = _factory.Create(channel);
            if (!_sessions.TryAdd(channel.Id, actor))
            {
                await channel.CloseAsync(TransportCloseReason.Normal).ConfigureAwait(false);
                continue;
            }

            actor.Disconnected += OnDisconnected;
            _ = ReceiveLoopAsync(channel, actor, ingressToken);
            _ = ProcessLoopAsync(actor, ingressToken);
        }
    }

    private async Task ReceiveLoopAsync(
        ISessionChannel channel,
        SessionActor actor,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TransportReceiveResult received;
            try
            {
                received = await channel.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (!received.Success)
            {
                actor.TryEnqueue(new SessionMessage.TransportClosed(SessionCloseReason.TransportClosed));
                await actor.DrainAsync(SessionCloseReason.TransportClosed).ConfigureAwait(false);
                return;
            }

            if (!actor.TryEnqueue(SessionMessage.CommandPayload.CopyOf(received.Channel, received.Payload)))
            {
                // A full inbox is overload, not a peer protocol error. Close once instead of growing
                // unbounded or blocking the transport callback.
                _logger.LogWarning("Session {SessionId} exceeded its inbox capacity and is being closed.", actor.Id);
                await actor.DrainAsync(SessionCloseReason.InternalError).ConfigureAwait(false);
                return;
            }
        }
    }

    private static async Task ProcessLoopAsync(SessionActor actor, CancellationToken cancellationToken)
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
    }

    private void OnDisconnected(SessionActor actor, SessionCloseReason reason)
    {
        _sessions.TryRemove(actor.Id, out _);
        _logger.LogDebug("Session {SessionId} closed with {Reason}.", actor.Id, reason);
    }
}
