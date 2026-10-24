using CryBits.Net.Abstractions;

namespace CryBits.Server.Sessions;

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
    ReadOnlyMemory<byte> Payload);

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
/// Reads are ordered per session. A filtered read leaves commands for other sessions queued in their
/// original order; it never drops them.
/// </remarks>
public interface ISessionCommandSource
{
    /// <summary>The maximum number of commands the queue holds.</summary>
    int Capacity { get; }

    /// <summary>The number of commands waiting for ingress.</summary>
    int Count { get; }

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
public interface ISessionCommandIngress : ISessionCommandSink, ISessionCommandSource;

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
public sealed class SessionCommandQueue : ISessionCommandIngress
{
    private readonly object _sync = new();
    private readonly LinkedList<SessionCommand> _commands = new();
    private readonly SemaphoreSlim _available = new(0);

    private bool _completed;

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
    public bool TryEnqueue(in SessionCommand command)
    {
        lock (_sync)
        {
            if (_completed || _commands.Count >= Capacity)
            {
                return false;
            }

            _commands.AddLast(command);
        }

        ReleaseSignal();
        return true;
    }

    /// <inheritdoc />
    public bool TryDequeue(out SessionCommand command) => TryDequeueCore(null, out command);

    /// <inheritdoc />
    public bool TryDequeue(SessionId sessionId, out SessionCommand command) =>
        TryDequeueCore(sessionId, out command);

    /// <inheritdoc />
    public async ValueTask<SessionCommand?> ReadAsync(CancellationToken cancellationToken = default) =>
        await ReadCoreAsync(null, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<SessionCommand?> ReadAsync(
        SessionId sessionId,
        CancellationToken cancellationToken = default) =>
        await ReadCoreAsync(sessionId, cancellationToken).ConfigureAwait(false);

    /// <summary>Rejects further commands and releases waiting readers.</summary>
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

    private async ValueTask<SessionCommand?> ReadCoreAsync(
        SessionId? sessionId,
        CancellationToken cancellationToken)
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

    private bool TryDequeue(SessionId? sessionId, out SessionCommand command) =>
        sessionId is { } session
            ? TryDequeue(session, out command)
            : TryDequeue(out command);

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
                        return true;
                    }
                }
            }
            else if (_commands.First is { } first)
            {
                command = first.Value;
                _commands.RemoveFirst();
                return true;
            }

            command = default;
            return false;
        }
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
