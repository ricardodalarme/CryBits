using System.Buffers.Binary;
using CryBits.Core.Determinism;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Channels;
using CryBits.Networking.Diagnostics;

namespace CryBits.Networking.Loopback;

/// <summary>
/// An in-memory, deterministic transport fabric with virtual-time delivery and fault injection.
/// </summary>
/// <remarks>
/// <para>
/// The network owns every connection, every in-flight packet, and a virtual clock. Nothing happens on
/// its own: <see cref="Pump"/> advances the clock and then, in a fixed order, retransmits what the
/// previous pump lost, moves queued payloads onto the wire, and delivers everything whose delivery time
/// has passed. Two networks configured with the same options and driven by the same pump sequence
/// therefore produce identical traces.
/// </para>
/// <para>
/// Fault injection draws from a <see cref="DeterministicRandom"/> stream per sending endpoint, seeded
/// from <see cref="LoopbackNetworkOptions.FaultSeed"/> and the client's fault seed, so a test can replay
/// a lossy, reordering, duplicating link exactly.
/// </para>
/// <para>
/// The network is not thread-safe. Drive it from one thread, which is how the server and client loops
/// are composed in tests and in the offline host.
/// </para>
/// </remarks>
public sealed class LoopbackNetwork
{
    private const string LoopbackHost = "127.0.0.1";
    private const int ClientPortBase = 49152;

    private readonly Dictionary<TransportAddress, LoopbackTransportListener> _listeners = [];
    private readonly List<LoopbackLink> _links = [];
    private readonly List<LoopbackPacket> _inFlight = [];
    private readonly long _jitterMilliseconds;
    private readonly long _reorderDelayTicks;
    private ulong _packetOrdinal;
    private int _linkOrdinal;
    private int _sessionOrdinal;

    /// <summary>Creates a network with the requested conditions.</summary>
    /// <param name="options">The conditions to simulate. Defaults to a perfect link.</param>
    /// <exception cref="ArgumentOutOfRangeException">One of the options is out of range.</exception>
    public LoopbackNetwork(LoopbackNetworkOptions? options = null)
    {
        Options = options ?? LoopbackNetworkOptions.Default;
        Options.Validate();
        _jitterMilliseconds = Options.Jitter.Ticks / TimeSpan.TicksPerMillisecond;
        _reorderDelayTicks = Options.ReorderDelay.Ticks;
        Trace = new TransportTrace();
    }

    /// <summary>The conditions this network simulates.</summary>
    public LoopbackNetworkOptions Options { get; }

    /// <summary>The delivery trace of every packet, when <see cref="LoopbackNetworkOptions.RecordTrace"/> is set.</summary>
    public TransportTrace Trace { get; }

    /// <summary>The current virtual time.</summary>
    public TimeSpan Now { get; private set; }

    /// <summary>Creates a listener bound to <paramref name="address"/>.</summary>
    /// <param name="address">The address to bind.</param>
    /// <returns>The listener, already accepting connections.</returns>
    /// <exception cref="InvalidOperationException">A listener is already bound to the address.</exception>
    public LoopbackTransportListener CreateListener(TransportAddress address)
    {
        if (_listeners.ContainsKey(address))
        {
            throw new InvalidOperationException($"A loopback listener is already bound to {address}.");
        }

        var listener = new LoopbackTransportListener(this, address);
        _listeners.Add(address, listener);
        return listener;
    }

    /// <summary>Creates a client whose outbound traffic uses its own deterministic fault stream.</summary>
    /// <param name="faultSeed">An extra seed mixed into <see cref="LoopbackNetworkOptions.FaultSeed"/>.</param>
    /// <returns>The client.</returns>
    public ITransportClient CreateClient(ulong faultSeed = 0) => new LoopbackTransportClient(this, faultSeed);

    /// <summary>Advances virtual time and processes everything that becomes due.</summary>
    /// <param name="delta">The virtual time to advance. Must not be negative.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delta"/> is negative.</exception>
    public void Pump(TimeSpan delta)
    {
        if (delta < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delta), delta, "Virtual time cannot move backwards.");
        }

        Now += delta;

        foreach (var link in _links)
        {
            link.RetransmitPending();
        }

        foreach (var link in _links)
        {
            link.Drain();
        }

        DeliverDue();

        for (var index = _links.Count - 1; index >= 0; index--)
        {
            if (_links[index].IsClosed)
            {
                _links.RemoveAt(index);
            }
        }
    }

    /// <summary>Finds the listener bound to <paramref name="address"/>.</summary>
    /// <param name="address">The address to look up.</param>
    /// <param name="listener">The bound listener, when found.</param>
    /// <returns><see langword="true"/> when a listener is bound to the address.</returns>
    internal bool TryGetListener(TransportAddress address, out LoopbackTransportListener listener) =>
        _listeners.TryGetValue(address, out listener!);

    /// <summary>Forgets a listener that disposed itself.</summary>
    /// <param name="listener">The listener to remove.</param>
    internal void RemoveListener(LoopbackTransportListener listener)
    {
        if (_listeners.TryGetValue(listener.LocalAddress, out var current) && ReferenceEquals(current, listener))
        {
            _listeners.Remove(listener.LocalAddress);
        }
    }

    /// <summary>Creates the two endpoints of a connection and registers them for pumping.</summary>
    /// <param name="listener">The listener that accepts the connection.</param>
    /// <param name="clientFaultSeed">The client's extra fault seed.</param>
    /// <returns>The client and server sessions.</returns>
    internal (LoopbackSession Client, LoopbackSession Server) Connect(
        LoopbackTransportListener listener,
        ulong clientFaultSeed
    )
    {
        var clientOrdinal = _linkOrdinal++;
        var serverOrdinal = _linkOrdinal++;
        var clientAddress = new TransportAddress(LoopbackHost, ClientPortBase + clientOrdinal);

        var clientLink = new LoopbackLink(
            this,
            NextSessionId(),
            clientAddress,
            listener.LocalAddress,
            Options,
            DeterministicRandom.Create(Mix(Options.FaultSeed ^ clientFaultSeed, clientOrdinal))
        );

        var serverLink = new LoopbackLink(
            this,
            NextSessionId(),
            listener.LocalAddress,
            clientAddress,
            Options,
            DeterministicRandom.Create(Mix(Options.FaultSeed, serverOrdinal))
        );

        clientLink.Peer = serverLink;
        serverLink.Peer = clientLink;

        _links.Add(clientLink);
        _links.Add(serverLink);

        return (new LoopbackSession(clientLink), new LoopbackSession(serverLink));
    }

    /// <summary>Splits one payload into packets, applies fault injection, and schedules the survivors.</summary>
    /// <param name="source">The sending endpoint.</param>
    /// <param name="target">The receiving endpoint.</param>
    /// <param name="channel">The channel the payload belongs to.</param>
    /// <param name="sequence">The per-channel sequence number.</param>
    /// <param name="message">The payload and its delivery mode.</param>
    /// <param name="attempt">The transmission attempt, starting at one.</param>
    /// <param name="origin">The virtual time the payload's one-way delay starts from.</param>
    internal void Transmit(
        LoopbackLink source,
        LoopbackLink target,
        ChannelKind channel,
        uint sequence,
        OutboundMessage message,
        int attempt,
        TimeSpan origin
    )
    {
        var mtu = Options.MaxTransmissionUnit;
        var fragmentCount = Math.Max(1, (message.Payload.Length + mtu - 1) / mtu);
        var reliable = SendOptions.IsReliable(message.Delivery);
        var retransmit = false;
        var lostWholeMessage = false;

        for (var index = 0; index < fragmentCount; index++)
        {
            var offset = index * mtu;
            var length = Math.Min(mtu, message.Payload.Length - offset);

            if (attempt > 1)
            {
                Record(source, channel, sequence, index, fragmentCount, length, TransportTraceEvent.Retransmitted);
            }

            var faults = Draw(source);

            if (faults.Lost)
            {
                source.Metrics.AddLost();
                Record(source, channel, sequence, index, fragmentCount, length, TransportTraceEvent.Dropped);

                if (reliable)
                {
                    retransmit = true;
                }
                else
                {
                    // An unreliable message cannot be repaired: one lost fragment means the whole
                    // message is undeliverable, so the receiver abandons it instead of holding a
                    // reassembly that can never complete.
                    lostWholeMessage = true;
                }

                continue;
            }

            Schedule(
                source,
                target,
                channel,
                message,
                sequence,
                index,
                fragmentCount,
                offset,
                length,
                origin,
                faults.DelayTicks,
                ref _packetOrdinal
            );
            source.Metrics.AddSent(length);

            if (!faults.Duplicate)
            {
                continue;
            }

            Record(source, channel, sequence, index, fragmentCount, length, TransportTraceEvent.Duplicated);
            Schedule(
                source,
                target,
                channel,
                message,
                sequence,
                index,
                fragmentCount,
                offset,
                length,
                origin,
                faults.DelayTicks + faults.DuplicateDelayTicks,
                ref _packetOrdinal
            );
            source.Metrics.AddSent(length);
        }

        if (lostWholeMessage)
        {
            target.Abort(channel, sequence);
        }

        if (retransmit)
        {
            source.RequestRetransmit(channel, message.Delivery, sequence, message.Payload, attempt);
        }
    }

    /// <summary>Records that a reliable payload exhausted its transmission attempts.</summary>
    /// <param name="link">The sending endpoint.</param>
    /// <param name="channel">The channel of the payload.</param>
    /// <param name="sequence">The per-channel sequence number.</param>
    /// <param name="fragmentIndex">The zero-based fragment index.</param>
    /// <param name="fragmentCount">The number of fragments in the message.</param>
    /// <param name="bytes">The packet length in bytes.</param>
    internal void TraceDropped(
        LoopbackLink link,
        ChannelKind channel,
        uint sequence,
        int fragmentIndex,
        int fragmentCount,
        int bytes
    ) => Record(link, channel, sequence, fragmentIndex, fragmentCount, bytes, TransportTraceEvent.Dropped);

    /// <summary>Records the close of a link once.</summary>
    /// <param name="link">The endpoint that closed.</param>
    /// <param name="reason">Why it closed.</param>
    internal void CloseLink(LoopbackLink link, TransportCloseReason reason)
    {
        if (link.IsClosed)
        {
            return;
        }

        link.Close(reason);
        Record(link, ChannelKind.Control, 0, 0, 1, 0, TransportTraceEvent.Closed);
    }

    private void Schedule(
        LoopbackLink source,
        LoopbackLink target,
        ChannelKind channel,
        OutboundMessage message,
        uint sequence,
        int fragmentIndex,
        int fragmentCount,
        int offset,
        int length,
        TimeSpan origin,
        long delayTicks,
        ref ulong packetOrdinal
    )
    {
        packetOrdinal++;

        _inFlight.Add(
            new LoopbackPacket
            {
                Source = source,
                Target = target,
                Channel = channel,
                Delivery = message.Delivery,
                Sequence = sequence,
                FragmentIndex = fragmentIndex,
                FragmentCount = fragmentCount,
                TotalLength = message.Payload.Length,
                Payload = message.Payload,
                Offset = offset,
                Length = length,
                OneWayTicks = delayTicks,
                DeliveryTicks = Math.Max(Now.Ticks, origin.Ticks + delayTicks),
                Ordinal = packetOrdinal,
            }
        );

        Record(source, channel, sequence, fragmentIndex, fragmentCount, length, TransportTraceEvent.Scheduled);
    }

    private void DeliverDue()
    {
        if (_inFlight.Count == 0)
        {
            return;
        }

        _inFlight.Sort(
            static (left, right) =>
            {
                var byTime = left.DeliveryTicks.CompareTo(right.DeliveryTicks);
                return byTime != 0 ? byTime : left.Ordinal.CompareTo(right.Ordinal);
            }
        );

        var due = 0;
        while (due < _inFlight.Count && _inFlight[due].DeliveryTicks <= Now.Ticks)
        {
            due++;
        }

        if (due == 0)
        {
            return;
        }

        var packets = _inFlight.GetRange(0, due);
        _inFlight.RemoveRange(0, due);

        foreach (var packet in packets)
        {
            Deliver(packet);
        }
    }

    private void Deliver(LoopbackPacket packet)
    {
        var source = packet.Source;
        var target = packet.Target;

        if (source.IsClosed || target.IsClosed)
        {
            Record(
                source,
                packet.Channel,
                packet.Sequence,
                packet.FragmentIndex,
                packet.FragmentCount,
                packet.Length,
                TransportTraceEvent.Dropped
            );
            return;
        }

        target.Metrics.AddReceived(packet.Length);

        if (packet.FragmentIndex == 0 && SendOptions.IsReliable(packet.Delivery))
        {
            var oneWayMilliseconds = (int)(packet.OneWayTicks / TimeSpan.TicksPerMillisecond);
            source.RoundTrip.Observe(oneWayMilliseconds * 2);
        }

        var fragment = new InboundFragment(
            packet.Channel,
            packet.Delivery,
            packet.Sequence,
            packet.FragmentIndex,
            packet.FragmentCount,
            packet.TotalLength,
            packet.Payload,
            packet.Offset,
            packet.Length
        );

        var result = target.Accept(fragment);

        switch (result)
        {
            case InboundAcceptResult.Duplicate:
                target.Metrics.AddDeduplicated();
                Record(
                    target,
                    packet.Channel,
                    packet.Sequence,
                    packet.FragmentIndex,
                    packet.FragmentCount,
                    packet.Length,
                    TransportTraceEvent.SuppressedDuplicate
                );
                return;

            case InboundAcceptResult.Discarded:
                Record(
                    target,
                    packet.Channel,
                    packet.Sequence,
                    packet.FragmentIndex,
                    packet.FragmentCount,
                    packet.Length,
                    TransportTraceEvent.Discarded
                );
                return;

            case InboundAcceptResult.Malformed:
                target.Metrics.AddLost();
                Record(
                    target,
                    packet.Channel,
                    packet.Sequence,
                    packet.FragmentIndex,
                    packet.FragmentCount,
                    packet.Length,
                    TransportTraceEvent.Malformed
                );
                return;

            case InboundAcceptResult.ProtocolError:
                target.Metrics.AddLost();
                Record(
                    target,
                    packet.Channel,
                    packet.Sequence,
                    packet.FragmentIndex,
                    packet.FragmentCount,
                    packet.Length,
                    TransportTraceEvent.Dropped
                );

                // A reliable message the receiver cannot accept is a broken contract, not a dropped
                // datagram: close so both applications observe the failure instead of wedging.
                CloseLink(target, TransportCloseReason.ProtocolError);
                return;

            case InboundAcceptResult.Dropped:
                target.Metrics.AddLost();
                Record(
                    target,
                    packet.Channel,
                    packet.Sequence,
                    packet.FragmentIndex,
                    packet.FragmentCount,
                    packet.Length,
                    TransportTraceEvent.Dropped
                );
                return;
        }

        Record(
            target,
            packet.Channel,
            packet.Sequence,
            packet.FragmentIndex,
            packet.FragmentCount,
            packet.Length,
            TransportTraceEvent.Delivered
        );

        if (result == InboundAcceptResult.Enqueued)
        {
            target.ReceiveSignal.Set();
        }
    }

    /// <summary>Draws the fault outcome for one packet transmission.</summary>
    /// <remarks>
    /// Every draw happens in a fixed order for every packet, so the fault stream advances identically
    /// regardless of which faults actually trigger. Probabilities only decide how a drawn value is
    /// interpreted; they never decide whether a draw happens.
    /// </remarks>
    private FaultOutcome Draw(LoopbackLink source)
    {
        ref var random = ref source.Faults;

        var lossDraw = random.NextInt32(1000);
        var duplicateDraw = random.NextInt32(1000);
        var jitterDraw = random.NextInt32((int)_jitterMilliseconds + 1);
        var reorderDraw = random.NextInt32(1000);
        var reorderScale = random.NextInt32(4) + 1;
        var duplicateJitterDraw = random.NextInt32((int)_jitterMilliseconds + 1);

        var reordered = reorderDraw < Options.ReorderPermille;
        var delayTicks =
            Options.Latency.Ticks
            + (jitterDraw * TimeSpan.TicksPerMillisecond)
            + (reordered ? reorderScale * _reorderDelayTicks : 0);

        var duplicated = duplicateDraw < Options.DuplicationPermille;
        var duplicateDelayTicks = duplicated
            ? delayTicks + (1 + duplicateJitterDraw) * TimeSpan.TicksPerMillisecond
            : 0;

        return new FaultOutcome(lossDraw < Options.LossPermille, duplicated, delayTicks, duplicateDelayTicks);
    }

    private SessionId NextSessionId()
    {
        _sessionOrdinal++;
        var random = DeterministicRandom.Create(Mix(Options.FaultSeed, _sessionOrdinal));

        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, random.NextUInt64());
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], random.NextUInt64());

        // Shape the bytes like a random UUID so ids stay valid if they are ever logged or encoded.
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);

        return new SessionId(new Guid(bytes));
    }

    private static ulong Mix(ulong seed, int ordinal) => seed ^ (unchecked((ulong)ordinal + 1) * 0x9E3779B97F4A7C15UL);

    private void Record(
        LoopbackLink link,
        ChannelKind channel,
        uint sequence,
        int fragmentIndex,
        int fragmentCount,
        int bytes,
        TransportTraceEvent traceEvent
    )
    {
        if (!Options.RecordTrace)
        {
            return;
        }

        Trace.Record(
            new TransportTraceEntry(Now, link.Id, channel, sequence, fragmentIndex, fragmentCount, bytes, traceEvent)
        );
    }

    /// <summary>One packet's fault outcome.</summary>
    /// <param name="Lost">Whether the packet is lost.</param>
    /// <param name="Duplicate">Whether a second copy is scheduled.</param>
    /// <param name="DelayTicks">The delay applied to the first copy.</param>
    /// <param name="DuplicateDelayTicks">The delay applied to the copy.</param>
    private readonly record struct FaultOutcome(bool Lost, bool Duplicate, long DelayTicks, long DuplicateDelayTicks);
}
