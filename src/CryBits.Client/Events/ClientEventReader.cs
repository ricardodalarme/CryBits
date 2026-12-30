using System.Diagnostics.CodeAnalysis;

namespace CryBits.Client.Events;

/// <summary>
/// One subscriber's cursor over a <see cref="ClientEventStream"/>.
/// </summary>
/// <remarks>
/// <para>
/// A reader owns no buffer: it holds an absolute sequence and advances it. Several readers over one
/// stream therefore cost one long each and still see every event in order, which is what the UI and the
/// audio layer need from one shared stream.
/// </para>
/// <para>
/// The reader never blocks and never throws for falling behind. When the publisher overwrites events the
/// reader has not consumed, or when <see cref="ClientEventStream.Clear"/> drops them, the reader resumes
/// at the oldest retained event and reports the gap through <see cref="DroppedEvents"/>; a consumer that
/// cares about a gap can react, and one that does not keeps draining.
/// </para>
/// </remarks>
public sealed class ClientEventReader
{
    private readonly ClientEventStream _stream;

    internal ClientEventReader(ClientEventStream stream, long sequence)
    {
        _stream = stream;
        Position = sequence;
    }

    /// <summary>The absolute sequence of the next event this reader will consume.</summary>
    public long Position { get; private set; }

    /// <summary>How many events were overwritten before this reader consumed them.</summary>
    public long DroppedEvents { get; private set; }

    /// <summary>The number of retained events this reader has not consumed yet.</summary>
    /// <remarks>
    /// Events dropped by an overflow or a clear are not counted: they are no longer retained, so they
    /// are reported through <see cref="DroppedEvents"/> instead of appearing as pending work.
    /// </remarks>
    public int PendingCount =>
        (int)Math.Max(0, _stream.PublishedEvents - Math.Max(Position, _stream.OldestAvailableSequence));

    /// <summary>Returns whether a published event has been overwritten before this reader saw it.</summary>
    public bool HasOverflowed => Position < _stream.OldestAvailableSequence;

    /// <summary>Consumes the next event.</summary>
    /// <param name="clientEvent">The next event, in publication order.</param>
    /// <returns><see langword="false"/> when no unconsumed event is available.</returns>
    public bool TryRead([NotNullWhen(true)] out ClientEvent? clientEvent)
    {
        var oldest = _stream.OldestAvailableSequence;
        if (Position < oldest)
        {
            DroppedEvents += oldest - Position;
            Position = oldest;
        }

        if (Position >= _stream.PublishedEvents)
        {
            clientEvent = null;
            return false;
        }

        clientEvent = _stream.At(Position);
        Position++;
        return true;
    }

    /// <summary>Consumes every available event into a list, in order.</summary>
    /// <param name="destination">The list to append to.</param>
    /// <returns>The number of events appended.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="destination"/> is <see langword="null"/>.</exception>
    public int Drain(ICollection<ClientEvent> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        var drained = 0;
        while (TryRead(out var clientEvent))
        {
            destination.Add(clientEvent);
            drained++;
        }

        return drained;
    }
}
