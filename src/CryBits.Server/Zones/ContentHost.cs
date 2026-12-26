using CryBits.Content.Catalogs;
using CryBits.Core.Ids;

namespace CryBits.Server.Zones;

/// <summary>
/// The content the server runs, and the only way it changes while the server runs.
/// </summary>
/// <remarks>
/// A change is queued by any thread and applied by the tick thread between two ticks, so a whole tick sees one
/// snapshot. The host that applies it reconnects the sessions, because clients learn content when they join.
/// </remarks>
public sealed class ContentHost : IContentReadiness
{
    private ContentSnapshot? _snapshot;
    private ContentSnapshot? _next;

    /// <inheritdoc />
    public bool IsContentReady => Snapshot is not null;

    /// <inheritdoc />
    public ContentRevision ContentRevision => Snapshot?.Revision ?? ContentRevision.Empty;

    /// <inheritdoc />
    public ContentSnapshot? Snapshot => Volatile.Read(ref _snapshot);

    /// <summary>Sets the content before the first tick runs.</summary>
    /// <param name="snapshot">The immutable snapshot.</param>
    public void Publish(ContentSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Volatile.Write(ref _snapshot, snapshot);
    }

    /// <summary>Queues new content for the next tick boundary; a later change replaces an unapplied one.</summary>
    /// <param name="snapshot">The immutable, validated snapshot.</param>
    public void Change(ContentSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Volatile.Write(ref _next, snapshot);
    }

    /// <summary>Makes a queued change live. Only the tick thread calls it, between two ticks.</summary>
    /// <returns><see langword="true"/> when players must join again to get the new content.</returns>
    public bool ApplyChange()
    {
        if (Interlocked.Exchange(ref _next, null) is not { } next)
        {
            return false;
        }

        var previous = Snapshot;
        Publish(next);
        return previous is not null && previous.Revision != next.Revision;
    }
}
