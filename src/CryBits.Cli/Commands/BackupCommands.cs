using System.Globalization;
using System.Text.Json;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Archive;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CryBits.Cli.Commands;

/// <summary>Takes a verified backup of the database and the game folder.</summary>
public sealed class BackupCommand : AsyncCommand<BackupSettings>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private readonly IAnsiConsole _console;

    /// <summary>Creates the command.</summary>
    /// <param name="console">The output console.</param>
    public BackupCommand(IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(console);
        _console = console;
        // Paths and JSON lines must stay on one line; console word-wrapping breaks scripts and pipes.
        _console.Profile.Width = int.MaxValue;
    }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        BackupSettings settings,
        CancellationToken cancellationToken
    )
    {
        if (!TryResolveProvider(settings.Provider, settings.Database, out var provider, out var providerError))
        {
            _console.WriteLine("error[backup.invalid_request]: " + providerError);
            return 1;
        }

        var service = new BackupService();
        var result = await service
            .CreateAsync(
                new BackupRequest
                {
                    Database = settings.Database,
                    Provider = provider,
                    GameFolder = string.IsNullOrWhiteSpace(settings.Game) ? null : settings.Game,
                    OutputFolder = settings.To,
                    Keep = settings.Keep,
                    CopyTo = string.IsNullOrWhiteSpace(settings.CopyTo) ? null : settings.CopyTo,
                    Password = PasswordOf(settings.Password),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            _console.WriteLine($"error[{result.Error.Code}]: {result.Error.Message}");
            return 1;
        }

        var value = result.Value;
        if (settings.Json)
        {
            _console.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        success = true,
                        path = value.Path,
                        bytes = value.Bytes,
                        encrypted = value.Encrypted,
                        kept = value.Kept,
                        removed = value.RemovedOld,
                        copiedTo = value.CopiedTo,
                        verified = value.Verification.Summary,
                        createdAt = value.Verification.Manifest.CreatedAt,
                        engineVersion = value.Verification.Manifest.EngineVersion,
                        schema = value.Verification.Manifest.DatabaseSchema,
                    },
                    JsonOptions
                )
            );
            return 0;
        }

        var lines = new List<string>
        {
            "backup: " + value.Path,
            "size: " + value.Bytes.ToString(CultureInfo.InvariantCulture) + " bytes",
            "encrypted: " + (value.Encrypted ? "yes" : "no"),
            "verified: " + value.Verification.Summary,
            "kept: "
                + value.Kept.ToString(CultureInfo.InvariantCulture)
                + " (removed "
                + value.RemovedOld.ToString(CultureInfo.InvariantCulture)
                + " older)",
        };
        if (value.CopiedTo is { } copied)
        {
            lines.Add("copied: " + copied);
        }

        _console.WriteLine(string.Join(Environment.NewLine, lines));
        return 0;
    }

    internal static bool TryResolveProvider(
        string? requested,
        string database,
        out PersistenceProvider provider,
        out string error
    )
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(requested))
        {
            provider = LooksPostgres(database) ? PersistenceProvider.Postgres : PersistenceProvider.Sqlite;
            return true;
        }

        switch (requested.Trim().ToLowerInvariant())
        {
            case "sqlite":
                provider = PersistenceProvider.Sqlite;
                return true;
            case "postgres":
            case "postgresql":
                provider = PersistenceProvider.Postgres;
                return true;
            default:
                provider = PersistenceProvider.Sqlite;
                error = $"Unknown provider '{requested}'; expected sqlite or postgres.";
                return false;
        }
    }

    internal static string? PasswordOf(string? given)
    {
        var value = string.IsNullOrEmpty(given) ? Environment.GetEnvironmentVariable("CRYBITS_BACKUP_PASSWORD") : given;
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static bool LooksPostgres(string database) =>
        database.Contains("Host=", StringComparison.OrdinalIgnoreCase)
        || database.Contains("Server=", StringComparison.OrdinalIgnoreCase)
        || database.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
        || database.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Restores a whole backup or one character, showing what is lost first.</summary>
public sealed class RestoreCommand : AsyncCommand<RestoreSettings>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private readonly IAnsiConsole _console;

    /// <summary>Creates the command.</summary>
    /// <param name="console">The output console.</param>
    public RestoreCommand(IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(console);
        _console = console;
        // Paths and JSON lines must stay on one line; console word-wrapping breaks scripts and pipes.
        _console.Profile.Width = int.MaxValue;
    }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        RestoreSettings settings,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(settings.Backup))
        {
            _console.WriteLine("error[backup.invalid_request]: A backup file is required.");
            return 1;
        }

        var hasTo = !string.IsNullOrWhiteSpace(settings.To);
        var hasDatabase = !string.IsNullOrWhiteSpace(settings.Database);
        if (hasTo && hasDatabase)
        {
            _console.WriteLine(
                "error[backup.invalid_request]: Use either --to for a new folder or --database for an in-place restore."
            );
            return 1;
        }

        if (hasTo && !string.IsNullOrWhiteSpace(settings.Character))
        {
            _console.WriteLine(
                "error[backup.invalid_request]: A single character is restored into an existing database with --database."
            );
            return 1;
        }

        if (!hasTo && !hasDatabase)
        {
            _console.WriteLine("error[backup.invalid_request]: Give --to <folder> or --database <connection>.");
            return 1;
        }

        var service = new BackupService();
        var password = BackupCommand.PasswordOf(settings.Password);
        return string.IsNullOrWhiteSpace(settings.Character)
            ? await RunWholeAsync(service, settings, hasTo, password, cancellationToken).ConfigureAwait(false)
            : await RunCharacterAsync(service, settings, password, cancellationToken).ConfigureAwait(false);
    }

    private async Task<int> RunWholeAsync(
        BackupService service,
        RestoreSettings settings,
        bool toFolder,
        string? password,
        CancellationToken cancellationToken
    )
    {
        if (
            !BackupCommand.TryResolveProvider(
                settings.Provider,
                settings.Database ?? string.Empty,
                out var provider,
                out var error
            )
        )
        {
            _console.WriteLine("error[backup.invalid_request]: " + error);
            return 1;
        }

        if (toFolder)
        {
            var restored = await service
                .RestoreToFolderAsync(
                    new RestoreToFolderRequest
                    {
                        BackupPath = settings.Backup,
                        Password = password,
                        TargetFolder = settings.To!,
                        Force = settings.Force,
                    },
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (restored.IsFailure)
            {
                _console.WriteLine($"error[{restored.Error.Code}]: {restored.Error.Message}");
                return 1;
            }

            var value = restored.Value;
            if (settings.Json)
            {
                _console.WriteLine(
                    JsonSerializer.Serialize(
                        new
                        {
                            success = true,
                            applied = true,
                            targetFolder = value.TargetFolder,
                            databasePath = value.DatabasePath,
                            gameFiles = value.GameFiles,
                            accounts = value.Accounts,
                            characters = value.Characters,
                            verified = value.Verification.Summary,
                        },
                        JsonOptions
                    )
                );
                return 0;
            }

            var lines = new List<string>
            {
                "restored: " + value.TargetFolder,
                "database: " + (value.DatabasePath ?? "(check the guide for the PostgreSQL dump)"),
                "characters: "
                    + value.Characters.ToString(CultureInfo.InvariantCulture)
                    + ", accounts: "
                    + value.Accounts.ToString(CultureInfo.InvariantCulture)
                    + ", game files: "
                    + value.GameFiles.ToString(CultureInfo.InvariantCulture),
                "verified: " + value.Verification.Summary,
            };
            _console.WriteLine(string.Join(Environment.NewLine, lines));
            return 0;
        }

        var inPlace = await service
            .RestoreInPlaceAsync(
                new RestoreInPlaceRequest
                {
                    BackupPath = settings.Backup,
                    Password = password,
                    TargetDatabase = settings.Database!,
                    Provider = provider,
                    TargetGameFolder = string.IsNullOrWhiteSpace(settings.Game) ? null : settings.Game,
                    Force = settings.Force,
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        if (inPlace.IsFailure)
        {
            _console.WriteLine($"error[{inPlace.Error.Code}]: {inPlace.Error.Message}");
            return 1;
        }

        var place = inPlace.Value;
        if (settings.Json)
        {
            _console.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        success = true,
                        applied = place.Applied,
                        warning = place.Warning,
                        database = place.DatabaseTarget,
                        safetyCopy = place.SafetyCopyPath,
                        gameFiles = place.GameFilesRestored,
                        verified = place.Verification.Summary,
                    },
                    JsonOptions
                )
            );
        }
        else
        {
            var lines = new List<string> { "warning: " + place.Warning };
            if (place.Applied)
            {
                lines.Add("restored: " + (place.DatabaseTarget ?? "postgres"));
                if (place.SafetyCopyPath is { } safety)
                {
                    lines.Add("safety copy: " + safety);
                }

                if (place.GameFilesRestored > 0)
                {
                    lines.Add("game files: " + place.GameFilesRestored.ToString(CultureInfo.InvariantCulture));
                }
            }
            else
            {
                lines.Add("not applied: pass --force to restore.");
            }

            _console.WriteLine(string.Join(Environment.NewLine, lines));
        }

        return place.Applied ? 0 : 2;
    }

    private async Task<int> RunCharacterAsync(
        BackupService service,
        RestoreSettings settings,
        string? password,
        CancellationToken cancellationToken
    )
    {
        if (
            !BackupCommand.TryResolveProvider(
                settings.Provider,
                settings.Database ?? string.Empty,
                out var provider,
                out var error
            )
        )
        {
            _console.WriteLine("error[backup.invalid_request]: " + error);
            return 1;
        }

        var compared = await service
            .RestoreCharacterAsync(
                new CharacterRestoreRequest
                {
                    BackupPath = settings.Backup,
                    Password = password,
                    TargetDatabase = settings.Database!,
                    Provider = provider,
                    Character = settings.Character!,
                    Apply = settings.Force,
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        if (compared.IsFailure)
        {
            _console.WriteLine($"error[{compared.Error.Code}]: {compared.Error.Message}");
            return 1;
        }

        var result = compared.Value;
        if (settings.Json)
        {
            _console.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        success = true,
                        applied = result.Applied,
                        characterId = result.CharacterId,
                        backup = result.Backup,
                        current = result.Current,
                        changes = result.Changes,
                        warning = result.Warning,
                        newVersion = result.NewVersion,
                        verified = result.Verification.Summary,
                    },
                    JsonOptions
                )
            );
        }
        else
        {
            var lines = new List<string>
            {
                "character: " + result.Backup.Name + " (" + result.Backup.CharacterId.ToString("D") + ")",
                "backup:   " + Describe(result.Backup),
                "current:  " + (result.Current is { } current ? Describe(current) : "(not in the target database)"),
                "changes:  " + (result.Changes.Length == 0 ? "none" : string.Join("; ", result.Changes)),
                "warning:  " + result.Warning,
                result.Applied
                    ? "restored: version " + result.NewVersion?.ToString(CultureInfo.InvariantCulture)
                    : "not applied: pass --force to restore.",
            };
            _console.WriteLine(string.Join(Environment.NewLine, lines));
        }

        return result.Applied ? 0 : 2;
    }

    private static string Describe(CharacterStateSummary summary) =>
        $"{summary.Name} level {summary.Level.ToString(CultureInfo.InvariantCulture)}, "
        + $"{summary.PlayedTicks.ToString(CultureInfo.InvariantCulture)} played ticks, "
        + $"inventory [{summary.Inventory}], equipment [{summary.Equipment}], "
        + $"version {summary.Version.ToString(CultureInfo.InvariantCulture)}, updated {summary.UpdatedAt:u}";
}
