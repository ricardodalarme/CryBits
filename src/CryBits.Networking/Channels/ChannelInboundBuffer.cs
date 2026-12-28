using System.Diagnostics;
using CryBits.Networking.Abstractions;

namespace CryBits.Networking.Channels;

/// <summary>
/// The bounded receive buffer of one channel, including reassembly and sequencing.
/// </summary>
/// <remarks>
/// <para>
/// Resequencing follows the message's own <see cref="DeliveryMode"/>. Reliable ordered messages are
/// released in sequence order and later messages wait in a bounded map; unordered reliable messages
/// are released on arrival but never twice; unreliable sequenced messages are released only when newer
/// than the last released one; unreliable messages are released on arrival.
/// </para>
/// <para>
/// The capacity is the receive window in messages, and it covers everything the channel holds:
/// payloads ready for the application, complete messages waiting for their ordered turn, partially
/// reassembled messages, and messages the peer has scheduled but not yet delivered. A slot is reserved
/// when the sender commits a message and released when that message is delivered to the application or
/// discarded, so <c>messages + ordered + in-flight</c> can never exceed the capacity.
/// </para>
/// <para>
/// A reliable message is never discarded here. If one cannot be accepted the buffer reports
/// <see cref="InboundAcceptResult.ProtocolError"/> and the transport closes the session, because
/// silently dropping a reliable message would wedge the ordered stream with no way to recover.
/// </para>
/// </remarks>
internal sealed class ChannelInboundBuffer
{
    /// <summary>The largest single message this buffer reassembles, in bytes.</summary>
    internal const int MaxAssemblyLength = 1 << 20;

    /// <summary>The largest total bytes of partially reassembled messages this buffer holds.</summary>
    internal const int MaxAssemblyBytes = 8 << 20;

    private readonly Queue<byte[]> _messages = new();
    private readonly Dictionary<uint, FragmentAssembly> _assemblies = [];
    private readonly Dictionary<uint, byte[]> _ordered = [];
    private readonly HashSet<uint> _reserved = [];
    private readonly HashSet<uint> _delivered = [];
    private readonly HashSet<uint> _aborted = [];
    private readonly int _capacity;

    private uint _nextOrdered = 1;
    private uint _lastSequenced;
    private uint _highestSequence;
    private int _assemblyBytes;
    private bool _hasSequenced;
    private bool _hasHighest;

    /// <summary>Creates the buffer for <paramref name="channel"/>.</summary>
    /// <param name="channel">The channel this buffer serves.</param>
    /// <param name="capacity">The receive window in messages.</param>
    public ChannelInboundBuffer(ChannelKind channel, int capacity)
    {
        Channel = channel;
        _capacity = capacity;
    }

    /// <summary>The channel this buffer serves.</summary>
    public ChannelKind Channel { get; }

    /// <summary>The number of messages the peer may still schedule before the window is full.</summary>
    public int FreeSlots => _capacity - _messages.Count - _reserved.Count;

    /// <summary>The number of partially reassembled messages currently held.</summary>
    public int AssemblyCount => _assemblies.Count;

    /// <summary>Reserves one receive-window slot for <paramref name="sequence"/>.</summary>
    /// <param name="sequence">The per-channel message sequence the sender is about to transmit.</param>
    /// <returns><see langword="true"/> when the message now owns a slot.</returns>
    /// <remarks>Reserving the same sequence twice is a no-op, so duplicate and retransmitted fragments stay inside one slot.</remarks>
    public bool TryReserve(uint sequence)
    {
        if (_reserved.Contains(sequence))
        {
            return true;
        }

        if (FreeSlots <= 0)
        {
            return false;
        }

        _reserved.Add(sequence);
        return true;
    }

    /// <summary>Reserves one slot, throwing when the window is full.</summary>
    /// <param name="sequence">The sequence to reserve.</param>
    /// <exception cref="InvalidOperationException">The window is full; the caller must consult <see cref="FreeSlots"/> first.</exception>
    public void Reserve(uint sequence)
    {
        if (!TryReserve(sequence))
        {
            throw new InvalidOperationException(
                $"The {Channel} receive window is full; the sender must check {nameof(FreeSlots)}."
            );
        }
    }

    /// <summary>Abandons a message the sender knows can never arrive intact.</summary>
    /// <param name="sequence">The sequence of the abandoned message.</param>
    /// <remarks>
    /// An unreliable message with a lost fragment can never reassemble, so the sender releases its slot
    /// immediately instead of leaking receive-window state. Any fragment of the message that still
    /// arrives is discarded without being counted as loss again.
    /// </remarks>
    public void Abort(uint sequence)
    {
        _reserved.Remove(sequence);
        RemoveAssembly(sequence);
        _ordered.Remove(sequence);
        _aborted.Add(sequence);
        TrackHighest(sequence);
        PruneAborted();
    }

    /// <summary>Accepts one fragment, reassembling and sequencing it.</summary>
    /// <param name="fragment">The received fragment.</param>
    /// <returns>Whether the fragment completed a deliverable message, was buffered, or was discarded.</returns>
    public InboundAcceptResult Accept(in InboundFragment fragment)
    {
        var reliable = SendOptions.IsReliable(fragment.Delivery);

        if (!IsWellFormed(in fragment))
        {
            return Reject(fragment.Sequence, reliable, InboundAcceptResult.Malformed);
        }

        if (reliable && _delivered.Contains(fragment.Sequence))
        {
            _reserved.Remove(fragment.Sequence);
            return InboundAcceptResult.Duplicate;
        }

        if (_aborted.Contains(fragment.Sequence))
        {
            return InboundAcceptResult.Discarded;
        }

        byte[] message;
        if (fragment.FragmentCount == 1)
        {
            message = fragment.Payload;
        }
        else
        {
            if (!_assemblies.TryGetValue(fragment.Sequence, out var assembly))
            {
                if (
                    _assemblies.Count >= _capacity
                    || fragment.TotalLength > MaxAssemblyLength
                    || _assemblyBytes + fragment.TotalLength > MaxAssemblyBytes
                )
                {
                    return Reject(fragment.Sequence, reliable, InboundAcceptResult.Malformed);
                }

                assembly = new FragmentAssembly(fragment.FragmentCount, fragment.TotalLength, fragment.Delivery);
                _assemblies.Add(fragment.Sequence, assembly);
                _assemblyBytes += fragment.TotalLength;
            }
            else if (!assembly.Matches(fragment.FragmentCount, fragment.TotalLength))
            {
                return Reject(fragment.Sequence, reliable, InboundAcceptResult.Malformed);
            }

            assembly.Add(fragment);
            if (!assembly.IsComplete)
            {
                TrackHighest(fragment.Sequence);
                PruneAssemblies();
                return InboundAcceptResult.Buffered;
            }

            message = assembly.Assemble();
            RemoveAssembly(fragment.Sequence);
        }

        TrackHighest(fragment.Sequence);
        PruneAssemblies();
        PruneDelivered();

        var result = Complete(fragment.Sequence, fragment.Delivery, message);

        Debug.Assert(
            _messages.Count + _reserved.Count <= _capacity,
            "The receive window accepted more than its capacity."
        );
        Debug.Assert(
            _messages.Count + _ordered.Count <= _capacity,
            "The receive queue and the reorder map exceed the receive window."
        );

        return result;
    }

    /// <summary>Takes the next complete payload, if any.</summary>
    /// <param name="payload">The next payload.</param>
    /// <returns><see langword="true"/> when a payload was dequeued.</returns>
    public bool TryDequeue(out ReadOnlyMemory<byte> payload)
    {
        if (_messages.Count == 0)
        {
            payload = ReadOnlyMemory<byte>.Empty;
            return false;
        }

        payload = _messages.Dequeue();
        return true;
    }

    /// <summary>Discards everything the channel holds, including partial messages and window reservations.</summary>
    public void Clear()
    {
        _messages.Clear();
        _assemblies.Clear();
        _ordered.Clear();
        _reserved.Clear();
        _delivered.Clear();
        _aborted.Clear();
        _assemblyBytes = 0;
    }

    private InboundAcceptResult Complete(uint sequence, DeliveryMode delivery, byte[] message) =>
        delivery switch
        {
            DeliveryMode.ReliableOrdered => AcceptOrdered(sequence, message),
            DeliveryMode.ReliableUnordered => AcceptUnordered(sequence, message),
            DeliveryMode.UnreliableSequenced => AcceptSequenced(sequence, message),
            _ => EnqueueUnreliable(sequence, message),
        };

    private InboundAcceptResult AcceptOrdered(uint sequence, byte[] message)
    {
        if (IsOlder(sequence, _nextOrdered))
        {
            _reserved.Remove(sequence);
            return InboundAcceptResult.Duplicate;
        }

        if (sequence != _nextOrdered)
        {
            if (_ordered.Count >= _capacity)
            {
                return Reject(sequence, reliable: true, InboundAcceptResult.ProtocolError);
            }

            _ordered[sequence] = message;
            return InboundAcceptResult.Buffered;
        }

        var result = EnqueueReserved(sequence, message);
        if (result != InboundAcceptResult.Enqueued)
        {
            return result;
        }

        _delivered.Add(sequence);
        _nextOrdered++;

        while (_ordered.Remove(_nextOrdered, out var buffered))
        {
            result = EnqueueReserved(_nextOrdered, buffered);
            if (result != InboundAcceptResult.Enqueued)
            {
                return result;
            }

            _delivered.Add(_nextOrdered);
            _nextOrdered++;
        }

        PruneDelivered();
        return InboundAcceptResult.Enqueued;
    }

    private InboundAcceptResult AcceptUnordered(uint sequence, byte[] message)
    {
        if (!_delivered.Add(sequence))
        {
            _reserved.Remove(sequence);
            return InboundAcceptResult.Duplicate;
        }

        var result = EnqueueReserved(sequence, message);
        if (result != InboundAcceptResult.Enqueued)
        {
            _delivered.Remove(sequence);
        }

        PruneDelivered();
        return result;
    }

    private InboundAcceptResult AcceptSequenced(uint sequence, byte[] message)
    {
        if (_hasSequenced)
        {
            if (sequence == _lastSequenced)
            {
                _reserved.Remove(sequence);
                return InboundAcceptResult.Duplicate;
            }

            if (!IsNewer(sequence, _lastSequenced))
            {
                _reserved.Remove(sequence);
                return InboundAcceptResult.Dropped;
            }
        }

        _hasSequenced = true;
        _lastSequenced = sequence;
        return EnqueueUnreliable(sequence, message);
    }

    private InboundAcceptResult EnqueueReserved(uint sequence, byte[] message)
    {
        if (!_reserved.Remove(sequence))
        {
            // A reliable message without a reserved slot means the window accounting was bypassed.
            return InboundAcceptResult.ProtocolError;
        }

        _messages.Enqueue(message);
        return InboundAcceptResult.Enqueued;
    }

    private InboundAcceptResult EnqueueUnreliable(uint sequence, byte[] message)
    {
        if (!_reserved.Remove(sequence))
        {
            // A duplicate copy arrives without its own slot; it may only use remaining window space.
            if (FreeSlots <= 0)
            {
                return InboundAcceptResult.Dropped;
            }
        }

        _messages.Enqueue(message);
        return InboundAcceptResult.Enqueued;
    }

    private InboundAcceptResult Reject(uint sequence, bool reliable, InboundAcceptResult result)
    {
        _reserved.Remove(sequence);
        RemoveAssembly(sequence);
        _ordered.Remove(sequence);

        if (!reliable)
        {
            return result;
        }

        // A reliable message can never be discarded at the receiver: closing is the only honest signal.
        return InboundAcceptResult.ProtocolError;
    }

    private void RemoveAssembly(uint sequence)
    {
        if (_assemblies.Remove(sequence, out var assembly))
        {
            _assemblyBytes -= assembly.TotalLength;
        }
    }

    private void TrackHighest(uint sequence)
    {
        if (!_hasHighest || IsNewer(sequence, _highestSequence))
        {
            _highestSequence = sequence;
            _hasHighest = true;
        }
    }

    private void PruneDelivered()
    {
        if (_delivered.Count <= _capacity * 4 || !_hasHighest)
        {
            return;
        }

        var floor = _highestSequence - (uint)(_capacity * 2);
        _delivered.RemoveWhere(sequence => IsOlder(sequence, floor));
    }

    /// <summary>
    /// Drops partial messages that can no longer complete.
    /// </summary>
    /// <remarks>
    /// Reliable messages are never pruned: their missing fragments are retransmitted, and discarding a
    /// partial message would wedge the ordered stream. Unreliable messages are pruned once their
    /// sequence falls outside the window, so a lossy fragmented flood cannot accumulate assemblies.
    /// </remarks>
    private void PruneAssemblies()
    {
        if (_assemblies.Count == 0 || !_hasHighest)
        {
            return;
        }

        var floor = _highestSequence - (uint)(_capacity * 2);
        List<uint>? stale = null;

        foreach (var pair in _assemblies)
        {
            if (SendOptions.IsReliable(pair.Value.Delivery) || !IsOlder(pair.Key, floor))
            {
                continue;
            }

            (stale ??= []).Add(pair.Key);
        }

        if (stale is null)
        {
            return;
        }

        foreach (var sequence in stale)
        {
            RemoveAssembly(sequence);
        }
    }

    private void PruneAborted()
    {
        if (_aborted.Count <= _capacity * 4 || !_hasHighest)
        {
            return;
        }

        var floor = _highestSequence - (uint)(_capacity * 2);
        _aborted.RemoveWhere(sequence => IsOlder(sequence, floor));
    }

    private static bool IsWellFormed(in InboundFragment fragment) =>
        fragment.FragmentCount > 0
        && (fragment.FragmentCount == 1 || fragment.TotalLength > 0)
        && fragment.FragmentIndex >= 0
        && fragment.FragmentIndex < fragment.FragmentCount
        && fragment.TotalLength >= 0
        && fragment.Offset >= 0
        && fragment.Offset <= fragment.TotalLength
        && fragment.Length >= 0
        && fragment.Length <= fragment.TotalLength - fragment.Offset
        && (fragment.FragmentCount > 1 || (fragment.Offset == 0 && fragment.Length == fragment.TotalLength));

    private static bool IsNewer(uint candidate, uint reference) => unchecked((int)(candidate - reference)) > 0;

    private static bool IsOlder(uint candidate, uint reference) => unchecked((int)(candidate - reference)) < 0;
}
