using System.Threading.Channels;
using CryBits.Core.Ids;

namespace CryBits.Content.Service.Content;

/// <summary>One revision lifecycle event broadcast to watchers.</summary>
/// <param name="Change">The event name: <c>published</c>, <c>promoted</c>, or <c>rolled_back</c>.</param>
/// <param name="Revision">The affected revision.</param>
/// <param name="PreviousLive">The revision that was live before the event, or empty.</param>
/// <param name="At">When the event happened.</param>
public sealed record RevisionChange(
    string Change,
    ContentRevision Revision,
    ContentRevision PreviousLive,
    DateTimeOffset At);

/// <summary>
/// In-memory fan-out of revision lifecycle events to streaming watchers.
/// </summary>
/// <remarks>
/// The hub is intentionally not durable: a watcher that reconnects asks for the current live revision
/// and resumes from the present. Durable history is the revision table, not the stream.
/// </remarks>
public sealed class RevisionWatchHub
{
    private readonly Dictionary<long, Channel<RevisionChange>> _subscribers = [];
    private readonly Lock _gate = new();
    private long _nextId;

    /// <summary>Registers a watcher.</summary>
    /// <returns>The subscription identity and its channel reader.</returns>
    public (long Id, ChannelReader<RevisionChange> Reader) Subscribe()
    {
        lock (_gate)
        {
            var id = ++_nextId;
            var channel = Channel.CreateUnbounded<RevisionChange>(
                new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
            _subscribers.Add(id, channel);
            return (id, channel.Reader);
        }
    }

    /// <summary>Removes a watcher.</summary>
    /// <param name="id">The subscription identity.</param>
    public void Unsubscribe(long id)
    {
        lock (_gate)
        {
            if (_subscribers.Remove(id, out var channel))
            {
                channel.Writer.TryComplete();
            }
        }
    }

    /// <summary>Publishes one event to every current watcher.</summary>
    /// <param name="change">The event.</param>
    public void Publish(RevisionChange change)
    {
        ArgumentNullException.ThrowIfNull(change);

        lock (_gate)
        {
            foreach (var channel in _subscribers.Values)
            {
                channel.Writer.TryWrite(change);
            }
        }
    }
}
