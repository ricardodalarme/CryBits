using CryBits.Core.Determinism;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Channels;
using CryBits.Networking.Diagnostics;

namespace CryBits.Networking.Loopback;

/// <summary>
/// The state of one endpoint inside the loopback network.
/// </summary>
/// <remarks>
/// A link owns the per-channel send queues and receive buffers, its traffic counters, its round-trip
/// estimator, and the deterministic fault stream for traffic it sends. Two links form a connection and
/// reference each other as <see cref="Peer"/>.
/// </remarks>
internal sealed class LoopbackLink
{
    /// <summary>The number of channels a session carries.</summary>
    public const int ChannelCount = 5;

    private readonly ChannelOutboundQueue[] _outbound;
    private readonly ChannelInboundBuffer[] _inbound;
    private readonly DeliveryMode?[] _channelDelivery = new DeliveryMode?[ChannelCount];
    private readonly uint[] _sendSequence = new uint[ChannelCount];
    private readonly List<PendingRetransmit> _retransmits = [];
    private int _receiveCursor;

    /// <summary>Creates one endpoint of a connection.</summary>
    /// <param name="network">The owning network.</param>
    /// <param name="id">The session id minted for this endpoint.</param>
    /// <param name="localAddress">The address of this endpoint.</param>
    /// <param name="remoteAddress">The address of the peer.</param>
    /// <param name="options">The network conditions.</param>
    /// <param name="faults">The deterministic fault stream for traffic this endpoint sends.</param>
    public LoopbackLink(
        LoopbackNetwork network,
        SessionId id,
        TransportAddress localAddress,
        TransportAddress remoteAddress,
        LoopbackNetworkOptions options,
        DeterministicRandom faults
    )
    {
        Network = network;
        Id = id;
        LocalAddress = localAddress;
        RemoteAddress = remoteAddress;
        Faults = faults;
        Metrics = default;
        RoundTrip = default;

        _outbound = new ChannelOutboundQueue[ChannelCount];
        _inbound = new ChannelInboundBuffer[ChannelCount];

        for (var index = 0; index < ChannelCount; index++)
        {
            var channel = (ChannelKind)index;
            var queueOptions = options.For(channel);
            _outbound[index] = new ChannelOutboundQueue(channel, queueOptions);
            _inbound[index] = new ChannelInboundBuffer(channel, queueOptions.Capacity);
        }
    }

    /// <summary>The owning network.</summary>
    public LoopbackNetwork Network { get; }

    /// <summary>The session id minted for this endpoint.</summary>
    public SessionId Id { get; }

    /// <summary>The address of this endpoint.</summary>
    public TransportAddress LocalAddress { get; }

    /// <summary>The address of the peer.</summary>
    public TransportAddress RemoteAddress { get; }

    /// <summary>The other endpoint of the connection.</summary>
    public LoopbackLink? Peer { get; set; }

    /// <summary>Wakes a receive that is waiting for payloads.</summary>
    public AsyncSignal ReceiveSignal { get; } = new();

    /// <summary>The traffic counters for this endpoint.</summary>
    internal TransportMetricsAccumulator Metrics;

    /// <summary>The round-trip estimator for this endpoint.</summary>
    internal RoundTripEstimator RoundTrip;

    /// <summary>The deterministic fault stream for traffic this endpoint sends.</summary>
    public DeterministicRandom Faults;

    /// <summary>Whether the session is closed.</summary>
    public bool IsClosed { get; private set; }

    /// <summary>Why the session closed.</summary>
    public TransportCloseReason CloseReason { get; private set; } = TransportCloseReason.Normal;

    /// <summary>The number of partially reassembled messages this endpoint holds across all channels.</summary>
    public int PendingReassemblyCount
    {
        get
        {
            var total = 0;

            foreach (var buffer in _inbound)
            {
                total += buffer.AssemblyCount;
            }

            return total;
        }
    }

    /// <summary>Throws when the session no longer accepts payloads.</summary>
    /// <exception cref="TransportException">The session is closed.</exception>
    public void EnsureOpen()
    {
        if (IsClosed)
        {
            throw TransportException.Closed(CloseReason);
        }
    }

    /// <summary>Queues one payload on its channel.</summary>
    /// <param name="channel">The channel to send on.</param>
    /// <param name="delivery">The delivery guarantee.</param>
    /// <param name="payload">The opaque payload bytes.</param>
    /// <param name="ct">Cancels a wait for queue space.</param>
    /// <returns>A task that completes once the payload is queued.</returns>
    /// <exception cref="TransportException">The channel is already bound to another delivery mode.</exception>
    public async ValueTask EnqueueAsync(
        ChannelKind channel,
        DeliveryMode delivery,
        byte[] payload,
        CancellationToken ct
    )
    {
        var slot = (int)channel;
        var bound = _channelDelivery[slot];

        if (bound is not null && bound != delivery)
        {
            throw TransportException.DeliveryModeConflict(channel, bound.Value, delivery);
        }

        await _outbound[slot]
            .EnqueueAsync(new OutboundMessage(payload, delivery, Network.Now), ct)
            .ConfigureAwait(false);

        _channelDelivery[slot] ??= delivery;
    }

    /// <summary>
    /// Moves queued payloads into the virtual network, in channel order.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A payload is scheduled only after it reserves a slot in the peer's receive window, and the loop
    /// stops as soon as no slot is free. The window therefore covers everything the peer holds plus
    /// everything already on the wire, so a burst larger than the window is spread over several pumps
    /// instead of being delivered past the peer's capacity and dropped.
    /// </para>
    /// <para>
    /// The reservation covers one message for its whole lifetime, no matter how many fragments it
    /// splits into or how often it is retransmitted.
    /// </para>
    /// </remarks>
    public void Drain()
    {
        if (IsClosed || Peer is null)
        {
            return;
        }

        for (var index = 0; index < ChannelCount; index++)
        {
            var channel = (ChannelKind)index;
            var queue = _outbound[index];
            var window = Peer._inbound[index];

            while (window.FreeSlots > 0 && queue.TryDequeue(out var message))
            {
                _sendSequence[index] = unchecked(_sendSequence[index] + 1);
                var sequence = _sendSequence[index];
                window.Reserve(sequence);
                Network.Transmit(this, Peer, channel, sequence, message, attempt: 1, message.EnqueuedAt);
            }

            queue.SignalSpace();
        }
    }

    /// <summary>Retransmits reliable payloads that failed their previous attempt.</summary>
    public void RetransmitPending()
    {
        if (IsClosed || Peer is null || _retransmits.Count == 0)
        {
            return;
        }

        var pending = _retransmits.ToArray();
        _retransmits.Clear();

        foreach (var item in pending)
        {
            var attempt = item.Attempts + 1;
            if (attempt > Network.Options.MaxTransmissionAttempts)
            {
                // A reliable stream that cannot deliver is a broken connection, not a stalled queue:
                // close so the application observes the failure instead of waiting forever.
                Network.TraceDropped(this, item.Channel, item.Sequence, 0, 1, item.Payload.Length);
                Network.CloseLink(this, TransportCloseReason.Timeout);
                return;
            }

            Network.Transmit(
                this,
                Peer,
                item.Channel,
                item.Sequence,
                new OutboundMessage(item.Payload, item.Delivery, Network.Now),
                attempt,
                Network.Now
            );
        }
    }

    /// <summary>Records that a reliable payload must be attempted again on the next pump.</summary>
    /// <param name="channel">The channel of the payload.</param>
    /// <param name="delivery">The delivery guarantee.</param>
    /// <param name="sequence">The per-channel sequence number.</param>
    /// <param name="payload">The payload bytes.</param>
    /// <param name="attempt">The attempt that failed.</param>
    public void RequestRetransmit(
        ChannelKind channel,
        DeliveryMode delivery,
        uint sequence,
        byte[] payload,
        int attempt
    ) => _retransmits.Add(new PendingRetransmit(channel, delivery, sequence, payload, attempt));

    /// <summary>Accepts one inbound fragment on its channel.</summary>
    /// <param name="fragment">The received fragment.</param>
    /// <returns>Whether the fragment completed a payload, was buffered, or was discarded.</returns>
    public InboundAcceptResult Accept(in InboundFragment fragment) => _inbound[(int)fragment.Channel].Accept(fragment);

    /// <summary>Releases the receive-window slot of a message the sender knows can never arrive intact.</summary>
    /// <param name="channel">The channel of the message.</param>
    /// <param name="sequence">The per-channel message sequence.</param>
    public void Abort(ChannelKind channel, uint sequence) => _inbound[(int)channel].Abort(sequence);

    /// <summary>Takes the next payload waiting for the application, rotating across channels.</summary>
    /// <param name="channel">The channel the payload arrived on.</param>
    /// <param name="payload">The payload bytes.</param>
    /// <returns><see langword="true"/> when a payload was dequeued.</returns>
    public bool TryDequeueInbound(out ChannelKind channel, out ReadOnlyMemory<byte> payload)
    {
        for (var offset = 0; offset < ChannelCount; offset++)
        {
            var index = (_receiveCursor + offset) % ChannelCount;
            if (_inbound[index].TryDequeue(out payload))
            {
                _receiveCursor = (index + 1) % ChannelCount;
                channel = (ChannelKind)index;
                return true;
            }
        }

        channel = default;
        payload = default;
        return false;
    }

    /// <summary>Closes this endpoint and the connection with it. Closing twice is a no-op.</summary>
    /// <param name="reason">Why the connection is closing.</param>
    public void Close(TransportCloseReason reason)
    {
        if (IsClosed)
        {
            return;
        }

        MarkClosed(reason);
        Peer?.MarkClosed(reason);
    }

    private void MarkClosed(TransportCloseReason reason)
    {
        if (IsClosed)
        {
            return;
        }

        IsClosed = true;
        CloseReason = reason;
        _retransmits.Clear();

        foreach (var queue in _outbound)
        {
            queue.Close(reason);
        }

        ReceiveSignal.Set();
    }

    /// <summary>One reliable payload waiting for its next transmission attempt.</summary>
    /// <param name="Channel">The channel of the payload.</param>
    /// <param name="Delivery">The delivery guarantee.</param>
    /// <param name="Sequence">The per-channel sequence number.</param>
    /// <param name="Payload">The payload bytes.</param>
    /// <param name="Attempts">How many attempts have already failed.</param>
    private readonly record struct PendingRetransmit(
        ChannelKind Channel,
        DeliveryMode Delivery,
        uint Sequence,
        byte[] Payload,
        int Attempts
    );
}
