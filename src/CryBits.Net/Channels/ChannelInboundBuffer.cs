using CryBits.Net.Abstractions;

namespace CryBits.Net.Channels;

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
/// The buffer capacity is the receive window. The sender consults <see cref="HasRoom"/> before it
/// schedules anything on the channel, so an application that stops receiving applies backpressure
/// instead of growing this queue without bound.
/// </para>
/// </remarks>
internal sealed class ChannelInboundBuffer
{
    private readonly Queue<byte[]> _messages = new();
    private readonly Dictionary<uint, FragmentAssembly> _assemblies = [];
    private readonly Dictionary<uint, byte[]> _ordered = [];
    private readonly HashSet<uint> _delivered = [];
    private readonly int _capacity;

    private uint _nextOrdered = 1;
    private uint _lastSequenced;
    private uint _highestSequence;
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

    /// <summary>Returns <see langword="true"/> when the peer may schedule another payload on this channel.</summary>
    public bool HasRoom => _messages.Count < _capacity;

    /// <summary>Accepts one fragment, reassembling and sequencing it.</summary>
    /// <param name="fragment">The received fragment.</param>
    /// <returns>Whether the fragment completed a deliverable message, was buffered, or was dropped.</returns>
    public InboundAcceptResult Accept(in InboundFragment fragment)
    {
        var reliable = SendOptions.IsReliable(fragment.Delivery);

        if (reliable && _delivered.Contains(fragment.Sequence))
        {
            return InboundAcceptResult.Dropped;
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
                assembly = new FragmentAssembly(fragment.FragmentCount, fragment.TotalLength);
                _assemblies.Add(fragment.Sequence, assembly);
            }

            assembly.Add(fragment);
            if (!assembly.IsComplete)
            {
                return InboundAcceptResult.Buffered;
            }

            message = assembly.Assemble();
            _assemblies.Remove(fragment.Sequence);
        }

        TrackHighest(fragment.Sequence);

        return fragment.Delivery switch
        {
            DeliveryMode.ReliableOrdered => AcceptOrdered(fragment.Sequence, message),
            DeliveryMode.ReliableUnordered => AcceptUnordered(fragment.Sequence, message),
            DeliveryMode.UnreliableSequenced => AcceptSequenced(fragment.Sequence, message),
            _ => Enqueue(message) ? InboundAcceptResult.Enqueued : InboundAcceptResult.Dropped,
        };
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

    /// <summary>Discards everything the channel holds, including partial messages.</summary>
    public void Clear()
    {
        _messages.Clear();
        _assemblies.Clear();
        _ordered.Clear();
        _delivered.Clear();
    }

    private InboundAcceptResult AcceptOrdered(uint sequence, byte[] message)
    {
        if (IsOlder(sequence, _nextOrdered))
        {
            return InboundAcceptResult.Dropped;
        }

        if (sequence != _nextOrdered)
        {
            if (_ordered.Count >= _capacity)
            {
                return InboundAcceptResult.Dropped;
            }

            _ordered[sequence] = message;
            return InboundAcceptResult.Buffered;
        }

        if (!Enqueue(message))
        {
            return InboundAcceptResult.Dropped;
        }

        _delivered.Add(sequence);
        _nextOrdered++;

        while (_ordered.Remove(_nextOrdered, out var buffered))
        {
            if (!Enqueue(buffered))
            {
                return InboundAcceptResult.Dropped;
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
            return InboundAcceptResult.Dropped;
        }

        PruneDelivered();
        return Enqueue(message) ? InboundAcceptResult.Enqueued : InboundAcceptResult.Dropped;
    }

    private InboundAcceptResult AcceptSequenced(uint sequence, byte[] message)
    {
        if (_hasSequenced && !IsNewer(sequence, _lastSequenced))
        {
            return InboundAcceptResult.Dropped;
        }

        _hasSequenced = true;
        _lastSequenced = sequence;
        return Enqueue(message) ? InboundAcceptResult.Enqueued : InboundAcceptResult.Dropped;
    }

    private bool Enqueue(byte[] message)
    {
        if (_messages.Count >= _capacity)
        {
            return false;
        }

        _messages.Enqueue(message);
        return true;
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

    private void PruneAssemblies()
    {
        if (_assemblies.Count <= _capacity || !_hasHighest)
        {
            return;
        }

        var floor = _highestSequence - (uint)(_capacity * 2);
        var stale = new List<uint>();

        foreach (var sequence in _assemblies.Keys)
        {
            if (IsOlder(sequence, floor))
            {
                stale.Add(sequence);
            }
        }

        foreach (var sequence in stale)
        {
            _assemblies.Remove(sequence);
        }
    }

    private static bool IsNewer(uint candidate, uint reference) => unchecked((int)(candidate - reference)) > 0;

    private static bool IsOlder(uint candidate, uint reference) => unchecked((int)(candidate - reference)) < 0;
}
