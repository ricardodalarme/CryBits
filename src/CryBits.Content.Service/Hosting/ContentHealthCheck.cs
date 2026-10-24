using CryBits.Content.Service.Persistence;
using CryBits.Content.Store;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CryBits.Content.Service.Hosting;

/// <summary>
/// Verifies that the content database is reachable and the content-addressed store is writable.
/// </summary>
/// <remarks>
/// The probe is read-mostly and never touches a live catalog. It is intentionally separate from the
/// game-server health check; a content-service failure must not be reported as a game-server failure.
/// </remarks>
public sealed class ContentHealthCheck : IHealthCheck
{
    private readonly IDbContextFactory<ContentServiceDbContext> _contexts;
    private readonly FileSystemContentStore _store;

    /// <summary>Creates the health check.</summary>
    /// <param name="contexts">The content database context factory.</param>
    /// <param name="store">The content store.</param>
    public ContentHealthCheck(
        IDbContextFactory<ContentServiceDbContext> contexts,
        FileSystemContentStore store)
    {
        ArgumentNullException.ThrowIfNull(contexts);
        ArgumentNullException.ThrowIfNull(store);
        _contexts = contexts;
        _store = store;
    }

    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var data = new Dictionary<string, object>(StringComparer.Ordinal);
        try
        {
            await using var db = await _contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            if (!await db.Database.CanConnectAsync(cancellationToken).ConfigureAwait(false))
            {
                return HealthCheckResult.Unhealthy("The content database is not reachable.", data: data);
            }

            data["storeRoot"] = _store.RootPath;
            var probe = Path.Combine(_store.RootPath, ".health-" + Path.GetRandomFileName());
            await File.WriteAllBytesAsync(probe, [0], cancellationToken).ConfigureAwait(false);
            File.Delete(probe);
            return HealthCheckResult.Healthy("The content database and store are available.", data);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            data["error"] = exception.GetType().Name;
            return HealthCheckResult.Unhealthy("The content store or database failed its probe.", exception, data);
        }
    }
}
