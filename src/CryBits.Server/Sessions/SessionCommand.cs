using System.Threading.Channels;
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
/// The command-ingress seam a session actor writes into.
/// </summary>
/// <remarks>
/// Enqueueing is non-blocking and never performs I/O. A full queue returns <see langword="false"/> so
/// the actor can close an overloaded peer instead of growing memory or blocking its own loop.
/// </remarks>
public interface ISessionCommandSink
{
    /// <summary>Offers one command without blocking.</summary>
    /// <param name="command">The immutable command.</param>
    /// <returns><see langword="true"/> when the command was queued.</returns>
    bool TryEnqueue(in SessionCommand command);
}

/// <summary>
/// The bounded, in-process command queue shared by every session actor.
/// </summary>
/// <remarks>
/// W7-D reads this queue from its tick owner. The queue is deliberately process-local: a command is a
/// request, not durable state, and reconnecting never replays it.
/// </remarks>
public sealed class SessionCommandQueue : ISessionCommandSink
{
    private readonly Channel<SessionCommand> _channel;

    /// <summary>Creates the queue.</summary>
    /// <param name="capacity">The maximum number of queued commands; must be greater than zero.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is not positive.</exception>
    public SessionCommandQueue(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        Capacity = capacity;
        _channel = Channel.CreateBounded<SessionCommand>(
            new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = false,
                SingleWriter = false,
                AllowSynchronousContinuations = false,
            });
    }

    /// <summary>The configured capacity.</summary>
    public int Capacity { get; }

    /// <summary>The number of commands waiting for ingress.</summary>
    public int Count => _channel.Reader.Count;

    /// <inheritdoc />
    public bool TryEnqueue(in SessionCommand command) => _channel.Writer.TryWrite(command);

    /// <summary>Reads the next command, waiting until one arrives.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The command, or <see langword="null"/> when the queue completed.</returns>
    public async ValueTask<SessionCommand?> ReadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _channel.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            return null;
        }
    }

    /// <summary>Reads a queued command without waiting.</summary>
    /// <param name="command">The next command when one was queued.</param>
    /// <returns><see langword="true"/> when a command was read.</returns>
    public bool TryDequeue(out SessionCommand command) => _channel.Reader.TryRead(out command);

    /// <summary>Rejects further commands and completes the reader.</summary>
    public void Complete() => _channel.Writer.TryComplete();
}
