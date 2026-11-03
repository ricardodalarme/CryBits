using CryBits.Client.Runtime.Content;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Client.Composition.Content;

/// <summary>
/// The content assets one revision publishes.
/// </summary>
/// <param name="Revision">The revision the assets belong to.</param>
/// <param name="ManifestHash">The identity of the manifest that described the revision.</param>
/// <param name="Assets">The SHA-256 identities of every asset, in any order.</param>
/// <remarks>
/// The manifest is the diff input: a switch fetches only the hashes the new manifest names that the
/// previous one did not. Assets are content-addressed, so an unchanged asset is never re-downloaded even
/// when it moves between revisions.
/// </remarks>
public sealed record ContentAssetManifest(
    ContentRevision Revision,
    ContentHash ManifestHash,
    IReadOnlyList<ContentHash> Assets);

/// <summary>
/// Fetches one content asset by its SHA-256 identity.
/// </summary>
/// <remarks>
/// An implementation copies the bytes into memory and must not return them unverified: the revision
/// service verifies every fetch before it accepts it. A failure is an ordinary exception the caller
/// surfaces as a failed switch, never a partial activation.
/// </remarks>
public interface IContentAssetFetcher
{
    /// <summary>Fetches one asset.</summary>
    /// <param name="hash">The asset identity.</param>
    /// <param name="ct">Cancels the transfer.</param>
    /// <returns>The encoded asset bytes.</returns>
    Task<ReadOnlyMemory<byte>> FetchAsync(ContentHash hash, CancellationToken ct);
}

/// <summary>
/// The outcome class of a revision switch.
/// </summary>
public enum ContentRevisionSwitchStatus : byte
{
    /// <summary>The revision is already active and every asset is resident.</summary>
    Unchanged = 0,

    /// <summary>The staged revision was activated.</summary>
    Activated = 1,

    /// <summary>An asset could not be fetched or did not hash to its identity.</summary>
    FetchFailed = 2,

    /// <summary>The cache refused an asset because of its budget.</summary>
    CacheRejected = 3,

    /// <summary>The file store rejected a write.</summary>
    StoreFailed = 4,
}

/// <summary>
/// The result of switching the client content revision.
/// </summary>
/// <param name="Status">What the switch did.</param>
/// <param name="PreviousRevision">The revision that was active before the switch, or empty.</param>
/// <param name="ActiveRevision">The revision active after the switch.</param>
/// <param name="Revision">The revision the switch addressed.</param>
/// <param name="FetchedAssets">The number of assets fetched from the network.</param>
/// <param name="ReusedAssets">The number of assets read from the file store.</param>
/// <param name="FailedHash">The asset that failed, or <see cref="ContentHash.Empty"/>.</param>
/// <param name="Detail">A human-readable detail that never contains a token or a credential.</param>
public readonly record struct ContentRevisionSwitchResult(
    ContentRevisionSwitchStatus Status,
    ContentRevision PreviousRevision,
    ContentRevision ActiveRevision,
    ContentRevision Revision,
    int FetchedAssets,
    int ReusedAssets,
    ContentHash FailedHash,
    string? Detail)
{
    /// <summary>Returns whether the switch left the client on the new revision.</summary>
    public bool Succeeded => Status is ContentRevisionSwitchStatus.Unchanged or ContentRevisionSwitchStatus.Activated;

    /// <summary>Returns whether the previous revision is still readable after the switch.</summary>
    public bool PreviousReadable =>
        Succeeded && !PreviousRevision.IsEmpty && PreviousRevision != ActiveRevision;
}

/// <summary>
/// Switches the client content revision: diff, fetch by hash, store, then activate atomically.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="ContentCache"/> is the in-memory store primitive, not a switch flow (ADR-042). This service
/// owns the flow the host runs: it computes the changed asset set against the active manifest, reads each
/// changed hash from the file store before it reaches the network, verifies every payload, stages the new
/// revision, and flips the active revision in one operation between frames.
/// </para>
/// <para>
/// A failure is total for the switch, not partial for the client: the staged revision is discarded, the
/// active revision is untouched, and the file store keeps whatever it already verified. A later retry
/// therefore reuses the assets that succeeded instead of downloading them again.
/// </para>
/// <para>
/// The previous revision is never evicted by an activation: the cache pins the active and staged revisions,
/// and a rollback or an in-flight request for the previous one can still read its blobs until a later
/// budget eviction reclaims them.
/// </para>
/// <para>
/// <b>W8-H scope.</b> This type is the asset-level switch primitive. Protocol v1's <c>ContentManifest</c>
/// carries a revision and a manifest hash but no asset list, so the online host activates a downloaded
/// bundle at character entry instead of diffing assets mid-session. Wiring this service to a real manifest
/// source is a protocol/content-service change; nothing above this type branches on which path is used.
/// </para>
/// </remarks>
public sealed class ContentRevisionService
{
    private readonly ContentCache _cache;
    private readonly ContentFileStore _store;
    private readonly IContentAssetFetcher? _fetcher;

    private ContentAssetManifest? _activeManifest;

    /// <summary>Creates the service.</summary>
    /// <param name="cache">The in-memory content cache.</param>
    /// <param name="store">The file-backed store.</param>
    /// <param name="fetcher">The asset fetcher, or <see langword="null"/> for a store-only client.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public ContentRevisionService(
        ContentCache cache,
        ContentFileStore store,
        IContentAssetFetcher? fetcher = null)
    {
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _fetcher = fetcher;
    }

    /// <summary>The revision the client renders.</summary>
    public ContentRevision ActiveRevision => _cache.ActiveRevision;

    /// <summary>The manifest the active revision was switched with, or <see langword="null"/>.</summary>
    public ContentAssetManifest? ActiveManifest => _activeManifest;

    /// <summary>Switches to the manifest's revision.</summary>
    /// <param name="manifest">The new manifest.</param>
    /// <param name="ct">Cancels the switch.</param>
    /// <returns>What the switch did.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="manifest"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The manifest revision is empty.</exception>
    /// <remarks>
    /// The method never throws for a fetch, verification, or store failure: those are values, because an
    /// expected network fault must not tear down the client loop. Cancellation is the exception and is
    /// propagated after the staged revision is discarded.
    /// </remarks>
    public async Task<ContentRevisionSwitchResult> SwitchAsync(
        ContentAssetManifest manifest,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        if (manifest.Revision.IsEmpty)
        {
            throw new ArgumentException("A revision switch needs a real content revision.", nameof(manifest));
        }

        ContentRevision previous = _cache.ActiveRevision;

        if (manifest.Revision == previous && IsFullyResident(manifest))
        {
            _activeManifest = manifest;
            return new ContentRevisionSwitchResult(
                ContentRevisionSwitchStatus.Unchanged,
                previous,
                previous,
                manifest.Revision,
                0,
                0,
                ContentHash.Empty,
                null);
        }

        HashSet<ContentHash>? previousAssets = _activeManifest is { } active
            ? [.. active.Assets]
            : null;

        _cache.Stage(manifest.Revision);

        var fetched = 0;
        var reused = 0;

        try
        {
            foreach (ContentHash hash in manifest.Assets)
            {
                ct.ThrowIfCancellationRequested();

                if (hash == ContentHash.Empty)
                {
                    continue;
                }

                if (previousAssets is not null && previousAssets.Contains(hash)
                    && _cache.TryRead(previous, hash, out _))
                {
                    // The blob is already in memory under the previous revision. Copy it into the staged
                    // segment so activation has a complete set without a second network round trip.
                    if (!CopyResident(previous, manifest.Revision, hash))
                    {
                        _cache.DiscardStaged();
                        return Fail(
                            ContentRevisionSwitchStatus.CacheRejected,
                            previous,
                            manifest.Revision,
                            fetched,
                            reused,
                            hash,
                            "The content cache could not copy a resident asset.");
                    }

                    reused++;
                    continue;
                }

                if (TryLoadFromStore(manifest.Revision, hash, out ReadOnlyMemory<byte> stored))
                {
                    if (!StoreInCache(manifest.Revision, hash, stored))
                    {
                        _cache.DiscardStaged();
                        return Fail(
                            ContentRevisionSwitchStatus.CacheRejected,
                            previous,
                            manifest.Revision,
                            fetched,
                            reused,
                            hash,
                            "The content cache rejected a verified store hit.");
                    }

                    reused++;
                    continue;
                }

                if (_fetcher is null)
                {
                    _cache.DiscardStaged();
                    return Fail(
                        ContentRevisionSwitchStatus.FetchFailed,
                        previous,
                        manifest.Revision,
                        fetched,
                        reused,
                        hash,
                        "No content asset fetcher is configured.");
                }

                ReadOnlyMemory<byte> payload;
                try
                {
                    payload = await _fetcher.FetchAsync(hash, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    _cache.DiscardStaged();
                    throw;
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    _cache.DiscardStaged();
                    return Fail(
                        ContentRevisionSwitchStatus.FetchFailed,
                        previous,
                        manifest.Revision,
                        fetched,
                        reused,
                        hash,
                        exception.Message);
                }

                if (ContentHash.From(payload.Span) != hash)
                {
                    _cache.DiscardStaged();
                    return Fail(
                        ContentRevisionSwitchStatus.FetchFailed,
                        previous,
                        manifest.Revision,
                        fetched,
                        reused,
                        hash,
                        "The fetched payload does not hash to its manifest identity.");
                }

                ContentCacheResult cached = _cache.Store(manifest.Revision, hash, payload.Span);
                if (!cached.Success)
                {
                    _cache.DiscardStaged();
                    return Fail(
                        ContentRevisionSwitchStatus.CacheRejected,
                        previous,
                        manifest.Revision,
                        fetched,
                        reused,
                        hash,
                        cached.Status.ToString());
                }

                try
                {
                    await _store.WriteAsync(manifest.Revision, hash, payload, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    _cache.DiscardStaged();
                    throw;
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    _cache.DiscardStaged();
                    return Fail(
                        ContentRevisionSwitchStatus.StoreFailed,
                        previous,
                        manifest.Revision,
                        fetched,
                        reused,
                        hash,
                        exception.Message);
                }

                fetched++;
            }

            // Activation must never promote a partial set. A staged pin prevents eviction, but a caller
            // could still stage a revision and activate it without storing every manifest asset.
            if (!IsFullyResident(manifest))
            {
                _cache.DiscardStaged();
                return Fail(
                    ContentRevisionSwitchStatus.CacheRejected,
                    previous,
                    manifest.Revision,
                    fetched,
                    reused,
                    ContentHash.Empty,
                    "The staged revision is not fully resident and cannot be activated.");
            }

            ContentCacheResult activation = _cache.ActivateStaged();
            if (!activation.Success)
            {
                return Fail(
                    ContentRevisionSwitchStatus.CacheRejected,
                    previous,
                    manifest.Revision,
                    fetched,
                    reused,
                    ContentHash.Empty,
                    activation.Status.ToString());
            }

            _activeManifest = manifest;

            return new ContentRevisionSwitchResult(
                ContentRevisionSwitchStatus.Activated,
                previous,
                _cache.ActiveRevision,
                manifest.Revision,
                fetched,
                reused,
                ContentHash.Empty,
                null);
        }
        catch (OperationCanceledException)
        {
            _cache.DiscardStaged();
            throw;
        }
    }

    private bool IsFullyResident(ContentAssetManifest manifest)
    {
        foreach (ContentHash hash in manifest.Assets)
        {
            if (hash != ContentHash.Empty && !_cache.TryRead(manifest.Revision, hash, out _))
            {
                return false;
            }
        }

        return true;
    }

    private bool TryLoadFromStore(
        ContentRevision revision,
        ContentHash hash,
        out ReadOnlyMemory<byte> payload)
    {
        if (_store.TryRead(revision, hash, out payload))
        {
            return true;
        }

        // A content-addressed blob is identical across revisions, so a hit under any older revision is a
        // valid hit for the staged one.
        return _store.TryReadAnyRevision(hash, out payload);
    }

    private bool StoreInCache(ContentRevision revision, ContentHash hash, ReadOnlyMemory<byte> payload)
    {
        ContentCacheResult result = _cache.Store(revision, hash, payload.Span);
        return result.Success;
    }

    private bool CopyResident(ContentRevision from, ContentRevision to, ContentHash hash)
    {
        if (from == to)
        {
            return true;
        }

        if (!_cache.TryRead(from, hash, out ReadOnlyMemory<byte> payload))
        {
            return false;
        }

        return StoreInCache(to, hash, payload);
    }

    private static ContentRevisionSwitchResult Fail(
        ContentRevisionSwitchStatus status,
        ContentRevision previous,
        ContentRevision revision,
        int fetched,
        int reused,
        ContentHash hash,
        string detail) =>
        new(status, previous, previous, revision, fetched, reused, hash, detail);
}
