namespace CryBits.Networking.Abstractions;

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
/// Snapshots are state rather than events: only the newest snapshot matters. A transport that cannot
/// drop datagrams carries <see cref="ChannelKind.Snapshots"/> on a reliable, ordered stream and coalesces
/// a newer payload over the one still waiting, so a slow peer costs latency instead of memory.
/// <see cref="Capabilities"/> reports which policy the session offers.
/// </para>
/// <para>
/// Failures are reported asymmetrically. <see cref="ReceiveAsync"/> returns errors as values, because a
/// caller already inspects a result on every receive. <see cref="SendAsync"/> returns no result, so a
/// rejected send surfaces as <see cref="TransportException"/>; callers must branch on
/// <see cref="TransportException.TransportErrorValue"/>'s code and never on its message text. A send
/// under the <see cref="Channels.BackpressurePolicy.Await"/> policy may wait indefinitely while the peer
/// stops receiving; only cancellation or close ends that wait, and it never reports
/// <see cref="TransportErrorCode.Backpressure"/>.
/// </para>
/// <para>
/// <see cref="CloseAsync"/> is idempotent and never throws for an already-closed session.
/// <see cref="ReceiveAsync"/> returns payloads already queued, then reports
/// <see cref="TransportErrorCode.Closed"/>; it never blocks forever on a closed session.
/// </para>
/// <para>
/// Disposing the session closes it with <see cref="TransportCloseReason.Normal"/> and releases its
/// queues. Afterwards <see cref="ReceiveAsync"/> drains what was already delivered and then reports
/// <see cref="TransportErrorCode.Closed"/>, and <see cref="SendAsync"/> fails with the same code.
/// Dispose is therefore a close, not an undefined state.
/// </para>
/// </remarks>
public interface ISessionChannel : IAsyncDisposable
{
    /// <summary>The identity minted for this session when it was established.</summary>
    SessionId Id { get; }

    /// <summary>What this session can guarantee beyond the base channel contract.</summary>
    /// <remarks>
    /// The transport contract requires every channel to work. This value describes the optional
    /// guarantees a transport adds on top, so a runtime can choose its snapshot policy up front instead
    /// of learning from a failed send.
    /// </remarks>
    TransportCapabilities Capabilities { get; }

    /// <summary>
    /// Whether <see cref="ChannelKind.Snapshots"/> may be sent with an unreliable delivery mode on this
    /// session.
    /// </summary>
    /// <remarks>
    /// <para>
    /// When this is <see langword="false"/>, an unreliable snapshot send fails with
    /// <see cref="TransportErrorCode.Unsupported"/>. Snapshots remain deliverable: send them with
    /// <see cref="DeliveryMode.ReliableOrdered"/>, which a non-datagram transport coalesces so only one
    /// snapshot waits behind the one in flight.
    /// </para>
    /// <para>
    /// The default implementation forwards <see cref="TransportCapabilities.SupportsUnreliableSnapshots"/>
    /// so the capability is the single source of truth.
    /// </para>
    /// </remarks>
    bool SupportsUnreliableSnapshots => Capabilities.SupportsUnreliableSnapshots;

    /// <summary>
    /// The peer's network address without its port, or <see langword="null"/> when the transport has none.
    /// Used to limit attempts from one source.
    /// </summary>
    string? RemoteAddress => null;

    /// <summary>A snapshot of this session's traffic counters and round-trip estimates.</summary>
    ConnectionMetrics Metrics { get; }

    /// <summary>Why the session closed, or <see langword="null"/> while it is open.</summary>
    TransportCloseReason? CloseReason { get; }

    /// <summary>
    /// The verified token identity of an encrypted session, or <see langword="null"/> for a loopback
    /// trusted channel or a transport that does not present one.
    /// </summary>
    SecureSessionClaims? SecureClaims => null;

    /// <summary>
    /// Whether this channel is the local loopback trusted path, which may use local claims without TLS
    /// or a connect token. A non-loopback listener must never set this.
    /// </summary>
    bool IsTrustedLoopback => false;

    /// <summary>Queues one payload on its channel.</summary>
    /// <param name="payload">The opaque payload bytes. The transport copies them before returning.</param>
    /// <param name="options">The channel and delivery guarantee for the payload.</param>
    /// <param name="ct">Cancels a send that is waiting for queue space.</param>
    /// <returns>A task that completes when the payload is queued for transmission.</returns>
    /// <exception cref="TransportException">
    /// The session is closed, the channel policy rejected the payload with
    /// <see cref="TransportErrorCode.Backpressure"/>, or the channel is already bound to a different
    /// <see cref="DeliveryMode"/>.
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
