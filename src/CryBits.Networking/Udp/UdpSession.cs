using CryBits.Core.Determinism;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Channels;
using LiteNetLib;
using System.Buffers.Binary;
using System.Threading.Channels;

namespace CryBits.Networking.Udp;

/// <summary>One LiteNetLib peer behind the transport contract.</summary>
internal sealed class UdpSession : ISessionChannel
{
    /// <summary>The largest message a session sends or reassembles, in bytes.</summary>
    internal const int MaxMessageLength = 1 << 20;

    private const int MaxInboundBytes = 16 << 20;
    private const int ChannelCount = 5;
    private const int Open = -1;

    private static readonly TimeSpan DrainPoll = TimeSpan.FromMilliseconds(20);

    private static readonly object[] ChannelTags = [0, 1, 2, 3, 4];
    private static int _sessionOrdinal;

    private readonly NetPeer _peer;
    private readonly UdpTransportOptions _options;
    private readonly Channel<(ChannelKind Channel, byte[] Payload)> _inbound;
    private readonly AsyncSignal _progress = new();
    private readonly Lock _gate = new();
    /// <summary>How many queues' worth of senders may wait on one channel before the peer is dropped.</summary>
    private const int MaxWaitingPerCapacity = 8;

    private readonly int[] _pending = new int[ChannelCount];
    private readonly int[] _waiting = new int[ChannelCount];
    private readonly DeliveryMode?[] _bound = new DeliveryMode?[ChannelCount];

    private Task? _closing;
    private int _closeReason = Open;
    private int _inboundBytes;
    private long _bytesSent;
    private long _bytesReceived;
    private long _packetsSent;
    private long _packetsReceived;
    private long _dropped;

    public UdpSession(NetPeer peer, UdpTransportOptions options)
    {
        _peer = peer;
        _options = options;
        _inbound = System.Threading.Channels.Channel.CreateBounded<(ChannelKind, byte[])>(options.InboundCapacity);
        Id = NextSessionId();
    }

    /// <summary>Completes when the handshake succeeds, and fails when it does not.</summary>
    public TaskCompletionSource Connected { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Releases what the session owns beyond its peer, after it closed.</summary>
    public Action? Release { get; set; }

    public SessionId Id { get; }

    public TransportCapabilities Capabilities => TransportCapabilities.UnreliableSnapshots;

    public string? RemoteAddress => _peer.Address.ToString();

    /// <summary>The source endpoint including the UDP port, used for pending-owner binding.</summary>
    internal string RemoteEndPoint => $"{_peer.Address}:{_peer.Port}";

    /// <summary>The peer's IP address, used to classify loopback sources.</summary>
    internal System.Net.IPAddress PeerAddress => _peer.Address;

    /// <inheritdoc />
    public bool IsTrustedLoopback { get; private set; }

    /// <summary>Marks this session as the local loopback trusted path.</summary>
    internal void MarkTrustedLoopback() => IsTrustedLoopback = true;

    public TransportCloseReason? CloseReason
    {
        get
        {
            var reason = Volatile.Read(ref _closeReason);
            return reason == Open ? null : (TransportCloseReason)reason;
        }
    }

    public ConnectionMetrics Metrics => new(
        Interlocked.Read(ref _bytesSent),
        Interlocked.Read(ref _bytesReceived),
        Interlocked.Read(ref _packetsSent),
        Interlocked.Read(ref _packetsReceived),
        _peer.Statistics.PacketLoss + Interlocked.Read(ref _dropped),
        _peer.RoundTripTime,
        JitterMilliseconds: 0);

    public async ValueTask SendAsync(ReadOnlyMemory<byte> payload, SendOptions options, CancellationToken ct)
    {
        if (!SendOptions.IsDefined(options.Channel))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Channel, "The channel is not defined.");
        }

        if (!SendOptions.IsDefined(options.Delivery))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Delivery, "The delivery mode is not defined.");
        }

        ct.ThrowIfCancellationRequested();
        EnsureOpen();

        if (payload.Length > MaxMessageLength)
        {
            throw Unsupported($"A message of {payload.Length} bytes exceeds the limit of {MaxMessageLength} bytes.");
        }

        var slot = (int)options.Channel;
        lock (_gate)
        {
            if (_bound[slot] is { } bound && bound != options.Delivery)
            {
                throw TransportException.DeliveryModeConflict(options.Channel, bound, options.Delivery);
            }

            _bound[slot] = options.Delivery;
        }

        if (SendOptions.IsReliable(options.Delivery))
        {
            await ReserveAsync(options.Channel, ct).ConfigureAwait(false);
            var method = options.Delivery == DeliveryMode.ReliableOrdered
                ? DeliveryMethod.ReliableOrdered
                : DeliveryMethod.ReliableUnordered;
            _peer.SendWithDeliveryEvent(payload.Span, (byte)slot, method, ChannelTags[slot]);
        }
        else
        {
            SendUnreliable(payload.Span, slot, options.Delivery);
        }

        Interlocked.Increment(ref _packetsSent);
        Interlocked.Add(ref _bytesSent, payload.Length);
    }

    public async ValueTask<TransportReceiveResult> ReceiveAsync(CancellationToken ct)
    {
        while (await _inbound.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
        {
            if (_inbound.Reader.TryRead(out var message))
            {
                Interlocked.Add(ref _inboundBytes, -message.Payload.Length);
                return TransportReceiveResult.Ok(message.Channel, message.Payload);
            }
        }

        return TransportReceiveResult.Fail(new TransportError(
            TransportErrorCode.Closed,
            $"The session closed. Reason: {CloseReason}."));
    }

    public ValueTask CloseAsync(TransportCloseReason reason)
    {
        lock (_gate)
        {
            _closing ??= CloseCoreAsync(reason);
            return new ValueTask(_closing);
        }
    }

    public ValueTask DisposeAsync() => CloseAsync(TransportCloseReason.Normal);

    /// <summary>Records the first close reason, ends the receive queue and wakes waiting senders.</summary>
    internal void Complete(TransportCloseReason reason)
    {
        if (Interlocked.CompareExchange(ref _closeReason, (int)reason, Open) != Open)
        {
            return;
        }

        _inbound.Writer.TryComplete();
        _progress.Set();
    }

    /// <summary>Runs on a network thread when the peer has acknowledged one reliable message.</summary>
    internal void Delivered(object? tag)
    {
        if (tag is int slot)
        {
            Interlocked.Decrement(ref _pending[slot]);
            _progress.Set();
        }
    }

    /// <summary>Runs on a network thread. It only queues.</summary>
    internal void Received(NetPacketReader reader, byte channelNumber, DeliveryMethod method)
    {
        if (CloseReason is not null)
        {
            return;
        }

        // LiteNetLib does not carry the channel of an unreliable packet, so the first byte does.
        if (method == DeliveryMethod.Unreliable)
        {
            if (reader.AvailableBytes < 1)
            {
                Abort();
                return;
            }

            channelNumber = reader.GetByte();
        }

        if (channelNumber >= ChannelCount || reader.AvailableBytes > MaxMessageLength)
        {
            Abort();
            return;
        }

        var payload = reader.GetRemainingBytes();
        var fits = Interlocked.Add(ref _inboundBytes, payload.Length) <= MaxInboundBytes;

        if (fits && _inbound.Writer.TryWrite(((ChannelKind)channelNumber, payload)))
        {
            Interlocked.Increment(ref _packetsReceived);
            Interlocked.Add(ref _bytesReceived, payload.Length);
            return;
        }

        Interlocked.Add(ref _inboundBytes, -payload.Length);
        Interlocked.Increment(ref _dropped);

        if (method is DeliveryMethod.ReliableOrdered or DeliveryMethod.ReliableUnordered)
        {
            Abort();
        }
    }

    private void Abort()
    {
        Complete(TransportCloseReason.ProtocolError);
        _peer.Disconnect([(byte)TransportCloseReason.ProtocolError]);
    }

    private void SendUnreliable(ReadOnlySpan<byte> payload, int slot, DeliveryMode delivery)
    {
        try
        {
            if (delivery == DeliveryMode.UnreliableSequenced)
            {
                _peer.Send(payload, (byte)slot, DeliveryMethod.Sequenced);
                return;
            }

            var framed = new byte[payload.Length + 1];
            framed[0] = (byte)slot;
            payload.CopyTo(framed.AsSpan(1));
            _peer.Send(framed, (byte)slot, DeliveryMethod.Unreliable);
        }
        catch (TooBigPacketException exception)
        {
            var limit = delivery == DeliveryMode.UnreliableSequenced
                ? _peer.GetMaxSinglePacketSize(DeliveryMethod.Sequenced)
                : _peer.GetMaxSinglePacketSize(DeliveryMethod.Unreliable) - 1;

            throw new TransportException(
                new TransportError(
                    TransportErrorCode.Unsupported,
                    $"An unreliable message of {payload.Length} bytes does not fit one packet. " +
                    $"This connection carries at most {limit} bytes unreliably. Send less, or use a reliable mode."),
                exception);
        }
    }

    private async ValueTask ReserveAsync(ChannelKind channel, CancellationToken ct)
    {
        var slot = (int)channel;
        var capacity = _options.SendQueue.Capacity;
        var waits = false;

        try
        {
            while (true)
            {
                // Take the signal before looking, so an acknowledgement in between is not lost.
                var progress = _progress.WaitAsync(ct);
                EnsureOpen();

                lock (_gate)
                {
                    if (Volatile.Read(ref _pending[slot]) < capacity)
                    {
                        Interlocked.Increment(ref _pending[slot]);
                        return;
                    }
                }

                if (_options.SendQueue.Backpressure == BackpressurePolicy.Reject)
                {
                    throw TransportException.Backpressure(channel, capacity);
                }

                // Senders that do not await would pile messages up without end behind a slow reader.
                if (!waits)
                {
                    waits = true;
                    if (Interlocked.Increment(ref _waiting[slot]) > (long)capacity * MaxWaitingPerCapacity)
                    {
                        Complete(TransportCloseReason.Timeout);
                        _peer.Disconnect([(byte)TransportCloseReason.Timeout]);
                        throw TransportException.Backpressure(channel, capacity);
                    }
                }

                await progress.ConfigureAwait(false);
            }
        }
        finally
        {
            if (waits)
            {
                Interlocked.Decrement(ref _waiting[slot]);
            }
        }
    }

    private async Task CloseCoreAsync(TransportCloseReason reason)
    {
        await Task.Yield();

        if (reason is TransportCloseReason.Normal or TransportCloseReason.ServerShutdown)
        {
            await DrainAsync().ConfigureAwait(false);
        }

        Complete(reason);
        _peer.Disconnect([(byte)reason]);
        Release?.Invoke();
    }

    /// <summary>Waits for acknowledgements until none are missing, they stop coming, or the limit passes.</summary>
    private async Task DrainAsync()
    {
        var drain = new CloseDrain(TimeProvider.System, _options.CloseDrainTimeout, _options.CloseDrainLimit);

        while (true)
        {
            var progress = _progress.WaitAsync(CancellationToken.None);

            if (CloseReason is not null || !HasPending() || drain.GivesUp(Outstanding()))
            {
                return;
            }

            // A fragmented message raises no event until all of it arrived, so look again regularly.
            await progress.WaitAsync(DrainPoll, TimeProvider.System)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Unacknowledged messages plus the fragments still waiting to enter the send window.</summary>
    private int Outstanding()
    {
        var count = 0;
        for (var slot = 0; slot < ChannelCount; slot++)
        {
            count += Volatile.Read(ref _pending[slot])
                + _peer.GetPacketsCountInReliableQueue((byte)slot, ordered: true)
                + _peer.GetPacketsCountInReliableQueue((byte)slot, ordered: false);
        }

        return count;
    }

    private bool HasPending()
    {
        for (var slot = 0; slot < ChannelCount; slot++)
        {
            if (Volatile.Read(ref _pending[slot]) > 0)
            {
                return true;
            }
        }

        return false;
    }

    private void EnsureOpen()
    {
        if (CloseReason is { } reason)
        {
            throw TransportException.Closed(reason);
        }

        if (Volatile.Read(ref _closing) is not null)
        {
            throw TransportException.Closed(TransportCloseReason.Normal);
        }
    }

    private static TransportException Unsupported(string message) =>
        new(new TransportError(TransportErrorCode.Unsupported, message));

    private static SessionId NextSessionId()
    {
        var ordinal = Interlocked.Increment(ref _sessionOrdinal);
        var random = DeterministicRandom.Create(unchecked(((ulong)Environment.ProcessId << 32) ^ (uint)ordinal));

        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, random.NextUInt64());
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], random.NextUInt64());
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);

        return new SessionId(new Guid(bytes));
    }
}
