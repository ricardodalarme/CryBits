using CryBits.Content.Service.Content;
using CryBits.Content.Service.Hosting;
using CryBits.Content.Service.Persistence;
using CryBits.Content.Store;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Content.Service.Hosting;

/// <summary>
/// Shared service registration for the production host and integration tests.
/// </summary>
/// <remarks>
/// The composition root is the only place that binds the protocol to the store, the database, and the
/// clock. Keeping it in one extension means a test host and the real host cannot drift apart.
/// </remarks>
public static class ContentServiceRegistration
{
    /// <summary>Registers every content-service dependency.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="connectionString">The content database connection string.</param>
    /// <param name="options">The content-service options.</param>
    /// <returns>The same collection for chaining.</returns>
    public static IServiceCollection AddContentService(
        this IServiceCollection services,
        string connectionString,
        ContentServiceOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentNullException.ThrowIfNull(options);

        services.AddSingleton(options);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IContentTokenDirectory>(new ConfiguredContentTokenDirectory(options));
        services.AddSingleton(sp => new ContentAuthInterceptor(
            sp.GetRequiredService<IContentTokenDirectory>()));

        services.AddDbContextFactory<ContentServiceDbContext>(
            database => database.UseNpgsql(connectionString));

        services.AddSingleton<FileSystemContentStore>(_ =>
            new FileSystemContentStore(new FileSystemContentStoreOptions { RootPath = options.StoreRoot }));
        services.AddSingleton<IContentBundleStore>(sp => sp.GetRequiredService<FileSystemContentStore>());
        services.AddSingleton<IContentAssetStore>(sp => sp.GetRequiredService<FileSystemContentStore>());
        services.AddSingleton<IContentStoreMaintenance>(sp => sp.GetRequiredService<FileSystemContentStore>());

        services.AddSingleton<ContentMetrics>();
        services.AddSingleton<RevisionWatchHub>();
        services.AddSingleton<ContentWorkspaceService>();
        services.AddSingleton<ContentPublishService>();

        services.AddGrpc(grpc =>
        {
            ContentGrpcLimits.Apply(grpc);
            grpc.Interceptors.Add<ContentAuthInterceptor>();
        });
        services.AddHealthChecks().AddCheck<ContentHealthCheck>("content");
        return services;
    }

    /// <summary>Applies the content database migrations.</summary>
    /// <param name="services">The built provider.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the schema is current.</returns>
    public static async Task EnsureContentSchemaAsync(
        this IServiceProvider services,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        await using var scope = services.CreateAsyncScope();
        var context = await scope.ServiceProvider
            .GetRequiredService<IDbContextFactory<ContentServiceDbContext>>()
            .CreateDbContextAsync(ct)
            .ConfigureAwait(false);
        await ContentServiceSchema.EnsureAsync(context, ct).ConfigureAwait(false);
    }
}
