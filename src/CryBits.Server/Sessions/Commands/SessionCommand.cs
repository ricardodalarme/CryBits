using CryBits.Networking.Abstractions;

namespace CryBits.Server.Sessions.Commands;

/// <summary>
/// One immutable command payload handed from a session actor to command ingress.
/// </summary>
/// <remarks>
/// The actor never applies a command itself. It copies the transport payload, stamps the session and
/// channel sequence, and offers the value to <see cref="ISessionCommandSink"/>. The ingress package
/// (W7-D) owns decoding and applying it at the tick boundary.
/// </remarks>
/// <param name="SessionId">The originating session.</param>
/// <param name="Channel">The transport channel the payload arrived on.</param>
/// <param name="Sequence">The actor's monotonic per-session command sequence.</param>
/// <param name="Payload">A private copy of the command bytes.</param>
public readonly record struct SessionCommand(
    SessionId SessionId,
    ChannelKind Channel,
    uint Sequence,
    ReadOnlyMemory<byte> Payload
);

/// <summary>
/// The command-ingress write seam a session actor uses.
/// </summary>
/// <remarks>
/// Enqueueing is non-blocking and never performs I/O. A full queue returns <see langword="false"/> so
/// the actor can drain an overloaded peer instead of growing memory or blocking its own loop.
/// </remarks>
public interface ISessionCommandSink
{
    /// <summary>Offers one command without blocking.</summary>
    /// <param name="command">The immutable command.</param>
    /// <returns><see langword="true"/> when the command was queued.</returns>
    bool TryEnqueue(in SessionCommand command);
}

/// <summary>
/// The command-ingress read seam W7-D consumes.
/// </summary>
/// <remarks>
/// <para>
/// Reads are ordered per session. A filtered read leaves commands for other sessions queued in their
/// original order; it never drops them.
/// </para>
/// <para>
/// Exactly one ingress reader is supported. Two concurrent <c>ReadAsync</c> calls are a programming
/// error: the queue enforces this and throws <see cref="InvalidOperationException"/> rather than
/// silently losing a wake-up. Cancellation is owned by the caller; completion is owned by the ingress
/// lifecycle through <see cref="ISessionCommandIngress.Complete"/>.
/// </para>
/// </remarks>
public interface ISessionCommandSource
{
    /// <summary>The maximum number of commands the queue holds.</summary>
    int Capacity { get; }

    /// <summary>The number of commands waiting for ingress.</summary>
    int Count { get; }

    /// <summary>The sessions that currently have at least one queued command.</summary>
    /// <remarks>
    /// A session may vanish between two drains — it disconnects, or its actor is aborted — and its queued
    /// commands are then unreachable through the live-session enumeration. Ingress reads this set to purge
    /// those commands with <see cref="Remove"/> instead of leaking them for the process lifetime.
    /// </remarks>
    IReadOnlyCollection<SessionId> QueuedSessions { get; }

    /// <summary>Drops every queued command of one session.</summary>
    /// <param name="sessionId">The session whose commands must not be applied.</param>
    /// <returns>The number of commands dropped.</returns>
    /// <remarks>
    /// Called when a session closed, was aborted, or is no longer live. Dropping is explicit because the
    /// queue is process-global: no command is ever discarded implicitly, and a filtered read of a live
    /// session never touches another session's commands.
    /// </remarks>
    int Remove(SessionId sessionId);

    /// <summary>Reads the next command in arrival order without waiting.</summary>
    /// <param name="command">The next command when one is queued.</param>
    /// <returns><see langword="true"/> when a command was read.</returns>
    bool TryDequeue(out SessionCommand command);

    /// <summary>Reads the next command for one session without waiting.</summary>
    /// <param name="sessionId">The session to filter on.</param>
    /// <param name="command">The next command for that session when one is queued.</param>
    /// <returns><see langword="true"/> when a matching command was read.</returns>
    bool TryDequeue(SessionId sessionId, out SessionCommand command);

    /// <summary>Waits for the next command in arrival order.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The next command, or <see langword="null"/> when the queue completed.</returns>
    ValueTask<SessionCommand?> ReadAsync(CancellationToken cancellationToken = default);

    /// <summary>Waits for the next command for one session.</summary>
    /// <param name="sessionId">The session to filter on.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The next matching command, or <see langword="null"/> when the queue completed.</returns>
    ValueTask<SessionCommand?> ReadAsync(SessionId sessionId, CancellationToken cancellationToken = default);
}

/// <summary>
/// The complete command-ingress seam: producers enqueue, W7-D consumes.
/// </summary>
public interface ISessionCommandIngress : ISessionCommandSink, ISessionCommandSource
{
    /// <summary>Stops accepting commands and releases a blocked reader.</summary>
    /// <remarks>
    /// Idempotent. Queued commands remain drainable; once empty, <c>ReadAsync</c> returns
    /// <see langword="null"/>. The ingress lifecycle owner calls this during shutdown; producers do not.
    /// </remarks>
    void Complete();
}

/// <summary>
/// The bounded, in-process command queue shared by every session actor.
/// </summary>
/// <remarks>
/// <para>
/// The queue is <b>process-global</b>: one instance belongs to the server, not to a session. A consumer
/// must treat <see cref="SessionCommand.SessionId"/> as a routing key and verify the session is still
/// live through <see cref="ISessionManager.TryGet"/> before applying anything; a command may outlive the
/// session that produced it by one drain.
/// </para>
/// <para>
/// Capacity counts every queued command across every session. A full queue rejects an enqueue instead
/// of growing or blocking the actor. Reads are ordered per session; filtered reads buffer other sessions
/// in place rather than dropping them.
/// </para>
/// </remarks>
public sealed class SessionCommandQueue : ISessionCommandIngress, IDisposable
{
    private readonly Lock _sync = new();
    private readonly LinkedList<SessionCommand> _commands = new();
    private readonly Dictionary<SessionId, int> _sessionCounts = [];
    private readonly SemaphoreSlim _available = new(0);

    private bool _completed;
    private int _readerActive;

    /// <summary>Creates the queue.</summary>
    /// <param name="capacity">The maximum number of queued commands; must be greater than zero.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is not positive.</exception>
    public SessionCommandQueue(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        Capacity = capacity;
    }

    /// <summary>The configured capacity.</summary>
    public int Capacity { get; }

    /// <summary>The number of commands waiting for ingress.</summary>
    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _commands.Count;
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyCollection<SessionId> QueuedSessions
    {
        get
        {
            lock (_sync)
            {
                return _sessionCounts.Count == 0 ? [] : [.. _sessionCounts.Keys];
            }
        }
    }

    /// <inheritdoc />
    public bool TryEnqueue(in SessionCommand command)
    {
        lock (_sync)
        {
            if (_completed || _commands.Count >= Capacity)
            {
                return false;
            }

            _commands.AddLast(command);
            _sessionCounts[command.SessionId] = _sessionCounts.GetValueOrDefault(command.SessionId) + 1;
        }

        ReleaseSignal();
        return true;
    }

    /// <inheritdoc />
    public int Remove(SessionId sessionId)
    {
        lock (_sync)
        {
            if (!_sessionCounts.TryGetValue(sessionId, out var removed))
            {
                return 0;
            }

            for (var node = _commands.First; node is not null; )
            {
                var next = node.Next;

                if (node.Value.SessionId == sessionId)
                {
                    _commands.Remove(node);
                }

                node = next;
            }

            _sessionCounts.Remove(sessionId);
            return removed;
        }
    }

    /// <inheritdoc />
    public bool TryDequeue(out SessionCommand command) => TryDequeueCore(null, out command);

    /// <inheritdoc />
    public bool TryDequeue(SessionId sessionId, out SessionCommand command) => TryDequeueCore(sessionId, out command);

    /// <inheritdoc />
    public async ValueTask<SessionCommand?> ReadAsync(CancellationToken cancellationToken = default) =>
        await ReadCoreAsync(null, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<SessionCommand?> ReadAsync(
        SessionId sessionId,
        CancellationToken cancellationToken = default
    ) => await ReadCoreAsync(sessionId, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public void Dispose() => _available.Dispose();

    /// <inheritdoc />
    public void Complete()
    {
        lock (_sync)
        {
            if (_completed)
            {
                return;
            }

            _completed = true;
        }

        ReleaseSignal();
    }

    private async ValueTask<SessionCommand?> ReadCoreAsync(SessionId? sessionId, CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _readerActive, 1) != 0)
        {
            throw new InvalidOperationException(
                "SessionCommandQueue supports exactly one ingress reader; a second concurrent ReadAsync was rejected."
            );
        }

        try
        {
            while (true)
            {
                if (sessionId is { } session)
                {
                    if (TryDequeue(session, out var filtered))
                    {
                        return filtered;
                    }
                }
                else if (TryDequeue(out var command))
                {
                    return command;
                }

                lock (_sync)
                {
                    if (_completed)
                    {
                        return TryDequeue(sessionId, out var remaining) ? remaining : null;
                    }
                }

                await _available.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            Volatile.Write(ref _readerActive, 0);
        }
    }

    private bool TryDequeue(SessionId? sessionId, out SessionCommand command) =>
        sessionId is { } session ? TryDequeue(session, out command) : TryDequeue(out command);

    private bool TryDequeueCore(SessionId? sessionId, out SessionCommand command)
    {
        lock (_sync)
        {
            if (sessionId is { } session)
            {
                for (var node = _commands.First; node is not null; node = node.Next)
                {
                    if (node.Value.SessionId == session)
                    {
                        command = node.Value;
                        _commands.Remove(node);
                        DecrementSession(session);
                        return true;
                    }
                }
            }
            else if (_commands.First is { } first)
            {
                command = first.Value;
                _commands.RemoveFirst();
                DecrementSession(command.SessionId);
                return true;
            }

            command = default;
            return false;
        }
    }

    /// <summary>Drops one count of a session and forgets the session when its last command left.</summary>
    private void DecrementSession(SessionId sessionId)
    {
        var remaining = _sessionCounts.GetValueOrDefault(sessionId) - 1;

        if (remaining <= 0)
        {
            _sessionCounts.Remove(sessionId);
            return;
        }

        _sessionCounts[sessionId] = remaining;
    }

    private void ReleaseSignal()
    {
        // One pending signal is enough to wake the single ingress reader. Capping avoids accumulating a
        // signal per enqueue when the consumer only uses TryDequeue.
        if (_available.CurrentCount == 0)
        {
            _available.Release();
        }
    }
}
