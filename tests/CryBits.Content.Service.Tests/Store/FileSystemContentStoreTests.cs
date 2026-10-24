using CryBits.Content.Catalogs;
using CryBits.Content.Format.Bundles;
using CryBits.Content.Store;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Service.Tests.Store;

/// <summary>Verifies the filesystem content-addressed bundle and asset store.</summary>
public sealed class FileSystemContentStoreTests : IDisposable
{
    private readonly string _root;
    private readonly FileSystemContentStore _store;

    public FileSystemContentStoreTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "crybits-w2h-store-" + Guid.NewGuid().ToString("N"));
        _store = new FileSystemContentStore(new FileSystemContentStoreOptions { RootPath = _root });
    }

    [Fact]
    public async Task Put_get_exists_and_delete_round_trip()
    {
        var revision = Revision();
        var bytes = Bundle(revision, "payload");

        var put = await _store.PutAsync(revision, bytes, TestContext.Current.CancellationToken);
        Assert.True(put.IsSuccess);
        Assert.Equal(ContentHash.From(bytes), put.Value);

        Assert.True(await _store.ExistsAsync(revision, TestContext.Current.CancellationToken));
        var got = await _store.GetAsync(revision, TestContext.Current.CancellationToken);
        Assert.True(got.IsSuccess);
        Assert.Equal(bytes, got.Value.ToArray());

        Assert.True((await _store.DeleteAsync(revision, TestContext.Current.CancellationToken)).IsSuccess);
        Assert.False(await _store.ExistsAsync(revision, TestContext.Current.CancellationToken));
        Assert.Equal(
            ContentStoreErrors.NotFound,
            (await _store.GetAsync(revision, TestContext.Current.CancellationToken)).Error.Code);
    }

    [Fact]
    public async Task Put_rejects_a_bundle_whose_internal_revision_differs()
    {
        var stored = Revision();
        var claimed = Revision();

        var result = await _store.PutAsync(claimed, Bundle(stored, "payload"), TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(ContentStoreErrors.InvalidBundle, result.Error.Code);
    }

    [Fact]
    public async Task Put_rejects_corrupt_and_wrong_schema_bundles()
    {
        var revision = Revision();
        var corrupt = await _store.PutAsync(revision, new byte[] { 1, 2, 3 }, TestContext.Current.CancellationToken);
        Assert.Equal(ContentStoreErrors.InvalidBundle, corrupt.Error.Code);

        var wrongSchema = new ContentBundle(
            revision,
            ContentHash.FromUtf8("another-schema"),
            ImmutableArray.Create(Section("payload")));
        var bytes = ContentBundleWriter.Write(wrongSchema);
        var schema = await _store.PutAsync(revision, bytes, TestContext.Current.CancellationToken);
        Assert.Equal(ContentStoreErrors.SchemaMismatch, schema.Error.Code);
    }

    [Fact]
    public async Task Put_is_idempotent_for_identical_bytes_and_conflicts_on_different_bytes()
    {
        var revision = Revision();
        var first = Bundle(revision, "one");
        var second = Bundle(revision, "two");

        Assert.True((await _store.PutAsync(revision, first, TestContext.Current.CancellationToken)).IsSuccess);
        Assert.True((await _store.PutAsync(revision, first, TestContext.Current.CancellationToken)).IsSuccess);

        var conflict = await _store.PutAsync(revision, second, TestContext.Current.CancellationToken);
        Assert.True(conflict.IsFailure);
        Assert.Equal(ContentStoreErrors.Conflict, conflict.Error.Code);

        // The original bytes are untouched.
        var got = await _store.GetAsync(revision, TestContext.Current.CancellationToken);
        Assert.Equal(first, got.Value.ToArray());
    }

    [Fact]
    public async Task Concurrent_puts_of_the_same_bundle_all_succeed()
    {
        var revision = Revision();
        var bytes = Bundle(revision, "concurrent");

        var results = await Task.WhenAll(
            Enumerable.Range(0, 16)
                .Select(_ => _store.PutAsync(revision, bytes, TestContext.Current.CancellationToken)));

        Assert.All(results, static result => Assert.True(result.IsSuccess));
        var got = await _store.GetAsync(revision, TestContext.Current.CancellationToken);
        Assert.Equal(bytes, got.Value.ToArray());
    }

    [Fact]
    public async Task Assets_are_content_addressed_deduplicated_and_hash_checked()
    {
        var content = new byte[] { 10, 20, 30, 40 };
        var hash = ContentHash.From(content);

        Assert.True((await _store.PutAsync(hash, content, TestContext.Current.CancellationToken)).IsSuccess);
        Assert.True((await _store.PutAsync(hash, content, TestContext.Current.CancellationToken)).IsSuccess);
        Assert.True(await _store.ExistsAsync(hash, TestContext.Current.CancellationToken));

        var got = await _store.GetAsync(hash, TestContext.Current.CancellationToken);
        Assert.Equal(content, got.Value.ToArray());

        var wrongHash = ContentHash.FromUtf8("different");
        var mismatch = await _store.PutAsync(wrongHash, content, TestContext.Current.CancellationToken);
        Assert.True(mismatch.IsFailure);
        Assert.Equal(ContentStoreErrors.HashMismatch, mismatch.Error.Code);
    }

    [Fact]
    public async Task Retention_keeps_live_parents_and_recent_and_prunes_unreferenced_assets()
    {
        var live = Revision();
        var parent = Revision();
        var oldest = Revision();
        var recent = Revision();
        foreach (var revision in new[] { oldest, recent, parent, live })
        {
            Assert.True(
                (await _store.PutAsync(revision, Bundle(revision, revision.Value.ToString("N")), TestContext.Current.CancellationToken))
                .IsSuccess);
        }

        var keptAsset = ContentHash.FromUtf8("kept");
        var prunedAsset = ContentHash.FromUtf8("pruned");
        await _store.PutAsync(keptAsset, "kept"u8.ToArray(), TestContext.Current.CancellationToken);
        await _store.PutAsync(prunedAsset, "pruned"u8.ToArray(), TestContext.Current.CancellationToken);

        var gc = await _store.CollectGarbageAsync(
            live,
            [parent],
            recentCount: 1,
            [keptAsset],
            pruneAssets: true,
            TestContext.Current.CancellationToken);

        Assert.True(gc.IsSuccess);
        Assert.Equal(1, gc.Value.BundlesRemoved);
        Assert.Equal(1, gc.Value.AssetsRemoved);

        Assert.True(await _store.ExistsAsync(live, TestContext.Current.CancellationToken));
        Assert.True(await _store.ExistsAsync(parent, TestContext.Current.CancellationToken));
        Assert.True(await _store.ExistsAsync(recent, TestContext.Current.CancellationToken));
        Assert.False(await _store.ExistsAsync(oldest, TestContext.Current.CancellationToken));

        Assert.True(await _store.ExistsAsync(keptAsset, TestContext.Current.CancellationToken));
        Assert.False(await _store.ExistsAsync(prunedAsset, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Retention_without_a_reference_set_never_deletes_an_asset()
    {
        var asset = ContentHash.FromUtf8("safe");
        await _store.PutAsync(asset, "safe"u8.ToArray(), TestContext.Current.CancellationToken);

        var gc = await _store.CollectGarbageAsync(
            ContentRevision.Empty,
            [],
            0,
            referencedAssets: null,
            pruneAssets: false,
            TestContext.Current.CancellationToken);

        Assert.True(gc.IsSuccess);
        Assert.Equal(0, gc.Value.AssetsRemoved);
        Assert.True(await _store.ExistsAsync(asset, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Garbage_collection_never_prunes_assets_by_default_even_outside_the_reference_set()
    {
        var live = Revision();
        Assert.True((await _store.PutAsync(live, Bundle(live, "live"), TestContext.Current.CancellationToken)).IsSuccess);

        var keptByRevision = ContentHash.FromUtf8("kept");
        var unrelated = ContentHash.FromUtf8("other");
        Assert.True((await _store.PutAsync(keptByRevision, "kept"u8.ToArray(), TestContext.Current.CancellationToken)).IsSuccess);
        Assert.True((await _store.PutAsync(unrelated, "other"u8.ToArray(), TestContext.Current.CancellationToken)).IsSuccess);

        var gc = await _store.CollectGarbageAsync(
            live,
            [],
            recentCount: 0,
            referencedAssets: [unrelated],
            pruneAssets: false,
            TestContext.Current.CancellationToken);

        Assert.True(gc.IsSuccess);
        Assert.Equal(0, gc.Value.AssetsRemoved);
        Assert.True(await _store.ExistsAsync(keptByRevision, TestContext.Current.CancellationToken));
        Assert.True(await _store.ExistsAsync(unrelated, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Missing_bundle_and_asset_report_not_found()
    {
        var revision = Revision();
        var missing = await _store.GetAsync(revision, TestContext.Current.CancellationToken);
        Assert.Equal(ContentStoreErrors.NotFound, missing.Error.Code);

        var delete = await _store.DeleteAsync(revision, TestContext.Current.CancellationToken);
        Assert.Equal(ContentStoreErrors.NotFound, delete.Error.Code);

        var asset = await _store.GetAsync(ContentHash.FromUtf8("missing"), TestContext.Current.CancellationToken);
        Assert.Equal(ContentStoreErrors.NotFound, asset.Error.Code);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp directory is not a test failure.
        }
    }

    private static ContentRevision Revision() => ContentRevision.New();

    private static byte[] Bundle(ContentRevision revision, string payload) =>
        ContentBundleWriter.Write(
            new ContentBundle(
                revision,
                ContentSchemaIdentity.Compute(ContentSchemaVersion.Current),
                ImmutableArray.Create(Section(payload))));

    private static ContentSection Section(string payload) =>
        new(ContentSectionId.Metadata, 1, System.Text.Encoding.UTF8.GetBytes(payload), false);
}
