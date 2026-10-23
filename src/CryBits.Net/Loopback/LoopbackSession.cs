using CryBits.Net.Abstractions;

namespace CryBits.Net.Loopback;

/// <summary>
/// One endpoint of a loopback connection.
/// </summary>
/// <remarks>
/// The session is a thin view over its <see cref="LoopbackLink"/>: the link holds the queues, the
/// counters, and the virtual-time state, and the session exposes only the transport contract.
/// </remarks>
public sealed class LoopbackSession : ISessionChannel
{
    private readonly LoopbackLink _link;
    private bool _disposed;

    /// <summary>Wraps <paramref name="link"/> as a session.</summary>
    /// <param name="link">The endpoint to expose.</param>
    internal LoopbackSession(LoopbackLink link) => _link = link;

    /// <inheritdoc />
    public SessionId Id => _link.Id;

    /// <inheritdoc />
    public ConnectionMetrics Metrics =>
        _link.Metrics.ToMetrics(_link.RoundTrip.RoundTripMilliseconds, _link.RoundTrip.JitterMilliseconds);

    /// <summary>The address this endpoint is bound to.</summary>
    public TransportAddress LocalAddress => _link.LocalAddress;

    /// <summary>The address of the peer.</summary>
    public TransportAddress RemoteAddress => _link.RemoteAddress;

    /// <summary>Returns <see langword="true"/> when the session no longer accepts payloads.</summary>
    public bool IsClosed => _link.IsClosed;

    /// <summary>Why the session closed. Meaningful only once <see cref="IsClosed"/> is <see langword="true"/>.</summary>
    public TransportCloseReason CloseReason => _link.CloseReason;

    /// <inheritdoc />
    public async ValueTask SendAsync(ReadOnlyMemory<byte> payload, SendOptions options, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!SendOptions.IsDefined(options.Channel))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Channel, "The channel is not defined.");
        }

        if (!SendOptions.IsDefined(options.Delivery))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Delivery, "The delivery mode is not defined.");
        }

        _link.EnsureOpen();
        await _link.EnqueueAsync(options.Channel, options.Delivery, payload.ToArray(), ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<TransportReceiveResult> ReceiveAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        while (true)
        {
            if (_link.TryDequeueInbound(out var channel, out var payload))
            {
                return TransportReceiveResult.Ok(channel, payload);
            }

            if (_link.IsClosed)
            {
                return TransportReceiveResult.Fail(new TransportError(
                    TransportErrorCode.Closed,
                    $"The loopback session closed. Reason: {_link.CloseReason}."));
            }

            await _link.ReceiveSignal.WaitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask CloseAsync(TransportCloseReason reason)
    {
        _link.Network.CloseLink(_link, reason);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        _disposed = true;
        return CloseAsync(TransportCloseReason.Normal);
    }
}
