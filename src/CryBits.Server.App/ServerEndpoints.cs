using CryBits.Server.Composition;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CryBits.Server.App;

/// <summary>
/// The host's HTTP surface: liveness, readiness, degraded health and scrape endpoints only.
/// </summary>
/// <remarks>
/// Mapping is a static seam so the endpoint behavior can be tested without starting the production
/// composition root. Admin and gameplay remain on the command API, never on HTTP.
/// </remarks>
public static class ServerEndpoints
{
    /// <summary>Maps the health and metrics endpoints onto an application.</summary>
    /// <param name="app">The host application.</param>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is <see langword="null"/>.</exception>
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/health", HandleHealthAsync);
        app.MapGet("/health/live", HandleLive);
        app.MapGet("/health/ready", HandleReady);
        app.MapGet("/health/degraded", HandleDegraded);
        app.MapGet("/metrics", HandleMetrics);
    }

    /// <summary>Renders the health payload from the composed health-check service.</summary>
    /// <param name="health">The health-check service.</param>
    /// <param name="runtime">The runtime whose status describes running, ready and degraded clearly.</param>
    /// <param name="cancellationToken">Cancels the checks.</param>
    /// <returns>200 when healthy, otherwise 503 with the same payload.</returns>
    public static async Task<IResult> HandleHealthAsync(
        HealthCheckService health,
        ServerRuntime runtime,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(health);
        ArgumentNullException.ThrowIfNull(runtime);

        var report = await health.CheckHealthAsync(cancellationToken).ConfigureAwait(false);
        var status = runtime.Status;
        var running = IsRunning(status);
        var ready = IsReady(status);
        var payload = new
        {
            status = report.Status.ToString(),
            running,
            ready,
            degraded = report.Status == HealthStatus.Degraded,
            backup = new
            {
                lastAt = status.LastBackupAt,
                bytes = status.LastBackupBytes,
                path = status.LastBackupPath,
                problem = status.LastBackupProblem,
            },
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

    /// <summary>Reports liveness: whether the listener and session loops are running.</summary>
    /// <param name="runtime">The runtime under observation.</param>
    /// <returns>200 when running, otherwise 503.</returns>
    public static IResult HandleLive(ServerRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        var status = runtime.Status;
        var running = IsRunning(status);
        var payload = new
        {
            status = running ? "running" : "stopped",
            running,
        };

        return running
            ? Results.Ok(payload)
            : Results.Json(payload, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary>Reports readiness: whether the server can admit players with live content.</summary>
    /// <param name="runtime">The runtime under observation.</param>
    /// <returns>200 when ready, otherwise 503.</returns>
    public static IResult HandleReady(ServerRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        var status = runtime.Status;
        var ready = IsReady(status);
        var payload = new
        {
            status = ready ? "ready" : "not_ready",
            ready,
            running = IsRunning(status),
            accepting = status.Accepting,
            contentReady = status.ContentReady,
        };

        return ready
            ? Results.Ok(payload)
            : Results.Json(payload, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary>Reports the degraded verdict separately from plain liveness and readiness.</summary>
    /// <param name="runtime">The runtime under observation.</param>
    /// <returns>200 for healthy or degraded, 503 when unhealthy; the payload states the verdict.</returns>
    public static IResult HandleDegraded(ServerRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        var status = runtime.Status;
        var verdict = ServerHealthPolicy.Evaluate(status);
        var degraded = verdict.Status == ServerHealth.Degraded;
        var payload = new
        {
            status = verdict.Status.ToString(),
            degraded,
            running = IsRunning(status),
            ready = IsReady(status),
            description = verdict.Description,
        };

        return verdict.Status == ServerHealth.Unhealthy
            ? Results.Json(payload, statusCode: StatusCodes.Status503ServiceUnavailable)
            : Results.Ok(payload);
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

    private static bool IsRunning(ServerRuntimeStatus status) => status.IsRunning && !status.IsStopping;

    private static bool IsReady(ServerRuntimeStatus status) =>
        IsRunning(status) && status.Accepting && status.ContentReady;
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
            ["lastBackupAt"] = status.LastBackupAt?.ToString("O") ?? string.Empty,
            ["lastBackupBytes"] = status.LastBackupBytes,
            ["lastBackupProblem"] = status.LastBackupProblem,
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
