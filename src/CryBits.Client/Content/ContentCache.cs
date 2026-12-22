using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using System.Collections.Immutable;
using System.Globalization;

namespace CryBits.Client.Runtime.Content;

/// <summary>
/// Builds the content-addressed locations of cached content.
/// </summary>
/// <remarks>
/// <para>
/// The layout is <c>content/&lt;revision&gt;/&lt;hash&gt;</c>, with the revision as a lowercase
/// hyphen-free GUID and the hash as lowercase SHA-256 hex. The same bytes therefore always live at the
/// same path, so a cache lookup is a lookup by content identity rather than by asset name, and an
/// interrupted download can never leave a half-written entry under a valid path.
/// </para>
/// <para>
/// The revision segment keeps two published revisions apart, which is what makes a revision switch a
/// pointer move instead of a rewrite: the previous revision stays readable for rollback while the new
/// one is staged beside it.
/// </para>
/// </remarks>
public static class ContentCachePaths
{
    /// <summary>The cache root segment.</summary>
    public const string Root = "content";

    /// <summary>Builds the relative path of one cached blob.</summary>
    /// <param name="revision">The revision the blob belongs to; must not be empty.</param>
    /// <param name="hash">The SHA-256 identity of the blob; must not be empty.</param>
    /// <returns>The relative path, using <c>/</c> separators on every platform.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="revision"/> or <paramref name="hash"/> is empty.
    /// </exception>
    public static string For(ContentRevision revision, ContentHash hash)
    {
        if (revision.IsEmpty)
        {
            throw new ArgumentException("A cache path needs a real content revision.", nameof(revision));
        }

        if (hash == ContentHash.Empty)
        {
            throw new ArgumentException("A cache path needs a real content hash.", nameof(hash));
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{Root}/{revision.Value:N}/{hash.ToHex()}");
    }
}

/// <summary>
/// The outcome class of a cache operation.
/// </summary>
public enum ContentCacheStatus : byte
{
    /// <summary>The blob was stored, or already present and promoted.</summary>
    Stored = 0,

    /// <summary>The blob was found and verified.</summary>
    Hit = 1,

    /// <summary>No entry exists for the requested identity.</summary>
    Miss = 2,

    /// <summary>The payload does not hash to the identity it was stored under.</summary>
    HashMismatch = 3,

    /// <summary>The blob alone is larger than the whole budget.</summary>
    Oversize = 4,

    /// <summary>The blob does not fit and the entries that could be evicted are pinned.</summary>
    BudgetExceeded = 5,

    /// <summary>The revision was staged or activated.</summary>
    Activated = 6,

    /// <summary>No revision has been staged.</summary>
    NothingStaged = 7,
}

/// <summary>
/// The result of a cache operation.
/// </summary>
/// <param name="Status">What happened.</param>
/// <param name="Revision">The revision the operation addressed.</param>
/// <param name="Hash">The blob identity the operation addressed.</param>
/// <param name="EvictedBytes">Bytes evicted to make room, when the operation evicted anything.</param>
/// <param name="EvictedEntries">Entries evicted to make room, when the operation evicted anything.</param>
public readonly record struct ContentCacheResult(
    ContentCacheStatus Status,
    ContentRevision Revision,
    ContentHash Hash,
    long EvictedBytes,
    int EvictedEntries)
{
    /// <summary>Returns whether the operation succeeded.</summary>
    public bool Success =>
        Status is ContentCacheStatus.Stored or ContentCacheStatus.Hit or ContentCacheStatus.Activated;
}

/// <summary>
/// One cached content blob.
/// </summary>
/// <param name="Revision">The revision the blob belongs to.</param>
/// <param name="Hash">The SHA-256 identity of the blob.</param>
/// <param name="Length">The blob length in bytes.</param>
/// <param name="RelativePath">The content-addressed relative path of the blob.</param>
/// <param name="LastUsed">The cache-local access counter of the most recent use.</param>
public readonly record struct ContentCacheEntry(
    ContentRevision Revision,
    ContentHash Hash,
    int Length,
    string RelativePath,
    long LastUsed);

/// <summary>
/// Configuration of the client content cache.
/// </summary>
/// <remarks>
/// <see cref="ByteBudget"/> is the total resident size of every revision the cache holds. The active
/// revision is pinned, so a budget that cannot cover it rejects new blobs instead of evicting content
/// the renderer is drawing.
/// </remarks>
public sealed record ContentCacheOptions
{
    /// <summary>The default budget, 64 MiB.</summary>
    public const long DefaultByteBudget = 64L * 1024 * 1024;

    /// <summary>The total resident size the cache may hold, in bytes.</summary>
    public long ByteBudget { get; init; } = DefaultByteBudget;
}

/// <summary>
/// An in-memory, content-addressed cache with a SHA-256 ingress check and an LRU budget.
/// </summary>
/// <remarks>
/// <para>
/// Every blob is addressed by its revision and its SHA-256 digest. <see cref="Store"/> verifies the
/// digest before accepting anything, so a corrupted download or a mismatched manifest is rejected at
/// the boundary instead of being rendered later. <see cref="TryRead"/> returns only bytes that were
/// verified on the way in; the invariant is maintained by making <see cref="Store"/> the only ingress.
/// </para>
/// <para>
/// Eviction is least-recently-used across all revisions except the active one, which is pinned. A blob
/// bigger than the entire budget is rejected outright rather than thrashing the cache.
/// </para>
/// <para>
/// A revision switch is staged, then activated between frames. Staging fetches into the new revision
/// segment while the active revision keeps rendering; activation flips
/// <see cref="ActiveRevision"/> in one operation, so the client never renders a half-downloaded
/// catalog. The previous revision's blobs stay resident and readable, which is what makes a rollback
/// or a late straggler harmless.
/// </para>
/// <para>
/// The cache holds bytes, not files. The host's file store mirrors the same
/// <see cref="ContentCachePaths"/> layout; keeping the policy in memory makes the budget, the
/// verification, and the switch testable without a filesystem, and keeps file I/O off the frame path.
/// The cache never reads a clock: <see cref="ContentCacheEntry.LastUsed"/> is a local monotonic
/// counter.
/// </para>
/// <para>
/// This type is the store primitive only. The revision-change flow — manifest diff, fetching changed
/// assets by hash, the file store, flushing on shutdown, and the offline store — is a host flow owned by
/// W8-H with W2-I (ADR-042). The host pins both revisions for the duration of a switch; this type makes
/// that cheap by never evicting the active revision and by keeping the previous one readable.
/// </para>
/// </remarks>
public sealed class ContentCache
{
    private readonly Dictionary<(ContentRevision Revision, ContentHash Hash), Blob> _blobs = [];
    private readonly long _budgetBytes;
    private long _accessCounter;

    /// <summary>Creates an empty cache.</summary>
    /// <param name="options">Cache options, or <see langword="null"/> for the defaults.</param>
    /// <exception cref="ArgumentOutOfRangeException">The byte budget is not positive.</exception>
    public ContentCache(ContentCacheOptions? options = null)
    {
        Options = options ?? new ContentCacheOptions();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Options.ByteBudget);

        _budgetBytes = Options.ByteBudget;
    }

    /// <summary>The options the cache was created with.</summary>
    public ContentCacheOptions Options { get; }

    /// <summary>The revision the client is currently rendering.</summary>
    public ContentRevision ActiveRevision { get; private set; } = ContentRevision.Empty;

    /// <summary>The revision being downloaded, or <see cref="ContentRevision.Empty"/> when none.</summary>
    public ContentRevision StagedRevision { get; private set; } = ContentRevision.Empty;

    /// <summary>The total resident size in bytes.</summary>
    public long TotalBytes { get; private set; }

    /// <summary>The number of resident blobs.</summary>
    public int EntryCount => _blobs.Count;

    /// <summary>Stores a blob after verifying its SHA-256 identity.</summary>
    /// <param name="revision">The revision the blob belongs to; must not be empty.</param>
    /// <param name="hash">The identity the caller believes the blob has.</param>
    /// <param name="payload">The blob bytes; copied into the cache.</param>
    /// <returns>The store result, including how much was evicted to make room.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="revision"/> or <paramref name="hash"/> is empty.
    /// </exception>
    /// <remarks>
    /// The payload is copied, so the caller may reuse its buffer immediately. An identical blob already
    /// in the cache is promoted instead of duplicated and reported as
    /// <see cref="ContentCacheStatus.Stored"/> with no eviction.
    /// </remarks>
    public ContentCacheResult Store(ContentRevision revision, ContentHash hash, ReadOnlySpan<byte> payload)
    {
        if (revision.IsEmpty)
        {
            throw new ArgumentException("A cache entry needs a real content revision.", nameof(revision));
        }

        if (hash == ContentHash.Empty)
        {
            throw new ArgumentException("A cache entry needs a real content hash.", nameof(hash));
        }

        // Verify before anything else: a payload that does not hash to its claimed identity is rejected
        // even when an entry for that identity already exists, so a corrupted download can never be
        // mistaken for the good blob it collides with.
        if (ContentHash.From(payload) != hash)
        {
            return new ContentCacheResult(ContentCacheStatus.HashMismatch, revision, hash, 0, 0);
        }

        var key = (revision, hash);
        if (_blobs.TryGetValue(key, out Blob? existing))
        {
            existing.Touch(++_accessCounter);
            return new ContentCacheResult(ContentCacheStatus.Stored, revision, hash, 0, 0);
        }

        if (payload.Length > _budgetBytes)
        {
            return new ContentCacheResult(ContentCacheStatus.Oversize, revision, hash, 0, 0);
        }

        // The active and the staged revisions are pinned, so the most that can ever be freed is
        // everything else. Check that before evicting anything, so a store that cannot succeed leaves
        // the cache untouched and a staged download cannot evict its own earlier blobs.
        long evictable = 0;
        foreach (Blob resident in _blobs.Values)
        {
            if (!IsPinned(resident.Revision))
            {
                evictable += resident.Data.Length;
            }
        }

        if (TotalBytes - evictable + payload.Length > _budgetBytes)
        {
            return new ContentCacheResult(ContentCacheStatus.BudgetExceeded, revision, hash, 0, 0);
        }

        long evictedBytes = 0;
        var evictedEntries = 0;
        while (TotalBytes + payload.Length > _budgetBytes)
        {
            if (!TryEvictOne(out Blob? evicted))
            {
                return new ContentCacheResult(
                    ContentCacheStatus.BudgetExceeded,
                    revision,
                    hash,
                    evictedBytes,
                    evictedEntries);
            }

            TotalBytes -= evicted.Data.Length;
            evictedBytes += evicted.Data.Length;
            evictedEntries++;
        }

        long stamp = ++_accessCounter;
        _blobs[key] = new Blob(revision, hash, payload.ToArray(), stamp, insertionOrder: stamp);
        TotalBytes += payload.Length;

        return new ContentCacheResult(
            ContentCacheStatus.Stored,
            revision,
            hash,
            evictedBytes,
            evictedEntries);
    }

    /// <summary>Reads a blob and promotes it to the most recently used position.</summary>
    /// <param name="revision">The revision to read from.</param>
    /// <param name="hash">The blob identity.</param>
    /// <param name="payload">The resident bytes, or an empty span on a miss.</param>
    /// <returns><see langword="true"/> when the blob is resident.</returns>
    /// <remarks>
    /// The returned memory aliases the cache's buffer. A caller that keeps it past the next
    /// <see cref="Store"/> holds a stable reference, because a blob is never mutated in place; it is
    /// only replaced wholesale by a fresh store of the same identity, which the cache short-circuits.
    /// </remarks>
    public bool TryRead(ContentRevision revision, ContentHash hash, out ReadOnlyMemory<byte> payload)
    {
        if (_blobs.TryGetValue((revision, hash), out Blob? blob))
        {
            blob.Touch(++_accessCounter);
            payload = blob.Data;
            return true;
        }

        payload = ReadOnlyMemory<byte>.Empty;
        return false;
    }

    /// <summary>Marks a revision as the one being downloaded.</summary>
    /// <param name="revision">The revision to stage; must not be empty.</param>
    /// <exception cref="ArgumentException"><paramref name="revision"/> is empty.</exception>
    /// <remarks>
    /// Staging does not touch the active revision. The host fetches the changed blobs by hash into the
    /// staged revision, then calls <see cref="ActivateStaged"/> between frames. A staged revision is
    /// pinned exactly like the active one, so a budget-pressure store can never evict a blob the switch
    /// is about to activate.
    /// </remarks>
    public void Stage(ContentRevision revision)
    {
        if (revision.IsEmpty)
        {
            throw new ArgumentException("A staged revision must be a real revision.", nameof(revision));
        }

        StagedRevision = revision;
    }

    /// <summary>Discards the staged revision without switching.</summary>
    /// <remarks>The staged revision's resident blobs stay in the cache until they are evicted.</remarks>
    public void DiscardStaged() => StagedRevision = ContentRevision.Empty;

    /// <summary>Activates the staged revision in one atomic switch.</summary>
    /// <returns>The activation result.</returns>
    /// <remarks>
    /// The active revision becomes the staged one and the staging slot is cleared, so a second call
    /// reports <see cref="ContentCacheStatus.NothingStaged"/>. Activation never rewrites or removes the
    /// previous revision's blobs, which keeps a rollback and an in-flight request for the old revision
    /// safe.
    /// </remarks>
    public ContentCacheResult ActivateStaged()
    {
        if (StagedRevision.IsEmpty)
        {
            return new ContentCacheResult(ContentCacheStatus.NothingStaged, ActiveRevision, ContentHash.Empty, 0, 0);
        }

        ContentRevision activated = StagedRevision;
        ActiveRevision = activated;
        StagedRevision = ContentRevision.Empty;

        return new ContentCacheResult(ContentCacheStatus.Activated, activated, ContentHash.Empty, 0, 0);
    }

    /// <summary>Returns the resident entries of one revision, ordered by content hash.</summary>
    /// <param name="revision">The revision to inspect.</param>
    /// <returns>The entries, or an empty list when nothing is resident for the revision.</returns>
    public ImmutableArray<ContentCacheEntry> Entries(ContentRevision revision)
    {
        var entries = ImmutableArray.CreateBuilder<ContentCacheEntry>();
        foreach (Blob blob in _blobs.Values)
        {
            if (blob.Revision == revision)
            {
                entries.Add(blob.ToEntry());
            }
        }

        entries.Sort(static (left, right) => string.CompareOrdinal(left.RelativePath, right.RelativePath));
        return entries.ToImmutable();
    }

    /// <summary>Drops every resident blob and forgets the staged revision.</summary>
    /// <remarks>The active revision is kept, because the client is still rendering it.</remarks>
    public void Clear()
    {
        _blobs.Clear();
        TotalBytes = 0;
        StagedRevision = ContentRevision.Empty;
    }

    /// <summary>Evicts the least recently used unpinned blob.</summary>
    /// <param name="evicted">The evicted blob.</param>
    /// <returns><see langword="false"/> when every resident blob is pinned by the active or staged revision.</returns>
    /// <remarks>
    /// The comparison is total: the access stamp is unique per touch, and the insertion order breaks a tie
    /// if a stamp is ever reused. Eviction is therefore deterministic for a given operation sequence, not
    /// dependent on dictionary ordering.
    /// </remarks>
    private bool TryEvictOne(out Blob evicted)
    {
        Blob? candidate = null;
        foreach (Blob blob in _blobs.Values)
        {
            if (IsPinned(blob.Revision))
            {
                continue;
            }

            if (candidate is null || blob.IsOlderThan(candidate))
            {
                candidate = blob;
            }
        }

        if (candidate is null)
        {
            evicted = null!;
            return false;
        }

        _blobs.Remove((candidate.Revision, candidate.Hash));
        evicted = candidate;
        return true;
    }

    private bool IsPinned(ContentRevision revision) =>
        revision == ActiveRevision
        || (!StagedRevision.IsEmpty && revision == StagedRevision);

    private sealed class Blob(
        ContentRevision revision,
        ContentHash hash,
        byte[] data,
        long lastUsed,
        long insertionOrder)
    {
        public ContentRevision Revision { get; } = revision;

        public ContentHash Hash { get; } = hash;

        public byte[] Data { get; } = data;

        public long LastUsed { get; private set; } = lastUsed;

        private long InsertionOrder { get; } = insertionOrder;

        public void Touch(long stamp) => LastUsed = stamp;

        public bool IsOlderThan(Blob other) =>
            LastUsed != other.LastUsed
                ? LastUsed < other.LastUsed
                : InsertionOrder < other.InsertionOrder;

        public ContentCacheEntry ToEntry() =>
            new(Revision, Hash, Data.Length, ContentCachePaths.For(Revision, Hash), LastUsed);
    }
}
