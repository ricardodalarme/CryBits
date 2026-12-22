using CryBits.Client.Composition.Content;
using CryBits.Client.Runtime.Content;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Client.Host.Tests;

/// <summary>Verifies the content revision switch is a diff, fetch, and atomic activation.</summary>
public sealed class ContentRevisionSwitchTests
{
    private static readonly ContentRevision First = new(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));
    private static readonly ContentRevision Second = new(Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"));
    private static readonly ContentRevision Third = new(Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"));

    [Fact]
    public async Task Switch_fetches_the_diff_and_keeps_the_previous_revision_readable()
    {
        var fetcher = new FakeFetcher();
        ContentHash a = Add(fetcher, "asset-a");
        ContentHash b = Add(fetcher, "asset-b");
        ContentHash c = Add(fetcher, "asset-c");

        string directory = NewDirectory();
        using var store = new ContentFileStore(directory);
        var cache = new ContentCache();
        var service = new ContentRevisionService(cache, store, fetcher);

        ContentRevisionSwitchResult first = await service.SwitchAsync(
            new ContentAssetManifest(First, ContentHash.FromUtf8("manifest-1"), [a, b]),
            TestContext.Current.CancellationToken);

        Assert.True(first.Succeeded);
        Assert.Equal(ContentRevisionSwitchStatus.Activated, first.Status);
        Assert.Equal(2, first.FetchedAssets);
        Assert.Equal(First, cache.ActiveRevision);

        ContentRevisionSwitchResult second = await service.SwitchAsync(
            new ContentAssetManifest(Second, ContentHash.FromUtf8("manifest-2"), [b, c]),
            TestContext.Current.CancellationToken);

        Assert.True(second.Succeeded);
        Assert.Equal(1, second.FetchedAssets);
        Assert.Equal(1, second.ReusedAssets);
        Assert.Equal(Second, cache.ActiveRevision);
        Assert.True(second.PreviousReadable);

        // The previous revision stays readable both in memory and on disk, which is what makes a rollback
        // or a late request for the old revision harmless.
        Assert.True(cache.TryRead(First, a, out _));
        Assert.True(store.TryRead(First, a, out _));
        Assert.Equal(1, fetcher.FetchesFor(a));
    }

    [Fact]
    public async Task A_failed_fetch_keeps_the_old_revision_active()
    {
        var fetcher = new FakeFetcher();
        ContentHash a = Add(fetcher, "asset-a");
        ContentHash d = ContentHash.FromUtf8("asset-d");

        string directory = NewDirectory();
        using var store = new ContentFileStore(directory);
        var cache = new ContentCache();
        var service = new ContentRevisionService(cache, store, fetcher);

        await service.SwitchAsync(
            new ContentAssetManifest(First, ContentHash.FromUtf8("manifest-1"), [a]),
            TestContext.Current.CancellationToken);

        fetcher.Fail(d);

        ContentRevisionSwitchResult failed = await service.SwitchAsync(
            new ContentAssetManifest(Third, ContentHash.FromUtf8("manifest-3"), [a, d]),
            TestContext.Current.CancellationToken);

        Assert.False(failed.Succeeded);
        Assert.Equal(ContentRevisionSwitchStatus.FetchFailed, failed.Status);
        Assert.Equal(First, failed.ActiveRevision);
        Assert.Equal(First, cache.ActiveRevision);
        Assert.Equal(ContentRevision.Empty, cache.StagedRevision);
        Assert.True(cache.TryRead(First, a, out _));
    }

    [Fact]
    public async Task A_mid_manifest_failure_never_activates_a_partial_revision()
    {
        var fetcher = new FakeFetcher();
        ContentHash a = Add(fetcher, "asset-a");
        ContentHash b = Add(fetcher, "asset-b");
        ContentHash c = Add(fetcher, "asset-c");
        ContentHash d = ContentHash.FromUtf8("asset-d");

        string directory = NewDirectory();
        using var store = new ContentFileStore(directory);
        var cache = new ContentCache();
        var service = new ContentRevisionService(cache, store, fetcher);

        ContentRevisionSwitchResult first = await service.SwitchAsync(
            new ContentAssetManifest(First, ContentHash.FromUtf8("manifest-1"), [a, b]),
            TestContext.Current.CancellationToken);
        Assert.True(first.Succeeded);

        // The new manifest is complete except for its last asset; the switch must fail closed.
        fetcher.Fail(d);
        ContentRevisionSwitchResult failed = await service.SwitchAsync(
            new ContentAssetManifest(Second, ContentHash.FromUtf8("manifest-2"), [a, b, c, d]),
            TestContext.Current.CancellationToken);

        Assert.False(failed.Succeeded);
        Assert.Equal(ContentRevisionSwitchStatus.FetchFailed, failed.Status);
        Assert.Equal(First, failed.PreviousRevision);
        Assert.Equal(First, failed.ActiveRevision);
        Assert.Equal(First, cache.ActiveRevision);
        Assert.Equal(ContentRevision.Empty, cache.StagedRevision);
        Assert.True(cache.TryRead(First, a, out _));
        Assert.True(cache.TryRead(First, b, out _));
        // The failed asset was never fetched, and no part of Second became active.
        Assert.False(cache.TryRead(Second, d, out _));
    }

    [Fact]
    public async Task A_session_switching_revisions_keeps_both_sets_readable_and_fetches_only_new_assets()
    {
        var fetcher = new FakeFetcher();
        ContentHash a = Add(fetcher, "asset-a");
        ContentHash b = Add(fetcher, "asset-b");
        ContentHash c = Add(fetcher, "asset-c");

        string directory = NewDirectory();
        using var store = new ContentFileStore(directory);
        var cache = new ContentCache();
        var service = new ContentRevisionService(cache, store, fetcher);

        ContentAssetManifest first = new(First, ContentHash.FromUtf8("manifest-1"), [a, b]);
        ContentAssetManifest second = new(Second, ContentHash.FromUtf8("manifest-2"), [b, c]);

        ContentRevisionSwitchResult activated = await service.SwitchAsync(first, TestContext.Current.CancellationToken);
        Assert.True(activated.Succeeded);
        Assert.Equal(First, service.ActiveRevision);

        ContentRevisionSwitchResult switched = await service.SwitchAsync(second, TestContext.Current.CancellationToken);
        Assert.True(switched.Succeeded);
        Assert.Equal(ContentRevisionSwitchStatus.Activated, switched.Status);
        Assert.Equal(1, switched.FetchedAssets);
        Assert.Equal(1, switched.ReusedAssets);
        Assert.Equal(Second, service.ActiveRevision);
        Assert.Equal(second, service.ActiveManifest);

        // The previous revision remains fully readable in both the memory cache and the file store.
        Assert.True(cache.TryRead(First, a, out _));
        Assert.True(cache.TryRead(First, b, out _));
        Assert.True(store.TryRead(First, a, out _));
        Assert.True(cache.TryRead(Second, b, out _));
        Assert.True(cache.TryRead(Second, c, out _));
        Assert.Equal(1, fetcher.FetchesFor(a));
        Assert.Equal(1, fetcher.FetchesFor(c));

        // Switching back reuses both resident assets without another network fetch.
        ContentRevisionSwitchResult back = await service.SwitchAsync(first, TestContext.Current.CancellationToken);
        Assert.True(back.Succeeded);
        Assert.Equal(0, back.FetchedAssets);
        Assert.Equal(2, back.ReusedAssets);
        Assert.Equal(First, service.ActiveRevision);
    }

    [Fact]
    public async Task A_store_hit_is_reused_across_revisions_without_a_network_fetch()
    {
        var fetcher = new FakeFetcher();
        ContentHash a = Add(fetcher, "asset-a");

        string directory = NewDirectory();
        using var store = new ContentFileStore(directory);
        var cache = new ContentCache();
        var service = new ContentRevisionService(cache, store, fetcher);

        await service.SwitchAsync(
            new ContentAssetManifest(First, ContentHash.FromUtf8("m1"), [a]),
            TestContext.Current.CancellationToken);

        // A fresh service over the same file store proves the disk is the persistent cache: the second
        // process must not download the unchanged asset again.
        var secondCache = new ContentCache();
        var secondService = new ContentRevisionService(secondCache, store, fetcher);
        ContentRevisionSwitchResult second = await secondService.SwitchAsync(
            new ContentAssetManifest(Second, ContentHash.FromUtf8("m2"), [a]),
            TestContext.Current.CancellationToken);

        Assert.True(second.Succeeded);
        Assert.Equal(0, second.FetchedAssets);
        Assert.Equal(1, second.ReusedAssets);
        Assert.Equal(1, fetcher.FetchesFor(a));
    }

    [Fact]
    public void A_staged_revision_is_pinned_against_budget_pressure()
    {
        var cache = new ContentCache(new ContentCacheOptions { ByteBudget = 100 });
        byte[] a = System.Linq.Enumerable.Repeat((byte)1, 40).ToArray();
        byte[] b = System.Linq.Enumerable.Repeat((byte)2, 40).ToArray();
        byte[] c = System.Linq.Enumerable.Repeat((byte)3, 40).ToArray();

        cache.Stage(First);
        Assert.True(cache.Store(First, ContentHash.From(a), a).Success);
        Assert.True(cache.ActivateStaged().Success);

        cache.Stage(Second);
        Assert.True(cache.Store(Second, ContentHash.From(b), b).Success);

        ContentCacheResult rejected = cache.Store(Second, ContentHash.From(c), c);

        Assert.False(rejected.Success);
        Assert.Equal(ContentCacheStatus.BudgetExceeded, rejected.Status);
        Assert.True(cache.TryRead(Second, ContentHash.From(b), out _));
        Assert.False(cache.TryRead(Second, ContentHash.From(c), out _));
    }

    [Fact]
    public async Task The_file_store_reuses_a_previously_downloaded_bundle()
    {
        string directory = NewDirectory();
        using var store = new ContentFileStore(directory);
        byte[] bundle = "bundle-bytes"u8.ToArray();
        ContentHash hash = ContentHash.From(bundle);

        await store.WriteAsync(First, hash, bundle, TestContext.Current.CancellationToken);

        Assert.True(store.TryReadRevision(First, out ContentHash readHash, out ReadOnlyMemory<byte> payload));
        Assert.Equal(hash, readHash);
        Assert.Equal(bundle, payload.ToArray());
    }

    [Fact]
    public async Task A_payload_that_does_not_hash_to_its_identity_is_rejected()
    {
        var fetcher = new FakeFetcher();
        ContentHash expected = ContentHash.FromUtf8("expected");
        fetcher.Respond(expected, "different-bytes"u8.ToArray());

        string directory = NewDirectory();
        using var store = new ContentFileStore(directory);
        var cache = new ContentCache();
        var service = new ContentRevisionService(cache, store, fetcher);

        ContentRevisionSwitchResult result = await service.SwitchAsync(
            new ContentAssetManifest(First, ContentHash.FromUtf8("m"), [expected]),
            TestContext.Current.CancellationToken);

        Assert.Equal(ContentRevisionSwitchStatus.FetchFailed, result.Status);
        Assert.Equal(ContentRevision.Empty, cache.ActiveRevision);
    }

    private static ContentHash Add(FakeFetcher fetcher, string value)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(value);
        ContentHash hash = ContentHash.From(bytes);
        fetcher.Respond(hash, bytes);
        return hash;
    }

    private static string NewDirectory() =>
        Path.Combine(Path.GetTempPath(), "crybits-revision-tests", Guid.NewGuid().ToString("N"));

    private sealed class FakeFetcher : IContentAssetFetcher
    {
        private readonly Dictionary<ContentHash, byte[]> _responses = [];
        private readonly Dictionary<ContentHash, int> _fetches = [];
        private readonly HashSet<ContentHash> _failures = [];

        public void Respond(ContentHash hash, byte[] bytes) => _responses[hash] = bytes;

        public void Fail(ContentHash hash) => _failures.Add(hash);

        public int FetchesFor(ContentHash hash) => _fetches.TryGetValue(hash, out int count) ? count : 0;

        public Task<ReadOnlyMemory<byte>> FetchAsync(ContentHash hash, CancellationToken ct)
        {
            _fetches[hash] = FetchesFor(hash) + 1;

            if (_failures.Contains(hash))
            {
                throw new InvalidOperationException("The content service is unavailable.");
            }

            return _responses.TryGetValue(hash, out byte[]? bytes)
                ? Task.FromResult<ReadOnlyMemory<byte>>(bytes)
                : Task.FromException<ReadOnlyMemory<byte>>(new InvalidOperationException("missing asset"));
        }
    }
}
