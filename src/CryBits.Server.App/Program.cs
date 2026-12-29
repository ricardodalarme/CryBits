using CryBits.Server.App;
using CryBits.Server.Operations;
using CryBits.Server.Options;
using CryBits.Server.Setup;
using Microsoft.Extensions.Options;

var migrate = args.Contains("--migrate", StringComparer.Ordinal);
var exitOnEof = args.Contains("--exit-on-eof", StringComparer.Ordinal);
var arguments = args.Where(static argument => argument is not "--migrate" and not "--exit-on-eof").ToArray();
var builder = WebApplication.CreateBuilder(arguments);
builder.Configuration.AddCommandLine(
    arguments,
    new Dictionary<string, string>
    {
        ["--game"] = $"{ServerOptions.SectionName}:{nameof(ServerOptions.Game)}",
        ["--listen"] = $"{ServerOptions.SectionName}:Network:ListenHost",
        ["--port"] = $"{ServerOptions.SectionName}:Network:ListenPort",
        ["--database"] = $"{ServerOptions.SectionName}:ConnectionString",
        ["--development"] = $"{ServerOptions.SectionName}:{nameof(ServerOptions.Development)}",
        ["--seed"] = $"{ServerOptions.SectionName}:{nameof(ServerOptions.ZoneWorldSeed)}",
        ["--real-clock"] = $"{ServerOptions.SectionName}:{nameof(ServerOptions.ClockFollowsRealTime)}",
        ["--record"] = $"{ServerOptions.SectionName}:{nameof(ServerOptions.Record)}",
        ["--public-host"] = $"{ServerOptions.SectionName}:Network:PublicHost",
        ["--login-host"] = $"{ServerOptions.SectionName}:Network:LoginHost",
        ["--login-port"] = $"{ServerOptions.SectionName}:Network:LoginPort",
        ["--public-game-host"] = $"{ServerOptions.SectionName}:Network:PublicGameHost",
        ["--public-game-port"] = $"{ServerOptions.SectionName}:Network:PublicGamePort",
    }
);

// Health and metrics stay on this computer. The default port 5000 is taken by AirPlay on macOS.
if (string.IsNullOrEmpty(builder.Configuration["urls"]))
{
    builder.WebHost.UseUrls("http://127.0.0.1:7780");
}

// A real server's clock goes on while it is down; a development server starts at the rules' start hour.
if (!builder.Configuration.GetValue<bool>($"{ServerOptions.SectionName}:{nameof(ServerOptions.Development)}"))
{
    builder.Configuration[$"{ServerOptions.SectionName}:{nameof(ServerOptions.ClockFollowsRealTime)}"] ??= "true";
}

builder.Services.AddCryBitsServer(builder.Configuration);
builder.Services.AddSingleton(new ServerConsoleOptions(exitOnEof));
builder.Services.AddHostedService<ServerConsole>();
builder.Services.AddHealthChecks().AddCheck<ServerHealthCheck>("server");

// The host owns the graceful-shutdown budget; the server options feed it so one value governs both.
var shutdownTimeoutSeconds = builder.Configuration.GetValue<int?>(
    $"{ServerOptions.SectionName}:{nameof(ServerOptions.ShutdownTimeoutSeconds)}"
) ?? new ServerOptions().ShutdownTimeoutSeconds;
if (shutdownTimeoutSeconds <= 0)
{
    await Console
        .Error.WriteLineAsync(
            $"{ServerOptions.SectionName}:{nameof(ServerOptions.ShutdownTimeoutSeconds)} must be positive."
        )
        .ConfigureAwait(false);
    Environment.ExitCode = 1;
    return;
}

builder.Services.Configure<HostOptions>(options =>
    options.ShutdownTimeout = TimeSpan.FromSeconds(shutdownTimeoutSeconds)
);

await using var app = builder.Build();

var startupOptions = app.Services.GetRequiredService<IOptions<ServerOptions>>().Value;
if (migrate)
{
    // A migration changes the database schema: always take a verifiable backup first when there is data.
    var backups = app.Services.GetRequiredService<ServerBackupService>();
    var backup = await backups.BeforeMigrationPathAsync();
    if (backup.IsFailure)
    {
        await Console
            .Error.WriteLineAsync("The database could not be backed up before migrating: " + backup.Error.Message)
            .ConfigureAwait(false);
        Environment.ExitCode = 1;
        return;
    }

    if (backup.Value is { } taken)
    {
        Console.WriteLine("Backup before migrating: " + taken);
    }

    await PersistenceBootstrapper.ApplyMigrationsAsync(startupOptions);
    return;
}

ServerGameState game;
try
{
    game = app.Services.GetRequiredService<ServerGameState>();
}
catch (Exception error) when (error is not OutOfMemoryException)
{
    await Console.Error.WriteLineAsync("The game could not be loaded: " + error.Message).ConfigureAwait(false);
    Environment.ExitCode = 1;
    return;
}

foreach (var warning in game.Warnings)
{
    await Console.Error.WriteLineAsync("Module warning: " + warning).ConfigureAwait(false);
}

// Held while the server runs, before touching the SQLite file, so another server, single-player client,
// or repair never opens or modifies rows under it.
using var databaseLock = PersistenceBootstrapper.TryLockDatabase(startupOptions);
if (databaseLock is null)
{
    await Console.Error.WriteLineAsync("Another server or a repair is using this database.").ConfigureAwait(false);
    Environment.ExitCode = 1;
    return;
}

// A new SQLite file gets its schema. An existing database is never migrated by a running server: a stale
// schema fails fast, and an operator applies migrations with `--migrate`.
await PersistenceBootstrapper.CreateIfMissingAsync(startupOptions);
var schema = await PersistenceBootstrapper.VerifyAsync(startupOptions);
if (schema.IsFailure)
{
    await Console
        .Error.WriteLineAsync("The database schema is not compatible with this build: " + schema.Error.Code)
        .ConfigureAwait(false);
    Environment.ExitCode = 1;
    return;
}

ServerEndpoints.Map(app);

await app.RunAsync();
