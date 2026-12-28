using CryBits.Networking.Abstractions;

namespace CryBits.Networking.Loopback;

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
    internal LoopbackSession(LoopbackLink link)
    {
        _link = link;
    }

    /// <inheritdoc />
    public SessionId Id => _link.Id;

    /// <inheritdoc />
    /// <remarks>The loopback models loss, so it accepts unreliable snapshots.</remarks>
    public TransportCapabilities Capabilities => TransportCapabilities.UnreliableSnapshots;

    /// <inheritdoc />
    public ConnectionMetrics Metrics =>
        _link.Metrics.ToMetrics(_link.RoundTrip.RoundTripMilliseconds, _link.RoundTrip.JitterMilliseconds);

    /// <inheritdoc />
    public TransportCloseReason? CloseReason => _link.IsClosed ? _link.CloseReason : null;

    /// <inheritdoc />
    /// <remarks>The in-process loopback is the local trusted path and never crosses a network.</remarks>
    public bool IsTrustedLoopback => true;

    /// <summary>The address this endpoint is bound to.</summary>
    public TransportAddress LocalAddress => _link.LocalAddress;

    /// <summary>The address of the peer.</summary>
    public TransportAddress RemoteAddress => _link.RemoteAddress;

    /// <summary>Returns <see langword="true"/> when the session no longer accepts payloads.</summary>
    public bool IsClosed => _link.IsClosed;

    /// <summary>The number of partially reassembled messages this endpoint holds across all channels.</summary>
    /// <remarks>Bounds are part of the transport contract: this never exceeds the sum of the channel capacities.</remarks>
    public int PendingReassemblyCount => _link.PendingReassemblyCount;

    /// <inheritdoc />
    public async ValueTask SendAsync(ReadOnlyMemory<byte> payload, SendOptions options, CancellationToken ct)
    {
        if (!SendOptions.IsDefined(options.Channel))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Channel, "The channel is not defined.");
        }

        if (!SendOptions.IsDefined(options.Delivery))
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.Delivery,
                "The delivery mode is not defined."
            );
        }

        _link.EnsureOpen();
        await _link.EnqueueAsync(options.Channel, options.Delivery, payload.ToArray(), ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<TransportReceiveResult> ReceiveAsync(CancellationToken ct)
    {
        while (true)
        {
            if (_link.TryDequeueInbound(out var channel, out var payload))
            {
                return TransportReceiveResult.Ok(channel, payload);
            }

            if (_link.IsClosed)
            {
                return TransportReceiveResult.Fail(
                    new TransportError(
                        TransportErrorCode.Closed,
                        $"The loopback session closed. Reason: {_link.CloseReason}."
                    )
                );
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
    /// <remarks>Disposing closes the session with <see cref="TransportCloseReason.Normal"/>; it is not a separate state.</remarks>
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
