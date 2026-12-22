using CryBits.Networking.Abstractions;

namespace CryBits.Networking.Channels;

/// <summary>
/// The bounded send queue of one channel.
/// </summary>
/// <remarks>
/// The queue owns the channel's backpressure policy and the wake-up bookkeeping for senders waiting on
/// a slot. Each channel has its own queue, so a full queue can never block work on another channel.
/// </remarks>
internal sealed class ChannelOutboundQueue
{
    private readonly Lock _gate = new();
    private readonly Queue<OutboundMessage> _messages;
    private readonly List<TaskCompletionSource<bool>> _waiters = [];
    private readonly ChannelQueueOptions _options;
    private bool _closed;
    private TransportCloseReason _closeReason;

    /// <summary>Creates a queue for <paramref name="channel"/> with its bounded settings.</summary>
    /// <param name="channel">The channel this queue belongs to.</param>
    /// <param name="options">The capacity and backpressure policy.</param>
    public ChannelOutboundQueue(ChannelKind channel, ChannelQueueOptions options)
    {
        Channel = channel;
        _options = options;
        _messages = new Queue<OutboundMessage>(Math.Min(options.Capacity, 64));
    }

    /// <summary>The channel this queue serves.</summary>
    public ChannelKind Channel { get; }

    /// <summary>Enqueues one payload, awaiting a slot or rejecting it according to the channel policy.</summary>
    /// <param name="message">The payload and its delivery mode.</param>
    /// <param name="ct">Cancels a wait for a slot.</param>
    /// <returns>A task that completes once the payload is queued.</returns>
    /// <exception cref="TransportException">The queue is closed, or the policy rejected the payload.</exception>
    public async ValueTask EnqueueAsync(OutboundMessage message, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_closed)
            {
                throw TransportException.Closed(_closeReason);
            }

            if (_messages.Count < _options.Capacity)
            {
                _messages.Enqueue(message);
                return;
            }

            if (_options.Backpressure == BackpressurePolicy.Reject)
            {
                throw TransportException.Backpressure(Channel, _options.Capacity);
            }
        }

        while (true)
        {
            var waiter = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
            {
                if (_closed)
                {
                    throw TransportException.Closed(_closeReason);
                }

                if (_messages.Count < _options.Capacity)
                {
                    _messages.Enqueue(message);
                    return;
                }

                _waiters.Add(waiter);
            }

            try
            {
                await waiter.Task.WaitAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                lock (_gate)
                {
                    _waiters.Remove(waiter);
                }
            }
        }
    }

    /// <summary>Takes the next payload, if any.</summary>
    /// <param name="message">The dequeued payload.</param>
    /// <returns><see langword="true"/> when a payload was dequeued.</returns>
    public bool TryDequeue(out OutboundMessage message)
    {
        lock (_gate)
        {
            if (_messages.Count == 0)
            {
                message = default;
                return false;
            }

            message = _messages.Dequeue();
            return true;
        }
    }

    /// <summary>Wakes every sender waiting for a slot so it can re-check the queue.</summary>
    public void SignalSpace()
    {
        TaskCompletionSource<bool>[] waiters;
        lock (_gate)
        {
            if (_waiters.Count == 0)
            {
                return;
            }

            waiters = [.. _waiters];
            _waiters.Clear();
        }

        foreach (var waiter in waiters)
        {
            waiter.TrySetResult(true);
        }
    }

    /// <summary>Closes the queue and fails every waiting sender with <see cref="TransportErrorCode.Closed"/>.</summary>
    /// <param name="reason">Why the channel closed.</param>
    public void Close(TransportCloseReason reason)
    {
        TaskCompletionSource<bool>[] waiters;
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            _closeReason = reason;
            _messages.Clear();
            waiters = [.. _waiters];
            _waiters.Clear();
        }

        foreach (var waiter in waiters)
        {
            waiter.TrySetResult(true);
        }
    }
}
