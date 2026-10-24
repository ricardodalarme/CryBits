using CryBits.Server.Composition;
using CryBits.Server.Options;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCryBitsServer(builder.Configuration);
builder.Services.AddHealthChecks().AddCheck<ServerHealthCheck>("server");

// The host owns the graceful-shutdown budget; the server options feed it so one value governs both.
var shutdownTimeoutSeconds =
    builder.Configuration.GetValue<int?>($"{ServerOptions.SectionName}:{nameof(ServerOptions.ShutdownTimeoutSeconds)}")
    ?? new ServerOptions().ShutdownTimeoutSeconds;
builder.Services.Configure<HostOptions>(
    options => options.ShutdownTimeout = TimeSpan.FromSeconds(shutdownTimeoutSeconds));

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

// Production startup never migrates implicitly: a stale schema fails fast instead of being mutated by
// a running process. An operator applies migrations explicitly with `--migrate`.
var startupOptions = app.Services.GetRequiredService<IOptions<ServerOptions>>().Value;
var schema = await PersistenceBootstrapper.VerifyAsync(startupOptions);
if (schema.IsFailure)
{
    throw new InvalidOperationException(
        "The database schema is not compatible with this build: " + schema.Error.Code);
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

app.MapGet(
    "/metrics",
    (ServerRuntime runtime) => Results.Text(ServerMetricsText.Render(runtime.Status), "text/plain; version=0.0.4"));

await app.RunAsync();

/// <summary>Reports whether the server graph is running and able to accept sessions.</summary>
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
        var verdict = ServerHealthPolicy.Evaluate(status);
        var data = new Dictionary<string, object>
        {
            ["activeSessions"] = status.ActiveSessions,
            ["contentReady"] = status.ContentReady,
            ["savedCharacters"] = status.SavedCharacters,
            ["failedCharacters"] = status.FailedCharacters,
            ["protocolErrors"] = status.ProtocolErrors,
            ["persistenceFailures"] = status.PersistenceFailures,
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
