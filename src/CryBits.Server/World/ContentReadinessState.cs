using CryBits.Content.Catalogs;
using CryBits.Core.Ids;

namespace CryBits.Server.World;

/// <summary>
/// The live content snapshot, published atomically by the content agent.
/// </summary>
/// <remarks>
/// The content agent (W7-G) replaces the whole immutable snapshot; a reader always sees either the old
/// or the new revision, never a partially updated catalog. Before the first publish the server is not
/// ready and refuses zone entry.
/// </remarks>
public sealed class ContentReadinessState : IContentReadiness
{
    private ContentSnapshot? _snapshot;

    /// <inheritdoc />
    public bool IsContentReady => Volatile.Read(ref _snapshot) is not null;

    /// <inheritdoc />
    public ContentRevision ContentRevision
    {
        get
        {
            var snapshot = Volatile.Read(ref _snapshot);
            return snapshot is null ? ContentRevision.Empty : snapshot.Revision;
        }
    }

    /// <inheritdoc />
    public ContentSnapshot? Snapshot => Volatile.Read(ref _snapshot);

    /// <summary>Publishes a new live snapshot.</summary>
    /// <param name="snapshot">The immutable snapshot to publish.</param>
    /// <exception cref="ArgumentNullException"><paramref name="snapshot"/> is <see langword="null"/>.</exception>
    public void Publish(ContentSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Volatile.Write(ref _snapshot, snapshot);
    }
}
