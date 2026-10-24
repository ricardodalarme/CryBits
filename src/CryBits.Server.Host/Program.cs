using CryBits.Server.Composition;
using CryBits.Server.Host;
using CryBits.Server.Options;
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

ServerEndpoints.Map(app);

await app.RunAsync();
