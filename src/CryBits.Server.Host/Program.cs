using CryBits.Server.Composition;
using CryBits.Server.Options;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCryBitsServer(builder.Configuration);
builder.Services.AddHealthChecks().AddCheck<ServerHealthCheck>("server");

var app = builder.Build();

if (args.Any(argument => string.Equals(argument, "--migrate", StringComparison.Ordinal)))
{
    var options = app.Services.GetRequiredService<IOptions<ServerOptions>>().Value;
    var validation = new ServerOptionsValidator().Validate(null, options);
    if (validation.Failed)
    {
        throw new InvalidOperationException(
            "Server configuration is invalid: " + string.Join(" ", validation.Failures ?? []));
    }

    await PersistenceBootstrapper.ApplyMigrationsAsync(options);
    return;
}

app.MapGet(
    "/health",
    async (HealthCheckService health, CancellationToken cancellationToken) =>
    {
        var report = await health.CheckHealthAsync(cancellationToken);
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
    });

var startupOptions = app.Services.GetRequiredService<IOptions<ServerOptions>>().Value;
if (startupOptions.Persistence.AutoMigrate)
{
    await PersistenceBootstrapper.ApplyMigrationsAsync(startupOptions);
}
else
{
    var schema = await PersistenceBootstrapper.VerifyAsync(startupOptions);
    if (schema.IsFailure)
    {
        throw new InvalidOperationException(
            "The database schema is not compatible with this build: " + schema.Error.Code);
    }
}

app.MapGet(
    "/metrics",
    (ServerRuntime runtime) =>
    {
        var status = runtime.Status;
        var text = string.Join(
            '\n',
            "# HELP crybits_server_running Whether the server graph is running.",
            "# TYPE crybits_server_running gauge",
            $"crybits_server_running {(status.IsRunning ? 1 : 0)}",
            "# HELP crybits_server_sessions_active Accepted sessions.",
            "# TYPE crybits_server_sessions_active gauge",
            $"crybits_server_sessions_active {status.ActiveSessions}",
            "# HELP crybits_server_content_ready Whether live content is published.",
            "# TYPE crybits_server_content_ready gauge",
            $"crybits_server_content_ready {(status.ContentReady ? 1 : 0)}",
            "# HELP crybits_server_character_snapshots_saved Character snapshots written.",
            "# TYPE crybits_server_character_snapshots_saved counter",
            $"crybits_server_character_snapshots_saved {status.SavedCharacters}",
            "# HELP crybits_server_character_snapshots_failed Character snapshots that failed.",
            "# TYPE crybits_server_character_snapshots_failed counter",
            $"crybits_server_character_snapshots_failed {status.FailedCharacters}",
            string.Empty);

        return Results.Text(text, "text/plain; version=0.0.4");
    });

await app.RunAsync();

/// <summary>Reports whether the server graph is running.</summary>
internal sealed class ServerHealthCheck : IHealthCheck
{
    private readonly ServerRuntime _runtime;

    public ServerHealthCheck(ServerRuntime runtime)
    {
        _runtime = runtime;
    }

    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var status = _runtime.Status;
        var data = new Dictionary<string, object>
        {
            ["activeSessions"] = status.ActiveSessions,
            ["contentReady"] = status.ContentReady,
            ["savedCharacters"] = status.SavedCharacters,
            ["failedCharacters"] = status.FailedCharacters,
        };

        if (!status.IsRunning)
        {
            return Task.FromResult(
                HealthCheckResult.Unhealthy("The server graph is not running.", data: data));
        }

        return Task.FromResult(
            status.ContentReady
                ? HealthCheckResult.Healthy("The server is running with live content.", data)
                : HealthCheckResult.Degraded("The server is running but content is not ready.", data: data));
    }
}
