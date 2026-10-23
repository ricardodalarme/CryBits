namespace CryBits.Net.Abstractions;

/// <summary>
/// One established transport session: a paired send and receive path with isolated channels.
/// </summary>
/// <remarks>
/// <para>
/// Payloads are opaque bytes; framing, compression, and message identity belong to a higher layer.
/// </para>
/// <para>
/// <see cref="SendAsync"/> applies the channel's backpressure policy. A channel whose bounded queue is
/// full either awaits a free slot or fails with <see cref="TransportErrorCode.Backpressure"/>; the
/// policy never leaks across channels, so a saturated bulk stream cannot stall control traffic.
/// </para>
/// <para>
/// <see cref="CloseAsync"/> is idempotent and never throws for an already-closed session.
/// <see cref="ReceiveAsync"/> returns payloads already queued, then reports
/// <see cref="TransportErrorCode.Closed"/>; it never blocks forever on a closed session.
/// </para>
/// </remarks>
public interface ISessionChannel : IAsyncDisposable
{
    /// <summary>The identity minted for this session when it was established.</summary>
    SessionId Id { get; }

    /// <summary>A snapshot of this session's traffic counters and round-trip estimates.</summary>
    ConnectionMetrics Metrics { get; }

    /// <summary>Queues one payload on its channel.</summary>
    /// <param name="payload">The opaque payload bytes. The transport copies them before returning.</param>
    /// <param name="options">The channel and delivery guarantee for the payload.</param>
    /// <param name="ct">Cancels a send that is waiting for queue space.</param>
    /// <returns>A task that completes when the payload is queued for transmission.</returns>
    /// <exception cref="TransportException">
    /// The session is closed, or the channel policy rejected the payload with
    /// <see cref="TransportErrorCode.Backpressure"/>.
    /// </exception>
    ValueTask SendAsync(ReadOnlyMemory<byte> payload, SendOptions options, CancellationToken ct);

    /// <summary>Waits for the next payload accepted from the peer.</summary>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>
    /// A successful result with the payload, or a failure result carrying
    /// <see cref="TransportErrorCode.Closed"/> once the session is closed and drained.
    /// </returns>
    ValueTask<TransportReceiveResult> ReceiveAsync(CancellationToken ct);

    /// <summary>Closes the session and releases its queues.</summary>
    /// <param name="reason">Why the session is closing.</param>
    /// <returns>A task that completes once the session is closed. Closing twice is a no-op.</returns>
    ValueTask CloseAsync(TransportCloseReason reason);
}
