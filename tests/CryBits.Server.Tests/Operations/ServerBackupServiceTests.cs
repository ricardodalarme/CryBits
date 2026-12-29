using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Archive;
using CryBits.Server.Operations;
using CryBits.Server.Options;
using CryBits.Server.Setup;

namespace CryBits.Server.Tests.Operations;

/// <summary>
/// Covers the server's automatic backup policy: the version-change backup, the pre-migration backup,
/// the status reported to health, and the option validation.
/// </summary>
public sealed class ServerBackupServiceTests
{
    [Fact]
    public async Task A_backup_runs_for_a_new_version_or_game_and_not_again_unchanged()
    {
        using var workspace = new Workspace();
        var db = Path.Combine(workspace.Root, "server.db");
        var game = Directory.CreateDirectory(Path.Combine(workspace.Root, "game")).FullName;
        await File.WriteAllTextAsync(Path.Combine(game, "rules.json"), "{}", TestContext.Current.CancellationToken);
        var backups = Path.Combine(workspace.Root, "backups");
        var options = Options(db, game, backups);
        await PersistenceBootstrapper.ApplyMigrationsAsync(options, TestContext.Current.CancellationToken);
        await SeedAsync(options);

        var tracker = new BackupStatusTracker();
        var service = new ServerBackupService(options, tracker);

        var first = await service.EnsureVersionBackupAsync(TestContext.Current.CancellationToken);
        Assert.True(first.IsSuccess, first.IsFailure ? first.Error.Message : null);
        Assert.NotNull(first.Value);
        Assert.Single(BackupFiles.List(backups));
        var snapshot = tracker.Snapshot;
        Assert.NotNull(snapshot.LastBackupAt);
        Assert.True(snapshot.LastBackupBytes > 0);
        Assert.Equal(string.Empty, snapshot.LastBackupProblem);

        // Nothing changed: no new backup is written, and the tracker is seeded from the existing one.
        var trackerAfterRestart = new BackupStatusTracker();
        var restarted = new ServerBackupService(options, trackerAfterRestart);
        var second = await restarted.EnsureVersionBackupAsync(TestContext.Current.CancellationToken);
        Assert.True(second.IsSuccess, second.IsFailure ? second.Error.Message : null);
        Assert.Null(second.Value);
        Assert.Single(BackupFiles.List(backups));
        Assert.NotNull(trackerAfterRestart.Snapshot.LastBackupAt);
        Assert.True(trackerAfterRestart.Snapshot.LastBackupBytes > 0);

        // A new game build changes the game fingerprint: another backup is taken before serving.
        await File.WriteAllTextAsync(
            Path.Combine(game, "rules.json"),
            /*lang=json,strict*/
            """{"changed":true}""",
            TestContext.Current.CancellationToken
        );
        var third = await restarted.EnsureVersionBackupAsync(TestContext.Current.CancellationToken);
        Assert.True(third.IsSuccess, third.IsFailure ? third.Error.Message : null);
        Assert.NotNull(third.Value);
        Assert.Equal(2, BackupFiles.List(backups).Length);
    }

    [Fact]
    public async Task A_migration_backs_up_existing_data_and_skips_an_empty_database()
    {
        using var workspace = new Workspace();
        var emptyDatabase = Path.Combine(workspace.Root, "empty.db");
        var emptyOptions = Options(emptyDatabase, game: null, Path.Combine(workspace.Root, "empty-backups"));
        await PersistenceBootstrapper.ApplyMigrationsAsync(emptyOptions, TestContext.Current.CancellationToken);
        var emptyService = new ServerBackupService(emptyOptions);
        var skipped = await emptyService.BeforeMigrationAsync(TestContext.Current.CancellationToken);
        Assert.True(skipped.IsSuccess, skipped.IsFailure ? skipped.Error.Message : null);
        Assert.Null(skipped.Value);
        Assert.Empty(BackupFiles.List(emptyOptions.Backup.ResolveFolder(emptyOptions)));

        var db = Path.Combine(workspace.Root, "filled.db");
        var backups = Path.Combine(workspace.Root, "filled-backups");
        var options = Options(db, game: null, backups);
        await PersistenceBootstrapper.ApplyMigrationsAsync(options, TestContext.Current.CancellationToken);
        await SeedAsync(options);
        var service = new ServerBackupService(options);
        var taken = await service.BeforeMigrationAsync(TestContext.Current.CancellationToken);
        Assert.True(taken.IsSuccess, taken.IsFailure ? taken.Error.Message : null);
        Assert.NotNull(taken.Value);
        var verified = await BackupVerifier.VerifyAsync(taken.Value!.Path, null, TestContext.Current.CancellationToken);
        Assert.True(verified.IsSuccess, verified.IsFailure ? verified.Error.Message : null);
        Assert.Equal(1, verified.Value.Characters);
    }

    [Fact]
    public async Task A_failed_backup_keeps_the_last_good_one_and_reports_the_problem_to_health()
    {
        using var workspace = new Workspace();
        var db = Path.Combine(workspace.Root, "server.db");
        var options = Options(db, game: null, Path.Combine(workspace.Root, "backups"));
        await PersistenceBootstrapper.ApplyMigrationsAsync(options, TestContext.Current.CancellationToken);
        await SeedAsync(options);

        var tracker = new BackupStatusTracker();
        var service = new ServerBackupService(options, tracker);
        Assert.True((await service.EnsureVersionBackupAsync(TestContext.Current.CancellationToken)).IsSuccess);
        var good = tracker.Snapshot;

        // Make the output folder a file so the next backup cannot write.
        var folder = options.Backup.ResolveFolder(options);
        Directory.Delete(folder, recursive: true);
        await File.WriteAllTextAsync(folder, "not a folder", TestContext.Current.CancellationToken);

        var failed = await service.CreateAsync("test", TestContext.Current.CancellationToken);
        Assert.True(failed.IsFailure);
        Assert.Equal(BackupErrors.CreateFailed, failed.Error.Code);
        var snapshot = tracker.Snapshot;
        Assert.False(string.IsNullOrEmpty(snapshot.LastBackupProblem));
        Assert.Equal(good.LastBackupAt, snapshot.LastBackupAt);

        var verdict = ServerHealthPolicy.Evaluate(
            new ServerRuntimeStatus(
                IsRunning: true,
                IsStopping: false,
                ActiveSessions: 0,
                ContentReady: true,
                SavedCharacters: 0,
                FailedCharacters: 0,
                ProtocolErrors: 0,
                PersistenceFailures: 0,
                FaultedSessions: 0,
                Accepting: true
            )
            {
                LastBackupProblem = snapshot.LastBackupProblem,
                LastBackupAt = snapshot.LastBackupAt,
                LastBackupBytes = snapshot.LastBackupBytes,
            }
        );
        Assert.Equal(ServerHealth.Degraded, verdict.Status);
        Assert.Contains("backup failed", verdict.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Backup_options_are_validated_when_enabled_and_ignored_when_disabled()
    {
        var validator = new ServerOptionsValidator();
        var valid = new ServerOptions();
        Assert.True(validator.Validate(null, valid).Succeeded);

        var invalidEnabled = validator.Validate(
            null,
            valid with
            {
                Backup = new ServerBackupOptions
                {
                    Enabled = true,
                    IntervalHours = 0,
                    Keep = 0,
                },
            }
        );
        Assert.False(invalidEnabled.Succeeded);
        Assert.Contains("IntervalHours", invalidEnabled.FailureMessage, StringComparison.Ordinal);
        Assert.Contains("Keep", invalidEnabled.FailureMessage, StringComparison.Ordinal);

        var disabled = validator.Validate(
            null,
            valid with
            {
                Backup = new ServerBackupOptions
                {
                    Enabled = false,
                    IntervalHours = 0,
                    Keep = 0,
                },
            }
        );
        Assert.True(disabled.Succeeded, disabled.FailureMessage);
    }

    private static ServerOptions Options(string databasePath, string? game, string backups) =>
        new()
        {
            ConnectionString = $"Data Source={databasePath};Pooling=False",
            Game = game ?? string.Empty,
            Persistence = new ServerPersistenceOptions { Provider = ServerPersistenceProvider.Sqlite },
            Backup = new ServerBackupOptions
            {
                Enabled = true,
                Folder = backups,
                Keep = 3,
            },
        };

    private static async Task SeedAsync(ServerOptions options)
    {
        await using var store = EfPersistenceStore.CreateSqlite(options.ResolveConnectionString());
        var account = TestData.Account(id: TestData.AccountId);
        Assert.True((await store.Accounts.CreateAsync(account, TestContext.Current.CancellationToken)).IsSuccess);
        var character = TestData.Character();
        Assert.True((await store.Characters.CreateAsync(character, TestContext.Current.CancellationToken)).IsSuccess);
    }

    private sealed class Workspace : IDisposable
    {
        public Workspace()
        {
            Root = Directory.CreateTempSubdirectory("crybits-server-backup-").FullName;
        }

        public string Root { get; }

        public void Dispose()
        {
            try
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, recursive: true);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A temporary folder still locked is left to the system.
            }
        }
    }
}
