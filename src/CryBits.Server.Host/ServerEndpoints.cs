using CryBits.Server.Composition;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CryBits.Server.Host;

/// <summary>
/// The host's HTTP surface: liveness and scrape endpoints only.
/// </summary>
/// <remarks>
/// Mapping is a static seam so the endpoint behavior can be tested without starting the production
/// composition root. Admin and gameplay remain on the command API, never on HTTP.
/// </remarks>
public static class ServerEndpoints
{
    /// <summary>Maps <c>/health</c> and <c>/metrics</c> onto an application.</summary>
    /// <param name="app">The host application.</param>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is <see langword="null"/>.</exception>
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/health", HandleHealthAsync);
        app.MapGet("/metrics", HandleMetrics);
    }

    /// <summary>Renders the health payload from the composed health-check service.</summary>
    /// <param name="health">The health-check service.</param>
    /// <param name="cancellationToken">Cancels the checks.</param>
    /// <returns>200 when healthy, otherwise 503 with the same payload.</returns>
    public static async Task<IResult> HandleHealthAsync(
        HealthCheckService health,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(health);

        var report = await health.CheckHealthAsync(cancellationToken).ConfigureAwait(false);
        var payload = new
        {
            status = report.Status.ToString(),
            checks = report.Entries.ToDictionary(
                entry => entry.Key,
                entry => new
                {
                    status = entry.Value.Status.ToString(),
                    description = entry.Value.Description,
                }),
        };

        return report.Status == HealthStatus.Healthy
            ? Results.Ok(payload)
            : Results.Json(payload, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary>Renders the plain-text metrics payload.</summary>
    /// <param name="runtime">The server runtime to read.</param>
    /// <returns>A Prometheus text response.</returns>
    public static IResult HandleMetrics(ServerRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);

        return Results.Text(
            ServerMetricsText.Render(runtime.Status),
            "text/plain; version=0.0.4");
    }
}

/// <summary>Reports whether the server graph is running and able to accept sessions.</summary>
public sealed class ServerHealthCheck : IHealthCheck
{
    private readonly ServerRuntime _runtime;

    /// <summary>Creates the check.</summary>
    /// <param name="runtime">The runtime under observation.</param>
    /// <exception cref="ArgumentNullException"><paramref name="runtime"/> is <see langword="null"/>.</exception>
    public ServerHealthCheck(ServerRuntime runtime)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
    }

    /// <inheritdoc />
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var status = _runtime.Status;
        var verdict = ServerHealthPolicy.Evaluate(status);
        var data = new Dictionary<string, object>
        {
            ["activeSessions"] = status.ActiveSessions,
            ["contentReady"] = status.ContentReady,
            ["savedCharacters"] = status.SavedCharacters,
            ["failedCharacters"] = status.FailedCharacters,
            ["protocolErrors"] = status.ProtocolErrors,
            ["persistenceFailures"] = status.PersistenceFailures,
            ["faultedSessions"] = status.FaultedSessions,
            ["accepting"] = status.Accepting,
        };

        var result = verdict.Status switch
        {
            ServerHealth.Healthy => HealthCheckResult.Healthy(verdict.Description, data),
            ServerHealth.Degraded => HealthCheckResult.Degraded(verdict.Description, data: data),
            _ => HealthCheckResult.Unhealthy(verdict.Description, data: data),
        };

        return Task.FromResult(result);
    }
}
