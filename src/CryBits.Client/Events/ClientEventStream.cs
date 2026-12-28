namespace CryBits.Client.Events;

/// <summary>
/// A bounded, ordered fan-out queue of <see cref="ClientEvent"/> values.
/// </summary>
/// <remarks>
/// <para>
/// The stream is the contract the user interface and the audio layer bind to. It is a single ring buffer
/// with one cursor per subscriber: publishing copies the event once, and every reader sees the same
/// events in the same order without the publisher knowing or allocating per subscriber. There is no
/// <see cref="IObservable{T}"/>, no delegate list, and no per-event object.
/// </para>
/// <para>
/// The ring is bounded so a stalled consumer cannot grow the client without limit. A reader that falls
/// more than <see cref="Capacity"/> events behind skips to the oldest retained event and counts the
/// skipped ones in <see cref="ClientEventReader.DroppedEvents"/>; it never blocks the publisher and never
/// sees an event out of order.
/// </para>
/// <para>
/// The stream is single-threaded: the client loop publishes and drains. A host that needs to hand events
/// to another thread does so at its own boundary, which keeps the game loop free of locks.
/// </para>
/// </remarks>
public sealed class ClientEventStream
{
    /// <summary>The default ring capacity, in events.</summary>
    public const int DefaultCapacity = 256;

    private readonly ClientEvent[] _events;

    /// <summary>Creates a stream.</summary>
    /// <param name="capacity">The number of events retained for a slow reader; must be positive.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is not positive.</exception>
    public ClientEventStream(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);

        _events = new ClientEvent[capacity];
    }

    /// <summary>The number of events retained for a slow reader.</summary>
    public int Capacity => _events.Length;

    /// <summary>The number of events published since the stream was created.</summary>
    /// <remarks>
    /// The count never resets, not even on <see cref="Clear"/>: it is the absolute sequence space every
    /// reader cursor lives in. A clear only moves the oldest retained sequence forward.
    /// </remarks>
    public long PublishedEvents { get; private set; }

    /// <summary>The absolute sequence of the oldest event still retained.</summary>
    public long OldestAvailableSequence
    {
        get => Math.Max(field, PublishedEvents - Capacity);
        private set;
    }

    /// <summary>Appends one event for every current and future reader.</summary>
    /// <param name="clientEvent">The event to publish.</param>
    public void Publish(in ClientEvent clientEvent)
    {
        _events[(int)(PublishedEvents % _events.Length)] = clientEvent;
        PublishedEvents++;
    }

    /// <summary>Creates a reader that starts at the next published event.</summary>
    /// <returns>An independent cursor over the stream.</returns>
    public ClientEventReader Subscribe() => new(this, PublishedEvents);

    /// <summary>Creates a reader that starts at an absolute sequence.</summary>
    /// <param name="sequence">The first sequence to read.</param>
    /// <returns>An independent cursor over the stream.</returns>
    /// <remarks>
    /// A sequence the ring no longer retains is clamped to the oldest retained event, and the skipped
    /// events are counted as dropped.
    /// </remarks>
    public ClientEventReader SubscribeFrom(long sequence) => new(this, sequence);

    /// <summary>Forgets every event without rewinding the sequence space.</summary>
    /// <remarks>
    /// <para>
    /// The published sequence stays monotonic: a reader cursor is never silently reinterpreted against a
    /// new zero. Every event published before the clear becomes unavailable, so a reader that had not
    /// drained it clamps to the retained floor on its next read, counts the skipped events in
    /// <see cref="ClientEventReader.DroppedEvents"/>, and continues with the next event published after
    /// the clear. A reader that had already drained the cleared range sees no gap and no stall.
    /// </para>
    /// <para>
    /// Dropping a session's events on a reconnect is exactly what a UI wants, and the monotonic
    /// sequence means an independent subscriber that outlives the clear cannot read a stale slot.
    /// </para>
    /// </remarks>
    public void Clear()
    {
        Array.Clear(_events);
        OldestAvailableSequence = PublishedEvents;
    }

    /// <summary>Reads the event at an absolute sequence.</summary>
    /// <param name="sequence">The absolute sequence to read.</param>
    /// <returns>The retained event.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="sequence"/> is not in the retained window.
    /// </exception>
    internal ClientEvent At(long sequence)
    {
        if (sequence < OldestAvailableSequence || sequence >= PublishedEvents)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sequence),
                sequence,
                "The sequence is outside the retained window."
            );
        }

        return _events[(int)(sequence % _events.Length)];
    }
}
