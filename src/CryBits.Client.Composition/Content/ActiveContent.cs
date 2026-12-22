using CryBits.Content.Catalogs;
using CryBits.Core.Ids;

namespace CryBits.Client.Composition.Content;

/// <summary>The content the client currently shows. It is replaced as a whole, never patched.</summary>
public sealed class ActiveContent
{
    private ContentSnapshot? _snapshot;

    /// <summary>The active snapshot, or <see langword="null"/> before the first activation.</summary>
    public ContentSnapshot? Snapshot => Volatile.Read(ref _snapshot);

    /// <summary>The active revision, or empty.</summary>
    public ContentRevision Revision => Volatile.Read(ref _snapshot)?.Revision ?? ContentRevision.Empty;

    /// <summary>Activates a decoded snapshot.</summary>
    /// <param name="snapshot">The snapshot to publish.</param>
    public void Activate(ContentSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Volatile.Write(ref _snapshot, snapshot);
    }
}
