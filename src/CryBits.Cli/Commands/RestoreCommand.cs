using System.Globalization;
using System.Text.Json;
using CryBits.Persistence.EntityFrameworkCore.Archive;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CryBits.Cli.Commands;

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

        var password = BackupCommand.PasswordOf(settings.Password);
        return string.IsNullOrWhiteSpace(settings.Character)
            ? await RunWholeAsync(settings, hasTo, password, cancellationToken).ConfigureAwait(false)
            : await RunCharacterAsync(settings, password, cancellationToken).ConfigureAwait(false);
    }

    private async Task<int> RunWholeAsync(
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
            var restored = await BackupRestorer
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

        var inPlace = await BackupRestorer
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
                cancellationToken: cancellationToken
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

        var compared = await BackupRestorer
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
