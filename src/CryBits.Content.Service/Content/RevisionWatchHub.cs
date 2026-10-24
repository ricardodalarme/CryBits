using System.Threading.Channels;
using CryBits.Core.Ids;

namespace CryBits.Content.Service.Content;

/// <summary>One revision lifecycle event broadcast to watchers.</summary>
/// <param name="Change">The event name: <c>promoted</c> or <c>rolled_back</c>.</param>
/// <param name="Revision">The affected revision.</param>
/// <param name="PreviousLive">The revision that was live before the event, or empty.</param>
/// <param name="At">When the event happened.</param>
public sealed record RevisionChange(
    string Change,
    ContentRevision Revision,
    ContentRevision PreviousLive,
    DateTimeOffset At)
{
    /// <summary>Returns whether this event changes the live revision.</summary>
    public bool AffectsLive => Change is "promoted" or "rolled_back";
}

/// <summary>
/// In-memory fan-out of live-revision events to streaming watchers.
/// </summary>
/// <remarks>
/// <para>
/// Only live-affecting events are broadcast; a <c>published</c> revision is not visible to a watcher
/// until it is promoted. Subscribers are registered before the handler reads the live pointer, so a
/// promotion that races the initial snapshot is queued rather than lost.
/// </para>
/// <para>
/// Channels are bounded and drop the oldest queued event under pressure. The durable history is the
/// revision table; this hub is a transport convenience, not a system of record.
/// </para>
/// </remarks>
public sealed class RevisionWatchHub
{
    private const int SubscriberCapacity = 256;
    private const int HistoryCapacity = 256;

    private readonly Dictionary<long, Channel<RevisionChange>> _subscribers = [];
    private readonly List<RevisionChange> _history = [];
    private readonly Lock _gate = new();
    private long _nextId;

    /// <summary>Registers a watcher, optionally replaying history after a revision.</summary>
    /// <param name="afterRevision">The last revision the watcher saw, or empty.</param>
    /// <returns>The subscription identity and its channel reader.</returns>
    public (long Id, ChannelReader<RevisionChange> Reader) Subscribe(ContentRevision afterRevision)
    {
        lock (_gate)
        {
            var id = ++_nextId;
            var channel = Channel.CreateBounded<RevisionChange>(
                new BoundedChannelOptions(SubscriberCapacity)
                {
                    SingleReader = true,
                    SingleWriter = false,
                    FullMode = BoundedChannelFullMode.DropOldest,
                });
            _subscribers.Add(id, channel);

            if (!afterRevision.IsEmpty)
            {
                var index = _history.FindLastIndex(change => change.Revision == afterRevision);
                if (index >= 0)
                {
                    for (var i = index + 1; i < _history.Count; i++)
                    {
                        channel.Writer.TryWrite(_history[i]);
                    }
                }
            }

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

    /// <summary>Publishes one live-affecting event to every current watcher.</summary>
    /// <param name="change">The event.</param>
    public void Publish(RevisionChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (!change.AffectsLive)
        {
            return;
        }

        lock (_gate)
        {
            _history.Add(change);
            if (_history.Count > HistoryCapacity)
            {
                _history.RemoveAt(0);
            }

            foreach (var channel in _subscribers.Values)
            {
                channel.Writer.TryWrite(change);
            }
        }
    }
}
