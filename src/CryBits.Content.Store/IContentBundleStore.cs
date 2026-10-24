using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Results;

namespace CryBits.Content.Store;

/// <summary>
/// Immutable, content-addressed storage for compiled content bundles.
/// </summary>
/// <remarks>
/// <para>
/// A bundle is stored under its revision and is never replaced by different bytes. The store verifies
/// the bundle hash, the schema identity, the internal revision, and the format on every write and
/// read, so a corrupt or mislabelled artifact cannot enter or leave the catalog.
/// </para>
/// <para>
/// The abstraction is deliberately free of gRPC, EF Core, and host types: the content service owns
/// revision metadata and exposes this store over its tooling protocol.
/// </para>
/// </remarks>
public interface IContentBundleStore
{
    /// <summary>Stores one validated bundle.</summary>
    /// <param name="revision">The revision the bundle belongs to.</param>
    /// <param name="bundle">The exact bundle bytes.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The SHA-256 identity of the stored bytes, or a stable failure.</returns>
    Task<Result<ContentHash>> PutAsync(
        ContentRevision revision,
        ReadOnlyMemory<byte> bundle,
        CancellationToken ct);

    /// <summary>Reads and re-verifies one stored bundle.</summary>
    /// <param name="revision">The revision to read.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The exact stored bytes, or a stable failure.</returns>
    Task<Result<ReadOnlyMemory<byte>>> GetAsync(ContentRevision revision, CancellationToken ct);

    /// <summary>Returns whether a bundle is stored for the revision.</summary>
    /// <param name="revision">The revision to test.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns><see langword="true"/> when the revision has a bundle file.</returns>
    Task<bool> ExistsAsync(ContentRevision revision, CancellationToken ct);

    /// <summary>Deletes one stored bundle.</summary>
    /// <param name="revision">The revision to delete.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>Success, or a stable failure when the bundle is absent.</returns>
    Task<Result> DeleteAsync(ContentRevision revision, CancellationToken ct);
}

/// <summary>
/// Content-addressed storage for the binary assets a draft or compile references.
/// </summary>
/// <remarks>
/// Assets are addressed by the SHA-256 digest of their bytes. Uploading different bytes under one hash
/// is a hash mismatch, never an overwrite; uploading the same bytes twice is an idempotent success.
/// </remarks>
public interface IContentAssetStore
{
    /// <summary>Stores one asset after verifying its content hash.</summary>
    /// <param name="hash">The expected SHA-256 identity.</param>
    /// <param name="content">The asset bytes.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>Success, or a stable failure.</returns>
    Task<Result> PutAsync(ContentHash hash, ReadOnlyMemory<byte> content, CancellationToken ct);

    /// <summary>Reads one asset by content hash.</summary>
    /// <param name="hash">The content hash.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The stored bytes, or a stable failure.</returns>
    Task<Result<ReadOnlyMemory<byte>>> GetAsync(ContentHash hash, CancellationToken ct);

    /// <summary>Returns whether an asset is stored.</summary>
    /// <param name="hash">The content hash.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns><see langword="true"/> when the asset file exists.</returns>
    Task<bool> ExistsAsync(ContentHash hash, CancellationToken ct);

    /// <summary>Deletes one asset by content hash.</summary>
    /// <param name="hash">The content hash.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>Success, or a stable failure when the asset is absent.</returns>
    Task<Result> DeleteAsync(ContentHash hash, CancellationToken ct);
}

/// <summary>
/// Retention and garbage collection for a content store.
/// </summary>
/// <remarks>
/// Retention always keeps the live revision, its parents, and the newest <c>N</c> revisions. Assets are
/// only pruned when the caller explicitly opts in and supplies a complete reference set computed from
/// every retained revision and open workspace. The default is to keep every asset.
/// </remarks>
public interface IContentStoreMaintenance
{
    /// <summary>Deletes bundles outside the retention window and optionally unreferenced assets.</summary>
    /// <param name="live">The live revision, or <see cref="ContentRevision.Empty"/> when none is live.</param>
    /// <param name="parents">The parent chain that must survive.</param>
    /// <param name="recentCount">The number of newest revisions to keep in addition to the live chain.</param>
    /// <param name="referencedAssets">
    /// The complete asset hashes referenced by retained revisions and open workspaces. Ignored unless
    /// <paramref name="pruneAssets"/> is <see langword="true"/>.
    /// </param>
    /// <param name="pruneAssets">
    /// Enables asset pruning. It is opt-in because only the caller can compute the complete retained
    /// reference set from every kept revision and open workspace; the default keeps all assets.
    /// </param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The removal counts.</returns>
    Task<Result<ContentStoreGarbageCollection>> CollectGarbageAsync(
        ContentRevision live,
        IEnumerable<ContentRevision> parents,
        int recentCount,
        IEnumerable<ContentHash>? referencedAssets,
        bool pruneAssets,
        CancellationToken ct);
}

/// <summary>The number of files removed by one garbage collection pass.</summary>
/// <param name="BundlesRemoved">The number of bundle files removed.</param>
/// <param name="AssetsRemoved">The number of asset files removed.</param>
public readonly record struct ContentStoreGarbageCollection(int BundlesRemoved, int AssetsRemoved);
