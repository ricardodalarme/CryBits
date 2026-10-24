using CryBits.Content.Service.Content;
using CryBits.Content.Service.Persistence;
using CryBits.Content.Store;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Content.Service.Tests.Infrastructure;

/// <summary>
/// A content-service composition over SQLite for fast logic coverage.
/// </summary>
/// <remarks>
/// PostgreSQL is the production store and the Docker-backed suite proves the provider-specific pieces.
/// This fixture exists so workspace, publish, promote, and rollback logic is covered even when Docker is
/// unavailable; it creates the same EF model with <c>EnsureCreated</c> instead of the PostgreSQL
/// migrations.
/// </remarks>
internal sealed class SqliteContentServices : IAsyncDisposable
{
    private readonly ServiceProvider _provider;
    private readonly string _databasePath;
    private readonly string _storeRoot;

    private SqliteContentServices(
        ServiceProvider provider,
        string databasePath,
        string storeRoot)
    {
        _provider = provider;
        _databasePath = databasePath;
        _storeRoot = storeRoot;
    }

    public ContentWorkspaceService Workspaces => _provider.GetRequiredService<ContentWorkspaceService>();

    public ContentPublishService Publish => _provider.GetRequiredService<ContentPublishService>();

    public IContentBundleStore Bundles => _provider.GetRequiredService<IContentBundleStore>();

    public IContentAssetStore Assets => _provider.GetRequiredService<IContentAssetStore>();

    public RevisionWatchHub Watch => _provider.GetRequiredService<RevisionWatchHub>();

    public IDbContextFactory<ContentServiceDbContext> Contexts =>
        _provider.GetRequiredService<IDbContextFactory<ContentServiceDbContext>>();

    public static async Task<SqliteContentServices> CreateAsync()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), "crybits-content-" + Path.GetRandomFileName() + ".db");
        var storeRoot = Path.Combine(Path.GetTempPath(), "crybits-content-store-" + Path.GetRandomFileName());

        var services = new ServiceCollection();
        services.AddDbContextFactory<ContentServiceDbContext>(
            database => database.UseSqlite($"Data Source={databasePath}"));
        services.AddSingleton(TimeProvider.System);
        var store = new FileSystemContentStore(new FileSystemContentStoreOptions { RootPath = storeRoot });
        services.AddSingleton<IContentBundleStore>(store);
        services.AddSingleton<IContentAssetStore>(store);
        services.AddSingleton<IContentStoreMaintenance>(store);
        services.AddLogging();
        services.AddSingleton<ContentMetrics>();
        services.AddSingleton<RevisionWatchHub>();
        services.AddSingleton<ContentWorkspaceService>();
        services.AddSingleton<ContentPublishService>();

        var provider = services.BuildServiceProvider();
        var result = new SqliteContentServices(provider, databasePath, storeRoot);

        await using var context = await result.Contexts.CreateDbContextAsync().ConfigureAwait(false);
        await context.Database.EnsureCreatedAsync().ConfigureAwait(false);
        return result;
    }

    public async Task SeedAsync(ContentRevision revision, string actor = "seed")
    {
        await SeedAsync(revision, ContentFixture.CreateBundle(), actor).ConfigureAwait(false);
    }

    public async Task SeedAsync(ContentRevision revision, byte[] bundle, string actor)
    {
        var published = await Publish.PublishBundleAsync(
                revision,
                ContentRevision.Empty,
                bundle,
                actor,
                CancellationToken.None)
            .ConfigureAwait(false);
        Assert.True(published.IsSuccess, published.IsFailure ? published.Error.Message : null);

        var promoted = await Publish.PromoteAsync(revision, actor, rollback: false, CancellationToken.None)
            .ConfigureAwait(false);
        Assert.True(promoted.IsSuccess, promoted.IsFailure ? promoted.Error.Message : null);
    }

    public async Task<int> CountLiveAsync()
    {
        await using var context = await Contexts.CreateDbContextAsync().ConfigureAwait(false);
        return await context.Revisions.CountAsync(row => row.Status == RevisionStatus.Live).ConfigureAwait(false);
    }

    public async Task<RevisionEntity> GetRevisionAsync(ContentRevision revision)
    {
        await using var context = await Contexts.CreateDbContextAsync().ConfigureAwait(false);
        return await context.Revisions.SingleAsync(row => row.Revision == revision.Value).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await _provider.DisposeAsync().ConfigureAwait(false);
        try
        {
            if (File.Exists(_databasePath))
            {
                File.Delete(_databasePath);
            }

            if (Directory.Exists(_storeRoot))
            {
                Directory.Delete(_storeRoot, recursive: true);
            }
        }
        catch (IOException)
        {
            // A leftover temp file is not a test failure.
        }
    }
}
