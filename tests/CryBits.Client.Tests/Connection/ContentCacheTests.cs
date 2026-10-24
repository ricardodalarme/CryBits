using CryBits.Client.Runtime.Content;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Client.Tests.Connection;

/// <summary>The content cache: addressing, SHA-256 verification, LRU budget, revision switch.</summary>
public sealed class ContentCacheTests
{
    private static readonly ContentRevision RevisionA = new(Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"));
    private static readonly ContentRevision RevisionB = new(Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"));

    [Fact]
    public void Store_ThenRead_ReturnsTheSameBytes()
    {
        var cache = new ContentCache();
        byte[] blob = [1, 2, 3, 4];
        ContentHash hash = ContentHash.From(blob);

        ContentCacheResult stored = cache.Store(RevisionA, hash, blob);
        bool hit = cache.TryRead(RevisionA, hash, out ReadOnlyMemory<byte> payload);

        Assert.Equal(ContentCacheStatus.Stored, stored.Status);
        Assert.True(stored.Success);
        Assert.True(hit);
        Assert.Equal(blob, payload.ToArray());
        Assert.Equal(blob.Length, cache.TotalBytes);
        Assert.Equal(1, cache.EntryCount);
    }

    [Fact]
    public void Store_WithTheWrongHash_IsRejectedAndCachesNothing()
    {
        var cache = new ContentCache();
        byte[] blob = [9, 9, 9];
        ContentHash claimed = ContentHash.From([1, 1, 1]);

        ContentCacheResult result = cache.Store(RevisionA, claimed, blob);

        Assert.Equal(ContentCacheStatus.HashMismatch, result.Status);
        Assert.False(result.Success);
        Assert.Equal(0, cache.EntryCount);
        Assert.Equal(0, cache.TotalBytes);
        Assert.False(cache.TryRead(RevisionA, claimed, out _));
    }

    [Fact]
    public void TryRead_UnknownBlob_IsAMiss()
    {
        var cache = new ContentCache();
        ContentHash hash = ContentHash.From([5]);

        Assert.False(cache.TryRead(RevisionA, hash, out ReadOnlyMemory<byte> payload));
        Assert.True(payload.IsEmpty);
    }

    [Fact]
    public void Store_TheSameBlobTwice_DoesNotDuplicateIt()
    {
        var cache = new ContentCache();
        byte[] blob = [7, 7, 7];
        ContentHash hash = ContentHash.From(blob);

        cache.Store(RevisionA, hash, blob);
        ContentCacheResult second = cache.Store(RevisionA, hash, blob);

        Assert.Equal(ContentCacheStatus.Stored, second.Status);
        Assert.Equal(0, second.EvictedEntries);
        Assert.Equal(1, cache.EntryCount);
        Assert.Equal(blob.Length, cache.TotalBytes);
    }

    [Fact]
    public void Store_OverBudget_EvictsTheLeastRecentlyUsedBlob()
    {
        var cache = new ContentCache(new ContentCacheOptions { ByteBudget = 10 });
        byte[] first = [1, 2, 3, 4];
        byte[] second = [5, 6, 7, 8];

        cache.Store(RevisionA, ContentHash.From(first), first);
        cache.Store(RevisionA, ContentHash.From(second), second);

        ContentCacheResult third = cache.Store(RevisionA, ContentHash.From([9, 9, 9, 9]), [9, 9, 9, 9]);

        Assert.Equal(1, third.EvictedEntries);
        Assert.Equal(4, third.EvictedBytes);
        Assert.False(cache.TryRead(RevisionA, ContentHash.From(first), out _));
        Assert.True(cache.TryRead(RevisionA, ContentHash.From(second), out _));
        Assert.Equal(8, cache.TotalBytes);
    }

    [Fact]
    public void Store_PromotesAHitSoTheOtherBlobIsEvicted()
    {
        var cache = new ContentCache(new ContentCacheOptions { ByteBudget = 10 });
        byte[] first = [1, 2, 3, 4];
        byte[] second = [5, 6, 7, 8];
        cache.Store(RevisionA, ContentHash.From(first), first);
        cache.Store(RevisionA, ContentHash.From(second), second);

        // Promote the older blob, so the newer one becomes the LRU candidate.
        Assert.True(cache.TryRead(RevisionA, ContentHash.From(first), out _));
        cache.Store(RevisionA, ContentHash.From([9, 9, 9, 9]), [9, 9, 9, 9]);

        Assert.True(cache.TryRead(RevisionA, ContentHash.From(first), out _));
        Assert.False(cache.TryRead(RevisionA, ContentHash.From(second), out _));
    }

    [Fact]
    public void Store_ABlobLargerThanTheBudget_IsOversize()
    {
        var cache = new ContentCache(new ContentCacheOptions { ByteBudget = 4 });

        ContentCacheResult result = cache.Store(RevisionA, ContentHash.From([1, 2, 3, 4, 5]), [1, 2, 3, 4, 5]);

        Assert.Equal(ContentCacheStatus.Oversize, result.Status);
        Assert.Equal(0, cache.EntryCount);
    }

    [Fact]
    public void Store_WhenOnlyPinnedBlobsFit_ReportsBudgetExceeded()
    {
        byte[] activeBlob = [1, 2, 3, 4, 5, 6];
        var cache = new ContentCache(new ContentCacheOptions { ByteBudget = 10 });
        cache.Store(RevisionA, ContentHash.From(activeBlob), activeBlob);
        cache.Stage(RevisionA);
        Assert.Equal(ContentCacheStatus.Activated, cache.ActivateStaged().Status);

        byte[] stagedBlob = [9, 9, 9, 9, 9, 9];
        ContentCacheResult result = cache.Store(RevisionB, ContentHash.From(stagedBlob), stagedBlob);

        Assert.Equal(ContentCacheStatus.BudgetExceeded, result.Status);
        Assert.True(cache.TryRead(RevisionA, ContentHash.From(activeBlob), out _));
    }

    [Fact]
    public void Store_ThatCannotFit_DoesNotEvictAnything()
    {
        byte[] pinned = [1, 2, 3, 4, 5, 6];
        byte[] evictable = [7, 7, 7, 7];
        var cache = new ContentCache(new ContentCacheOptions { ByteBudget = 10 });
        cache.Store(RevisionA, ContentHash.From(pinned), pinned);
        cache.Stage(RevisionA);
        cache.ActivateStaged();
        cache.Store(RevisionB, ContentHash.From(evictable), evictable);

        // The active blob is pinned, so only the four evictable bytes can be freed, and the new six
        // bytes would still not fit. The store must fail without touching what is resident.
        byte[] tooBig = [9, 9, 9, 9, 9, 9];
        ContentCacheResult result = cache.Store(RevisionB, ContentHash.From(tooBig), tooBig);

        Assert.Equal(ContentCacheStatus.BudgetExceeded, result.Status);
        Assert.Equal(0, result.EvictedBytes);
        Assert.Equal(0, result.EvictedEntries);
        Assert.Equal(2, cache.EntryCount);
        Assert.True(cache.TryRead(RevisionB, ContentHash.From(evictable), out _));
        Assert.True(cache.TryRead(RevisionA, ContentHash.From(pinned), out _));
    }

    [Fact]
    public void RevisionSwitch_IsAtomicAndKeepsThePreviousRevisionReadable()
    {
        var cache = new ContentCache();
        byte[] oldBlob = [1, 2, 3];
        byte[] newBlob = [4, 5, 6];
        cache.Store(RevisionA, ContentHash.From(oldBlob), oldBlob);
        cache.Stage(RevisionA);
        cache.ActivateStaged();

        cache.Stage(RevisionB);
        Assert.Equal(RevisionA, cache.ActiveRevision);
        Assert.Equal(RevisionB, cache.StagedRevision);

        cache.Store(RevisionB, ContentHash.From(newBlob), newBlob);
        ContentCacheResult activated = cache.ActivateStaged();

        Assert.Equal(ContentCacheStatus.Activated, activated.Status);
        Assert.Equal(RevisionB, cache.ActiveRevision);
        Assert.Equal(ContentRevision.Empty, cache.StagedRevision);
        Assert.True(cache.TryRead(RevisionA, ContentHash.From(oldBlob), out _));
        Assert.True(cache.TryRead(RevisionB, ContentHash.From(newBlob), out _));
    }

    [Fact]
    public void Activate_WithoutStaging_ReportsNothingStaged()
    {
        var cache = new ContentCache();

        ContentCacheResult result = cache.ActivateStaged();

        Assert.Equal(ContentCacheStatus.NothingStaged, result.Status);
        Assert.False(result.Success);
        Assert.Equal(ContentRevision.Empty, cache.ActiveRevision);
    }

    [Fact]
    public void DiscardStaged_KeepsTheActiveRevision()
    {
        var cache = new ContentCache();
        cache.Stage(RevisionB);

        cache.DiscardStaged();

        Assert.Equal(ContentRevision.Empty, cache.StagedRevision);
        Assert.Equal(ContentRevision.Empty, cache.ActiveRevision);
    }

    [Fact]
    public void Store_TheSameIdentityWithADifferentPayload_IsRejected()
    {
        var cache = new ContentCache();
        byte[] good = [1, 2, 3];
        ContentHash hash = ContentHash.From(good);
        cache.Store(RevisionA, hash, good);

        // A corrupted download cannot hide behind an identity that is already resident.
        ContentCacheResult result = cache.Store(RevisionA, hash, [9, 9, 9]);

        Assert.Equal(ContentCacheStatus.HashMismatch, result.Status);
        Assert.True(cache.TryRead(RevisionA, hash, out ReadOnlyMemory<byte> payload));
        Assert.Equal(good, payload.ToArray());
        Assert.Equal(1, cache.EntryCount);
    }

    [Fact]
    public void Read_AfterEviction_IsAMiss()
    {
        var cache = new ContentCache(new ContentCacheOptions { ByteBudget = 8 });
        byte[] first = [1, 2, 3, 4];
        byte[] second = [5, 6, 7, 8];
        ContentHash firstHash = ContentHash.From(first);
        cache.Store(RevisionA, firstHash, first);
        cache.Store(RevisionA, ContentHash.From(second), second);
        cache.Store(RevisionA, ContentHash.From([9, 9, 9, 9]), [9, 9, 9, 9]);

        Assert.False(cache.TryRead(RevisionA, firstHash, out ReadOnlyMemory<byte> payload));
        Assert.True(payload.IsEmpty);
        Assert.Equal(2, cache.EntryCount);
    }

    [Fact]
    public void Clear_WithAnActiveRevision_DropsItsBlobsToo()
    {
        var cache = new ContentCache();
        byte[] pinned = [1, 2, 3];
        byte[] other = [4, 5, 6];
        cache.Store(RevisionA, ContentHash.From(pinned), pinned);
        cache.Store(RevisionB, ContentHash.From(other), other);
        cache.Stage(RevisionA);
        cache.ActivateStaged();

        cache.Clear();

        Assert.Equal(RevisionA, cache.ActiveRevision);
        Assert.Equal(0, cache.EntryCount);
        Assert.Equal(0, cache.TotalBytes);
        Assert.False(cache.TryRead(RevisionA, ContentHash.From(pinned), out _));
    }

    [Fact]
    public void Eviction_IsDeterministicForTheSameOperationSequence()
    {
        static (int Count, long Bytes) Run()
        {
            var cache = new ContentCache(new ContentCacheOptions { ByteBudget = 10 });
            byte[] first = [1, 2, 3, 4];
            byte[] second = [5, 6, 7, 8];
            byte[] third = [9, 9, 9, 9];
            cache.Store(RevisionA, ContentHash.From(first), first);
            cache.Store(RevisionA, ContentHash.From(second), second);
            cache.TryRead(RevisionA, ContentHash.From(first), out _);
            cache.Store(RevisionB, ContentHash.From(third), third);

            return (cache.EntryCount, cache.TotalBytes);
        }

        // The access stamp is unique per touch, so the survivor set is a function of the operations, not of
        // dictionary iteration order.
        Assert.Equal(Run(), Run());
        Assert.Equal((2, 8L), Run());
    }

    [Fact]
    public void Paths_AreContentAddressedByRevisionAndHash()
    {
        byte[] blob = [1, 2, 3];
        ContentHash hash = ContentHash.From(blob);

        string path = ContentCachePaths.For(RevisionA, hash);

        Assert.StartsWith("content/aaaaaaaaaaaa4aaa8aaaaaaaaaaaaaaa/", path, StringComparison.Ordinal);
        Assert.EndsWith(hash.ToHex(), path, StringComparison.Ordinal);
        Assert.DoesNotContain('\\', path);
    }

    [Fact]
    public void Entries_ListOneRevisionOrderedByPath()
    {
        var cache = new ContentCache();
        byte[] first = [1];
        byte[] second = [2];
        cache.Store(RevisionA, ContentHash.From(first), first);
        cache.Store(RevisionA, ContentHash.From(second), second);
        cache.Store(RevisionB, ContentHash.From([3]), [3]);

        var entries = cache.Entries(RevisionA);

        Assert.Equal(2, entries.Length);
        Assert.All(entries, entry => Assert.Equal(RevisionA, entry.Revision));
        Assert.True(string.CompareOrdinal(entries[0].RelativePath, entries[1].RelativePath) < 0);
    }

    [Fact]
    public void Clear_DropsEverythingAndKeepsTheActiveRevision()
    {
        var cache = new ContentCache();
        byte[] blob = [1, 2, 3];
        cache.Store(RevisionA, ContentHash.From(blob), blob);
        cache.Stage(RevisionA);
        cache.ActivateStaged();

        cache.Clear();

        Assert.Equal(0, cache.EntryCount);
        Assert.Equal(0, cache.TotalBytes);
        Assert.Equal(RevisionA, cache.ActiveRevision);
        Assert.Equal(ContentRevision.Empty, cache.StagedRevision);
        Assert.False(cache.TryRead(RevisionA, ContentHash.From(blob), out _));
    }

    [Fact]
    public void EmptyIdentities_AreRejectedAtTheBoundary()
    {
        var cache = new ContentCache();
        byte[] blob = [1];

        Assert.Throws<ArgumentException>(() => cache.Store(ContentRevision.Empty, ContentHash.From(blob), blob));
        Assert.Throws<ArgumentException>(() => cache.Store(RevisionA, ContentHash.Empty, blob));
        Assert.Throws<ArgumentException>(() => cache.Stage(ContentRevision.Empty));
        Assert.Throws<ArgumentException>(() => ContentCachePaths.For(ContentRevision.Empty, ContentHash.From(blob)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ContentCache(new ContentCacheOptions { ByteBudget = 0 }));
    }
}
