using System.Threading.Channels;

namespace CryBits.Server.Sessions;

/// <summary>
/// The bounded, single-reader ingress of one session.
/// </summary>
/// <remarks>
/// <para>
/// The channel is the only network ingress. Writers are transport callbacks and never block: a full
/// inbox makes <see cref="TryEnqueue"/> return <see langword="false"/> and the caller closes or throttles
/// the peer. Dropping an unknown command silently would hide overload; the caller owns that policy.
/// </para>
/// <para>
/// The reader is the session actor. The channel is completed exactly once at terminal close, and a
/// completed channel rejects new writers without throwing.
/// </para>
/// </remarks>
public sealed class SessionInbox
{
    private readonly Channel<SessionMessage> _channel;
    private readonly int _capacity;

    /// <summary>Creates an inbox.</summary>
    /// <param name="capacity">The maximum number of queued messages; must be greater than zero.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is not positive.</exception>
    public SessionInbox(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
        _channel = Channel.CreateBounded<SessionMessage>(
            new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false,
            });
    }

    /// <summary>The configured capacity.</summary>
    public int Capacity => _capacity;

    /// <summary>The number of queued messages.</summary>
    public int Count => _channel.Reader.Count;

    /// <summary>Returns <see langword="true"/> when the inbox no longer accepts writers.</summary>
    public bool IsCompleted => _channel.Reader.Completion.IsCompleted;

    /// <summary>Attempts to enqueue a message without waiting.</summary>
    /// <param name="message">The immutable message.</param>
    /// <returns><see langword="true"/> when the message was queued.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is <see langword="null"/>.</exception>
    public bool TryEnqueue(SessionMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return _channel.Writer.TryWrite(message);
    }

    /// <summary>Waits for and reads the next message.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The next message, or <see langword="null"/> when the inbox completed.</returns>
    public async ValueTask<SessionMessage?> ReadAsync(CancellationToken cancellationToken = default)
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

    /// <summary>Attempts to read a queued message without waiting.</summary>
    /// <param name="message">The next message when one was queued.</param>
    /// <returns><see langword="true"/> when a message was read.</returns>
    public bool TryDequeue(out SessionMessage? message) => _channel.Reader.TryRead(out message);

    /// <summary>Completes the inbox and releases its reader.</summary>
    public void Complete() => _channel.Writer.TryComplete();
}
