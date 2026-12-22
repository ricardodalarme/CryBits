using CryBits.Content.Catalogs;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Client.Composition.Content;

/// <summary>Loads the content of the revision a server announces.</summary>
public interface IContentSnapshotLoader
{
    /// <summary>Loads the snapshot of one revision.</summary>
    /// <param name="revision">The revision to load; empty accepts whatever is there.</param>
    /// <param name="ct">Cancels the load.</param>
    /// <returns>The decoded snapshot or a failure.</returns>
    Task<ContentSnapshotLoadResult> LoadAsync(ContentRevision revision, CancellationToken ct = default);
}

/// <summary>The outcome of loading one content snapshot.</summary>
/// <param name="Success">Whether a snapshot is available.</param>
/// <param name="Snapshot">The decoded snapshot, or <see langword="null"/>.</param>
/// <param name="Revision">The revision that was loaded.</param>
/// <param name="BundleHash">The SHA-256 identity of the bundle.</param>
/// <param name="Error">A player-safe failure detail, or <see langword="null"/>.</param>
public readonly record struct ContentSnapshotLoadResult(
    bool Success,
    ContentSnapshot? Snapshot,
    ContentRevision Revision,
    ContentHash BundleHash,
    string? Error)
{
    /// <summary>Creates a successful load.</summary>
    public static ContentSnapshotLoadResult Ok(ContentSnapshot snapshot, ContentHash bundleHash) =>
        new(true, snapshot, snapshot.Revision, bundleHash, null);

    /// <summary>Creates a failed load.</summary>
    public static ContentSnapshotLoadResult Fail(ContentRevision revision, string error) =>
        new(false, null, revision, ContentHash.Empty, error);
}
