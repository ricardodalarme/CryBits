using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Archive;
using CryBits.Persistence.Records;
using CryBits.Persistence.Tests.EfCore;
using CryBits.Persistence.Tests.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;

namespace CryBits.Persistence.Tests.Archive;

/// <summary>
/// Covers taking, verifying, retaining and restoring backups: whole-server folder restores, in-place
/// restores, and a single character with a comparison first.
/// </summary>
public sealed class BackupServiceTests
{
    [Fact]
    public async Task A_backup_restores_a_deleted_database_and_game_folder_with_two_characters()
    {
        using var workspace = new Workspace();
        var databasePath = Path.Combine(workspace.Root, "server.db");
        var connection = Connection(databasePath);
        await MigrateAsync(connection);
        var first = TestData.Character(
            id: TestData.CharacterId,
            accountId: TestData.AccountId,
            nameNormalized: "ARIA",
            nameDisplay: "Aria",
            state: TestData.State(
                displayName: "Aria",
                level: 7,
                inventory: [new InventorySlotState(0, TestData.ItemId, 42), new InventorySlotState(4, SecondItem, 1)],
                sections:
                [
                    new StoredModuleSection(
                        "mygame.mining",
                        2, /*lang=json,strict*/
                        """{"ore":3}"""
                    ),
                ]
            )
        );
        var second = TestData.Character(
            id: TestData.OtherCharacterId,
            accountId: TestData.OtherAccountId,
            nameNormalized: "BRUNA",
            nameDisplay: "Bruna",
            state: TestData.State(
                displayName: "Bruna",
                level: 12,
                inventory: [new InventorySlotState(1, TestData.ItemId, 9)]
            )
        );
        await SeedAsync(connection, first, second);
        await WriteGameAsync(workspace.Root, "game");
        var gameFolder = Path.Combine(workspace.Root, "game");
        var backups = Path.Combine(workspace.Root, "backups");

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 23, 4, 0, 0, TimeSpan.Zero));
        var created = await BackupCreator.CreateAsync(
            new BackupRequest
            {
                Database = connection,
                GameFolder = gameFolder,
                OutputFolder = backups,
                Keep = 5,
                Password = "open-sesame-1",
            },
            clock,
            TestContext.Current.CancellationToken
        );

        Assert.True(created.IsSuccess, created.IsFailure ? created.Error.Message : null);
        Assert.True(created.Value.Encrypted);
        Assert.True(created.Value.Verification.DatabaseChecked);
        Assert.Equal(2, created.Value.Verification.Characters);
        Assert.Equal(2, created.Value.Verification.Accounts);
        Assert.True(File.Exists(created.Value.Path));

        // The original database and game folder are gone; the backup is the only source left.
        File.Delete(databasePath);
        File.Delete(databasePath + "-wal");
        File.Delete(databasePath + "-shm");
        Directory.Delete(gameFolder, recursive: true);
        Assert.False(File.Exists(databasePath));

        var restored = await BackupRestorer.RestoreToFolderAsync(
            new RestoreToFolderRequest
            {
                BackupPath = created.Value.Path,
                Password = "open-sesame-1",
                TargetFolder = Path.Combine(workspace.Root, "restored"),
            },
            TestContext.Current.CancellationToken
        );

        Assert.True(restored.IsSuccess, restored.IsFailure ? restored.Error.Message : null);
        Assert.Equal(2, restored.Value.Characters);
        Assert.Equal(2, restored.Value.Accounts);
        Assert.Equal(2, restored.Value.GameFiles);
        Assert.Equal(
            "map",
            File.ReadAllText(Path.Combine(workspace.Root, "restored", "game", "maps", "village.json")).Trim()
        );

        var restoredConnection = Connection(restored.Value.DatabasePath!);
        await using var store = EfPersistenceStore.CreateSqlite(restoredConnection);
        var loadedFirst = await store.Characters.GetAsync(first.Id, TestContext.Current.CancellationToken);
        Assert.True(loadedFirst.IsSuccess, loadedFirst.IsFailure ? loadedFirst.Error.Message : null);
        Assert.True(first.State.ContentEquals(loadedFirst.Value.State));
        Assert.Single(loadedFirst.Value.State.Sections);
        Assert.Equal("mygame.mining", loadedFirst.Value.State.Sections[0].Name);
        Assert.Equal( /*lang=json,strict*/
            """{"ore":3}""",
            loadedFirst.Value.State.Sections[0].Data
        );

        var loadedSecond = await store.Characters.GetAsync(second.Id, TestContext.Current.CancellationToken);
        Assert.True(loadedSecond.IsSuccess, loadedSecond.IsFailure ? loadedSecond.Error.Message : null);
        Assert.True(second.State.ContentEquals(loadedSecond.Value.State));

        // Both characters continue: a save advances the version and survives a fresh read.
        var updatedState = loadedFirst.Value.State with { Level = 8 };
        var saved = await store.Characters.UpdateAsync(
            loadedFirst.Value.WithState(updatedState, loadedFirst.Value.ContentRevision, TestData.Updated, null),
            loadedFirst.Value.Version,
            TestContext.Current.CancellationToken
        );
        Assert.True(saved.IsSuccess, saved.IsFailure ? saved.Error.Message : null);
        Assert.Equal(first.Version + 1, saved.Value.Version);

        var reloaded = await store.Characters.GetAsync(first.Id, TestContext.Current.CancellationToken);
        Assert.True(reloaded.IsSuccess);
        Assert.Equal(8, reloaded.Value.State.Level);
    }

    [Fact]
    public async Task A_password_protected_backup_needs_the_password_and_a_changed_byte_is_refused()
    {
        using var workspace = new Workspace();
        var databasePath = Path.Combine(workspace.Root, "server.db");
        var connection = Connection(databasePath);
        await MigrateAsync(connection);
        await SeedAsync(connection, TestData.Character());

        var created = await BackupCreator.CreateAsync(
            new BackupRequest
            {
                Database = connection,
                OutputFolder = Path.Combine(workspace.Root, "backups"),
                Password = "correct-horse",
            },
            cancellationToken: TestContext.Current.CancellationToken
        );
        Assert.True(created.IsSuccess, created.IsFailure ? created.Error.Message : null);

        var missingPassword = await BackupVerifier.VerifyAsync(
            created.Value.Path,
            null,
            TestContext.Current.CancellationToken
        );
        Assert.True(missingPassword.IsFailure);
        Assert.Equal(BackupErrors.WrongPassword, missingPassword.Error.Code);

        var wrongPassword = await BackupVerifier.VerifyAsync(
            created.Value.Path,
            "wrong-horse",
            TestContext.Current.CancellationToken
        );
        Assert.True(wrongPassword.IsFailure);
        Assert.Equal(BackupErrors.WrongPassword, wrongPassword.Error.Code);

        // Rotate one byte in the ciphertext: authenticated encryption must refuse it.
        var bytes = await File.ReadAllBytesAsync(created.Value.Path, TestContext.Current.CancellationToken);
        bytes[bytes.Length / 2] ^= 0x40;
        await File.WriteAllBytesAsync(created.Value.Path, bytes, TestContext.Current.CancellationToken);
        var tampered = await BackupVerifier.VerifyAsync(
            created.Value.Path,
            "correct-horse",
            TestContext.Current.CancellationToken
        );
        Assert.True(tampered.IsFailure);
    }

    [Fact]
    public async Task A_plain_backup_verifies_and_a_modified_payload_is_detected()
    {
        using var workspace = new Workspace();
        var databasePath = Path.Combine(workspace.Root, "server.db");
        var connection = Connection(databasePath);
        await MigrateAsync(connection);
        await SeedAsync(connection, TestData.Character());

        var created = await BackupCreator.CreateAsync(
            new BackupRequest { Database = connection, OutputFolder = Path.Combine(workspace.Root, "backups") },
            cancellationToken: TestContext.Current.CancellationToken
        );
        Assert.True(created.IsSuccess, created.IsFailure ? created.Error.Message : null);
        Assert.False(created.Value.Encrypted);
        Assert.Equal(1, created.Value.Verification.Characters);

        var verified = await BackupVerifier.VerifyAsync(
            created.Value.Path,
            null,
            TestContext.Current.CancellationToken
        );
        Assert.True(verified.IsSuccess, verified.IsFailure ? verified.Error.Message : null);

        // A non-backup file is refused instead of being read as an archive.
        var notABackup = Path.Combine(workspace.Root, "not-a-backup.cbbackup");
        await File.WriteAllTextAsync(notABackup, "hello", TestContext.Current.CancellationToken);
        var refused = await BackupVerifier.VerifyAsync(notABackup, null, TestContext.Current.CancellationToken);
        Assert.True(refused.IsFailure);
        Assert.Equal(BackupErrors.InvalidFormat, refused.Error.Code);
    }

    [Fact]
    public async Task Retention_keeps_the_newest_backups_and_copy_to_receives_an_identical_copy()
    {
        using var workspace = new Workspace();
        var databasePath = Path.Combine(workspace.Root, "server.db");
        var connection = Connection(databasePath);
        await MigrateAsync(connection);
        await SeedAsync(connection, TestData.Character());

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 23, 4, 0, 0, TimeSpan.Zero));
        var backups = Path.Combine(workspace.Root, "backups");
        var copy = Path.Combine(workspace.Root, "copy");
        string? latest = null;
        for (var index = 0; index < 3; index++)
        {
            clock.Advance(TimeSpan.FromMinutes(1));
            var created = await BackupCreator.CreateAsync(
                new BackupRequest
                {
                    Database = connection,
                    OutputFolder = backups,
                    Keep = 2,
                    CopyTo = copy,
                },
                clock,
                TestContext.Current.CancellationToken
            );
            Assert.True(created.IsSuccess, created.IsFailure ? created.Error.Message : null);
            latest = created.Value.Path;
            Assert.Equal(index == 2 ? 1 : 0, created.Value.RemovedOld);
        }

        var listed = BackupFiles.List(backups);
        Assert.Equal(2, listed.Length);
        Assert.Equal(latest, listed[0].Path);
        var copied = Path.Combine(copy, Path.GetFileName(latest!));
        Assert.True(File.Exists(copied));
        Assert.Equal(File.ReadAllBytes(latest!), File.ReadAllBytes(copied));
    }

    [Fact]
    public async Task A_missing_database_fails_without_leaving_a_backup_file()
    {
        using var workspace = new Workspace();
        var backups = Path.Combine(workspace.Root, "backups");
        var result = await BackupCreator.CreateAsync(
            new BackupRequest
            {
                Database = Connection(Path.Combine(workspace.Root, "missing.db")),
                OutputFolder = backups,
            },
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.True(result.IsFailure);
        Assert.Equal(BackupErrors.DatabaseFailed, result.Error.Code);
        Assert.True(!Directory.Exists(backups) || !Directory.EnumerateFiles(backups, "*.cbbackup").Any());
    }

    [Fact]
    public async Task Single_character_restore_shows_changes_and_replaces_only_that_row()
    {
        using var workspace = new Workspace();
        var databasePath = Path.Combine(workspace.Root, "server.db");
        var connection = Connection(databasePath);
        await MigrateAsync(connection);
        var aria = TestData.Character(
            id: TestData.CharacterId,
            nameNormalized: "ARIA",
            nameDisplay: "Aria",
            state: TestData.State(
                displayName: "Aria",
                level: 5,
                inventory: [new InventorySlotState(0, TestData.ItemId, 5)]
            )
        );
        // Aria had dropped two that still lay on the ground when the backup was taken.
        aria = aria.WithState(
            aria.State with
            {
                Owed = [new OwedItemState(TestData.ItemId, 2, 10)],
            },
            aria.ContentRevision,
            aria.UpdatedAt,
            aria.LastSeenAt
        );
        var bruna = TestData.Character(
            id: TestData.OtherCharacterId,
            accountId: TestData.OtherAccountId,
            nameNormalized: "BRUNA",
            nameDisplay: "Bruna",
            state: TestData.State(
                displayName: "Bruna",
                level: 9,
                inventory: [new InventorySlotState(0, TestData.ItemId, 1)]
            )
        );
        await SeedAsync(connection, aria, bruna);

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 23, 4, 0, 0, TimeSpan.Zero));
        var created = await BackupCreator.CreateAsync(
            new BackupRequest { Database = connection, OutputFolder = Path.Combine(workspace.Root, "backups") },
            clock,
            TestContext.Current.CancellationToken
        );
        Assert.True(created.IsSuccess, created.IsFailure ? created.Error.Message : null);

        // Aria changes after the backup; Bruna stays as she was.
        await using (var store = EfPersistenceStore.CreateSqlite(connection))
        {
            var current = await store.Characters.GetAsync(aria.Id, TestContext.Current.CancellationToken);
            Assert.True(current.IsSuccess);
            var changed = current.Value.WithState(
                current.Value.State with
                {
                    Level = 11,
                    PlayedTicks = 5000,
                    Inventory = [new InventorySlotState(0, TestData.ItemId, 2)],
                },
                current.Value.ContentRevision,
                TestData.Updated,
                null
            );
            var saved = await store.Characters.UpdateAsync(
                changed,
                current.Value.Version,
                TestContext.Current.CancellationToken
            );
            Assert.True(saved.IsSuccess, saved.IsFailure ? saved.Error.Message : null);
        }

        var compared = await BackupRestorer.RestoreCharacterAsync(
            new CharacterRestoreRequest
            {
                BackupPath = created.Value.Path,
                TargetDatabase = connection,
                Character = "Aria",
                Apply = false,
            },
            TestContext.Current.CancellationToken
        );
        Assert.True(compared.IsSuccess, compared.IsFailure ? compared.Error.Message : null);
        Assert.False(compared.Value.Applied);
        Assert.NotNull(compared.Value.Current);
        Assert.Equal(11, compared.Value.Current!.Level);
        Assert.Equal(5, compared.Value.Backup.Level);
        Assert.Contains(compared.Value.Changes, change => change.Contains("level 11 -> 5", StringComparison.Ordinal));
        Assert.Contains("lost", compared.Value.Warning, StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"2 x {TestData.ItemId.Value:D}", compared.Value.Warning, StringComparison.Ordinal);

        await using (var store = EfPersistenceStore.CreateSqlite(connection))
        {
            var unchanged = await store.Characters.GetAsync(aria.Id, TestContext.Current.CancellationToken);
            Assert.True(unchanged.IsSuccess);
            Assert.Equal(11, unchanged.Value.State.Level);
        }

        var applied = await BackupRestorer.RestoreCharacterAsync(
            new CharacterRestoreRequest
            {
                BackupPath = created.Value.Path,
                TargetDatabase = connection,
                Character = aria.Id.ToString("D"),
                Apply = true,
            },
            TestContext.Current.CancellationToken
        );
        Assert.True(applied.IsSuccess, applied.IsFailure ? applied.Error.Message : null);
        Assert.True(applied.Value.Applied);
        Assert.Equal(aria.Version + 2, applied.Value.NewVersion);

        await using (var store = EfPersistenceStore.CreateSqlite(connection))
        {
            var restored = await store.Characters.GetAsync(aria.Id, TestContext.Current.CancellationToken);
            Assert.True(restored.IsSuccess);
            Assert.True(aria.State.ContentEquals(restored.Value.State));
            Assert.Equal(aria.Version + 2, restored.Value.Version);

            var other = await store.Characters.GetAsync(bruna.Id, TestContext.Current.CancellationToken);
            Assert.True(other.IsSuccess);
            Assert.True(bruna.State.ContentEquals(other.Value.State));
        }

        var missing = await BackupRestorer.RestoreCharacterAsync(
            new CharacterRestoreRequest
            {
                BackupPath = created.Value.Path,
                TargetDatabase = connection,
                Character = "Nobody",
                Apply = false,
            },
            TestContext.Current.CancellationToken
        );
        Assert.True(missing.IsFailure);
        Assert.Equal(BackupErrors.CharacterNotFound, missing.Error.Code);
    }

    [Fact]
    public async Task In_place_restore_warns_first_then_keeps_a_safety_copy_when_forced()
    {
        using var workspace = new Workspace();
        var databasePath = Path.Combine(workspace.Root, "server.db");
        var connection = Connection(databasePath);
        await MigrateAsync(connection);
        var aria = TestData.Character(
            id: TestData.CharacterId,
            nameNormalized: "ARIA",
            nameDisplay: "Aria",
            state: TestData.State(displayName: "Aria", level: 5)
        );
        await SeedAsync(connection, aria);

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 23, 4, 0, 0, TimeSpan.Zero));
        var created = await BackupCreator.CreateAsync(
            new BackupRequest { Database = connection, OutputFolder = Path.Combine(workspace.Root, "backups") },
            clock,
            TestContext.Current.CancellationToken
        );
        Assert.True(created.IsSuccess, created.IsFailure ? created.Error.Message : null);

        // The live database moves on after the backup.
        await using (var store = EfPersistenceStore.CreateSqlite(connection))
        {
            var current = await store.Characters.GetAsync(aria.Id, TestContext.Current.CancellationToken);
            Assert.True(current.IsSuccess);
            Assert.True(
                (
                    await store.Characters.UpdateAsync(
                        current.Value.WithState(
                            current.Value.State with
                            {
                                Level = 14,
                            },
                            current.Value.ContentRevision,
                            TestData.Updated,
                            null
                        ),
                        current.Value.Version,
                        TestContext.Current.CancellationToken
                    )
                ).IsSuccess
            );
            var account = await store.Accounts.GetAsync(TestData.OtherAccountId, TestContext.Current.CancellationToken);
            Assert.True(account.IsFailure);
            Assert.True(
                (
                    await store.Accounts.CreateAsync(
                        TestData.Account(
                            usernameNormalized: "BRUNA",
                            usernameDisplay: "Bruna",
                            id: TestData.OtherAccountId
                        ),
                        TestContext.Current.CancellationToken
                    )
                ).IsSuccess
            );
            Assert.True(
                (
                    await store.Characters.CreateAsync(
                        TestData.Character(
                            id: TestData.OtherCharacterId,
                            accountId: TestData.OtherAccountId,
                            nameNormalized: "BRUNA",
                            nameDisplay: "Bruna",
                            state: TestData.State(displayName: "Bruna", level: 3)
                        ),
                        TestContext.Current.CancellationToken
                    )
                ).IsSuccess
            );
        }

        var planned = await BackupRestorer.RestoreInPlaceAsync(
            new RestoreInPlaceRequest
            {
                BackupPath = created.Value.Path,
                TargetDatabase = connection,
                Force = false,
            },
            clock,
            TestContext.Current.CancellationToken
        );
        Assert.True(planned.IsSuccess, planned.IsFailure ? planned.Error.Message : null);
        Assert.False(planned.Value.Applied);
        Assert.Contains("Aria", planned.Value.Warning, StringComparison.Ordinal);
        Assert.Contains("Bruna", planned.Value.Warning, StringComparison.Ordinal);
        Assert.Contains("lost", planned.Value.Warning, StringComparison.OrdinalIgnoreCase);

        await using (var store = EfPersistenceStore.CreateSqlite(connection))
        {
            var stillChanged = await store.Characters.GetAsync(aria.Id, TestContext.Current.CancellationToken);
            Assert.True(stillChanged.IsSuccess);
            Assert.Equal(14, stillChanged.Value.State.Level);
        }

        using (var server = ServerDatabaseLock.TryAcquire(connection, PersistenceProvider.Sqlite))
        {
            var refused = await BackupRestorer.RestoreInPlaceAsync(
                new RestoreInPlaceRequest
                {
                    BackupPath = created.Value.Path,
                    TargetDatabase = connection,
                    Force = true,
                },
                clock,
                TestContext.Current.CancellationToken
            );
            Assert.Equal(BackupErrors.RestoreFailed, refused.Error.Code);
        }

        clock.Advance(TimeSpan.FromMinutes(5));
        var applied = await BackupRestorer.RestoreInPlaceAsync(
            new RestoreInPlaceRequest
            {
                BackupPath = created.Value.Path,
                TargetDatabase = connection,
                Force = true,
            },
            clock,
            TestContext.Current.CancellationToken
        );
        Assert.True(applied.IsSuccess, applied.IsFailure ? applied.Error.Message : null);
        Assert.True(applied.Value.Applied);
        Assert.NotNull(applied.Value.SafetyCopyPath);
        Assert.True(File.Exists(applied.Value.SafetyCopyPath!));

        await using (var store = EfPersistenceStore.CreateSqlite(connection))
        {
            var restored = await store.Characters.GetAsync(aria.Id, TestContext.Current.CancellationToken);
            Assert.True(restored.IsSuccess);
            Assert.Equal(5, restored.Value.State.Level);
            var removed = await store.Characters.GetAsync(
                TestData.OtherCharacterId,
                TestContext.Current.CancellationToken
            );
            Assert.True(removed.IsFailure);
        }

        // The safety copy still holds the state that was replaced.
        await using var safety = EfPersistenceStore.CreateSqlite(Connection(applied.Value.SafetyCopyPath!));
        var replaced = await safety.Characters.GetAsync(aria.Id, TestContext.Current.CancellationToken);
        Assert.True(replaced.IsSuccess);
        Assert.Equal(14, replaced.Value.State.Level);
    }

    [Fact]
    public async Task Postgres_backup_uses_the_database_tools_and_reports_when_they_are_missing_or_reachable()
    {
        var pgDump = FindOnPath("pg_dump");
        var psql = FindOnPath("psql");
        if (pgDump is null || psql is null)
        {
            Assert.Skip(
                "The PostgreSQL client tools (pg_dump and psql) are not on PATH; SQLite covers the backup logic."
            );
            return;
        }

        await using var database = await PostgresTestDatabase.CreateAsync();
        await database.SeedAsync(TestData.Character());

        using var workspace = new Workspace();
        var created = await BackupCreator.CreateAsync(
            new BackupRequest
            {
                Database = database.ConnectionString,
                Provider = PersistenceProvider.Postgres,
                OutputFolder = Path.Combine(workspace.Root, "backups"),
            },
            cancellationToken: TestContext.Current.CancellationToken
        );
        Assert.True(created.IsSuccess, created.IsFailure ? created.Error.Message : null);
        Assert.False(created.Value.Verification.DatabaseChecked);
        Assert.Equal("postgres", created.Value.Verification.Manifest.Provider);

        var verified = await BackupVerifier.VerifyAsync(
            created.Value.Path,
            null,
            TestContext.Current.CancellationToken
        );
        Assert.True(verified.IsSuccess, verified.IsFailure ? verified.Error.Message : null);
    }

    [Fact]
    public async Task The_safety_copy_holds_what_a_crashed_server_left_only_in_the_write_ahead_log()
    {
        using var workspace = new Workspace();
        var live = Path.Combine(workspace.Root, "live.db");
        await MigrateAsync(Connection(live));
        var created = await BackupCreator.CreateAsync(
            new BackupRequest { Database = Connection(live), OutputFolder = Path.Combine(workspace.Root, "backups") },
            cancellationToken: TestContext.Current.CancellationToken
        );
        Assert.True(created.IsSuccess, created.IsFailure ? created.Error.Message : null);

        // What a killed server leaves behind: a committed account that only the log holds.
        var database = Path.Combine(workspace.Root, "server.db");
        await using (var holder = new SqliteConnection(Connection(live)))
        {
            await holder.OpenAsync(TestContext.Current.CancellationToken);
            await using var command = holder.CreateCommand();
            command.CommandText = "PRAGMA journal_mode=WAL; SELECT count(*) FROM accounts;";
            await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
            await using (var store = EfPersistenceStore.CreateSqlite(Connection(live)))
            {
                Assert.True(
                    (
                        await store.Accounts.CreateAsync(
                            TestData.Account(
                                usernameNormalized: "alice",
                                usernameDisplay: "Alice",
                                id: TestData.AccountId
                            ),
                            TestContext.Current.CancellationToken
                        )
                    ).IsSuccess
                );
            }

            Assert.True(new FileInfo(live + "-wal").Length > 0);
            File.Copy(live, database);
            File.Copy(live + "-wal", database + "-wal");
        }

        var applied = await BackupRestorer.RestoreInPlaceAsync(
            new RestoreInPlaceRequest
            {
                BackupPath = created.Value.Path,
                // Pooled, as the command line passes it.
                TargetDatabase = $"Data Source={database}",
                Force = true,
            },
            cancellationToken: TestContext.Current.CancellationToken
        );
        Assert.True(applied.IsSuccess, applied.IsFailure ? applied.Error.Message : null);

        await using var safety = EfPersistenceStore.CreateSqlite(Connection(applied.Value.SafetyCopyPath!));
        var kept = await safety.Accounts.GetAsync(TestData.AccountId, TestContext.Current.CancellationToken);
        Assert.True(kept.IsSuccess, "The account committed in the log is missing from the safety copy.");
    }

    [Fact]
    public async Task A_database_and_its_held_lock_inside_the_game_folder_stay_out_of_the_backup()
    {
        using var workspace = new Workspace();
        var game = Path.Combine(workspace.Root, "game");
        await WriteGameAsync(workspace.Root, "game");
        var database = Path.Combine(game, "single-player.db");
        var connection = $"Data Source={database}";
        await MigrateAsync(connection);
        var aria = TestData.Character(id: TestData.CharacterId, nameNormalized: "ARIA", nameDisplay: "Aria");
        await SeedAsync(connection, aria);
        var alone = BackupFiles.FingerprintGameFolder(game, databaseFile: database);

        Result<BackupResult> created;
        using (var server = ServerDatabaseLock.TryAcquire(connection, PersistenceProvider.Sqlite))
        {
            Assert.NotNull(server);
            Assert.Equal(alone, BackupFiles.FingerprintGameFolder(game, databaseFile: database));
            created = await BackupCreator.CreateAsync(
                new BackupRequest
                {
                    Database = connection,
                    GameFolder = game,
                    OutputFolder = Path.Combine(workspace.Root, "backups"),
                },
                cancellationToken: TestContext.Current.CancellationToken
            );
        }

        Assert.True(created.IsSuccess, created.IsFailure ? created.Error.Message : null);
        Assert.DoesNotContain(created.Value.Verification.Manifest.Files, file =>
            file.Path.StartsWith("game/single-player.db", StringComparison.Ordinal)
        );
        Assert.Equal(alone, created.Value.Verification.Manifest.GameFingerprint);

        var restored = await BackupRestorer.RestoreInPlaceAsync(
            new RestoreInPlaceRequest
            {
                BackupPath = created.Value.Path,
                TargetDatabase = connection,
                TargetGameFolder = game,
                Force = true,
            },
            cancellationToken: TestContext.Current.CancellationToken
        );
        Assert.True(restored.IsSuccess, restored.IsFailure ? restored.Error.Message : null);
    }

    [Fact]
    public async Task A_locked_database_named_another_way_and_older_backups_are_not_game_files()
    {
        using var workspace = new Workspace();
        var game = Path.Combine(workspace.Root, "game");
        await WriteGameAsync(workspace.Root, "game");
        var clean = BackupFiles.FingerprintGameFolder(game);
        var database = Path.Combine(game, "single-player.db");
        var connection = $"Data Source={database}";
        await MigrateAsync(connection);
        Directory.CreateDirectory(Path.Combine(game, "old"));
        await File.WriteAllTextAsync(
            Path.Combine(game, "old", "backup-1" + BackupFormat.Extension),
            "older",
            TestContext.Current.CancellationToken
        );

        using var server = ServerDatabaseLock.TryAcquire(connection, PersistenceProvider.Sqlite);
        Assert.NotNull(server);

        // No database path at all stands for one that does not match, such as a path through a link.
        Assert.Equal(clean, BackupFiles.FingerprintGameFolder(game));
    }

    [Fact]
    public async Task A_database_file_in_the_backed_up_game_folder_never_replaces_the_restored_database()
    {
        using var workspace = new Workspace();
        var game = Path.Combine(workspace.Root, "game");
        await WriteGameAsync(workspace.Root, "game");
        // A raw file of that name in the package, as older backups hold for a database in the game folder.
        var database = Path.Combine(game, "single-player.db");
        await File.WriteAllTextAsync(database, "stale", TestContext.Current.CancellationToken);
        var elsewhere = Connection(Path.Combine(workspace.Root, "server.db"));
        await MigrateAsync(elsewhere);
        var aria = TestData.Character(id: TestData.CharacterId, nameNormalized: "ARIA", nameDisplay: "Aria");
        await SeedAsync(elsewhere, aria);
        var created = await BackupCreator.CreateAsync(
            new BackupRequest
            {
                Database = elsewhere,
                GameFolder = game,
                OutputFolder = Path.Combine(workspace.Root, "backups"),
            },
            cancellationToken: TestContext.Current.CancellationToken
        );
        Assert.True(created.IsSuccess, created.IsFailure ? created.Error.Message : null);

        File.Delete(database);
        var restored = await BackupRestorer.RestoreInPlaceAsync(
            new RestoreInPlaceRequest
            {
                BackupPath = created.Value.Path,
                TargetDatabase = Connection(database),
                TargetGameFolder = game,
                Force = true,
            },
            cancellationToken: TestContext.Current.CancellationToken
        );
        Assert.True(restored.IsSuccess, restored.IsFailure ? restored.Error.Message : null);

        await using var store = EfPersistenceStore.CreateSqlite(Connection(database));
        Assert.True((await store.Characters.GetAsync(aria.Id, TestContext.Current.CancellationToken)).IsSuccess);
    }

    [Fact]
    public async Task Streaming_manifest_read_succeeds_for_plain_and_multi_chunk_encrypted_backups()
    {
        var ct = TestContext.Current.CancellationToken;
        using var workspace = new Workspace();
        var databasePath = Path.Combine(workspace.Root, "server.db");
        var connection = Connection(databasePath);
        await MigrateAsync(connection);
        await SeedAsync(connection, TestData.Character());

        // Write a 200 KiB game asset so the encrypted payload spans multiple 64 KiB encryption chunks.
        var game = Directory.CreateDirectory(Path.Combine(workspace.Root, "game")).FullName;
        var payload = new byte[200 * 1024];
        new Random(42).NextBytes(payload);
        await File.WriteAllBytesAsync(Path.Combine(game, "atlas.bin"), payload, ct);

        var plain = await BackupCreator.CreateAsync(
            new BackupRequest
            {
                Database = connection,
                GameFolder = game,
                OutputFolder = Path.Combine(workspace.Root, "plain"),
            },
            cancellationToken: ct
        );
        Assert.True(plain.IsSuccess, plain.IsFailure ? plain.Error.Message : null);

        var plainManifest = await BackupVerifier.ReadManifestAsync(plain.Value.Path, null, ct);
        Assert.True(plainManifest.IsSuccess, plainManifest.IsFailure ? plainManifest.Error.Message : null);
        Assert.Equal("sqlite", plainManifest.Value.Provider);
        Assert.Contains(plainManifest.Value.Files, file => file.Path == "game/atlas.bin");

        var encrypted = await BackupCreator.CreateAsync(
            new BackupRequest
            {
                Database = connection,
                GameFolder = game,
                OutputFolder = Path.Combine(workspace.Root, "encrypted"),
                Password = "multi-chunk-password",
            },
            cancellationToken: ct
        );
        Assert.True(encrypted.IsSuccess, encrypted.IsFailure ? encrypted.Error.Message : null);

        var encryptedManifest = await BackupVerifier.ReadManifestAsync(
            encrypted.Value.Path,
            "multi-chunk-password",
            ct
        );
        Assert.True(encryptedManifest.IsSuccess, encryptedManifest.IsFailure ? encryptedManifest.Error.Message : null);
        Assert.Equal(plainManifest.Value.GameFingerprint, encryptedManifest.Value.GameFingerprint);
        Assert.Contains(encryptedManifest.Value.Files, file => file.Path == "game/atlas.bin");

        // Truncating the encrypted stream must fail authentication rather than silently succeed.
        var truncatedPath = Path.Combine(workspace.Root, "truncated" + BackupFormat.Extension);
        var fullBytes = await File.ReadAllBytesAsync(encrypted.Value.Path, ct);
        await File.WriteAllBytesAsync(truncatedPath, fullBytes[..^24], ct);
        var truncated = await BackupVerifier.ReadManifestAsync(truncatedPath, "multi-chunk-password", ct);
        Assert.True(truncated.IsFailure);
    }

    private static readonly ContentId<ItemDefinition> SecondItem = new(
        Guid.Parse("88888888-0000-0000-0000-000000000002")
    );

    private static string Connection(string path) => $"Data Source={path};Pooling=False";

    private static string? FindOnPath(string name)
    {
        var paths = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator) ?? [];
        return paths.Select(folder => Path.Combine(folder, name)).FirstOrDefault(File.Exists);
    }

    private static async Task MigrateAsync(string connection)
    {
        await using var context = new SqliteCryBitsDbContext(connection);
        await EfPersistenceSchema.ApplyMigrationsAsync(context, TestContext.Current.CancellationToken);
    }

    private static async Task SeedAsync(string connection, params CharacterRecord[] characters)
    {
        await using var store = EfPersistenceStore.CreateSqlite(connection);
        foreach (var accountId in characters.Select(character => character.AccountId).Distinct())
        {
            var existing = await store.Accounts.GetAsync(accountId, TestContext.Current.CancellationToken);
            if (existing.IsFailure)
            {
                var name = accountId == TestData.AccountId ? "alice" : "other";
                var created = await store.Accounts.CreateAsync(
                    TestData.Account(
                        usernameNormalized: name,
                        usernameDisplay: char.ToUpperInvariant(name[0]) + name[1..],
                        id: accountId
                    ),
                    TestContext.Current.CancellationToken
                );
                Assert.True(created.IsSuccess, created.IsFailure ? created.Error.Message : null);
            }
        }

        foreach (var character in characters)
        {
            var created = await store.Characters.CreateAsync(character, TestContext.Current.CancellationToken);
            Assert.True(created.IsSuccess, created.IsFailure ? created.Error.Message : null);
        }
    }

    private static async Task WriteGameAsync(string root, string gameFolder)
    {
        var folder = Path.Combine(root, gameFolder);
        Directory.CreateDirectory(Path.Combine(folder, "maps"));
        await File.WriteAllTextAsync(
            Path.Combine(folder, "maps", "village.json"),
            "map",
            TestContext.Current.CancellationToken
        );
        await File.WriteAllTextAsync(Path.Combine(folder, "rules.json"), "{}", TestContext.Current.CancellationToken);
    }

    private sealed class Workspace : IDisposable
    {
        public Workspace()
        {
            Root = Directory.CreateTempSubdirectory("crybits-backup-tests-").FullName;
        }

        public string Root { get; }

        public void Dispose()
        {
            try
            {
                using (var connection = new SqliteConnection())
                {
                    SqliteConnection.ClearAllPools();
                }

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
