using CryBits.Client.Composition.Content;
using CryBits.Content.Catalogs;
using CryBits.Core.Hashing;

namespace CryBits.Client.Host.Tests;

/// <summary>Regressions for the content loader boundaries.</summary>
public sealed class ContentLoaderTests
{
    [Fact]
    public async Task Missing_configured_bundle_fails_even_when_empty_is_allowed()
    {
        string missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "missing.bundle");
        var loader = new LocalContentSnapshotLoader(missing, ContentHash.Empty, allowEmpty: true);

        ContentSnapshotLoadResult result = await loader.LoadAsync(
            OfflineDefaults.ContentRevision,
            TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Contains("does not exist", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task No_configured_bundle_yields_the_empty_snapshot()
    {
        var loader = new LocalContentSnapshotLoader(null, ContentHash.Empty, allowEmpty: true);

        ContentSnapshotLoadResult result = await loader.LoadAsync(
            OfflineDefaults.ContentRevision,
            TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.NotNull(result.Snapshot);
        Assert.Equal(OfflineDefaults.ContentRevision, result.Snapshot!.Revision);
        Assert.Equal(0, result.Snapshot.Definitions.Items.Count);
    }
}
