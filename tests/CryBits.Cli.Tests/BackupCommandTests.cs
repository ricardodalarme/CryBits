using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Schema;
using CryBits.Persistence.Models;

namespace CryBits.Cli.Tests;

/// <summary>Runs the real <c>crybits backup</c> and <c>crybits restore</c> commands over a SQLite server folder.</summary>
public sealed class BackupCommandTests
{
    [Fact]
    public async Task Backup_and_restore_commands_round_trip_a_server_and_compare_one_character()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("crybits-cli-backup-").FullName;
        try
        {
            var database = Path.Combine(root, "server.db");
            var connection = $"Data Source={database};Pooling=False";
            await SeedAsync(connection, ct);
            var game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
            await File.WriteAllTextAsync(Path.Combine(game, "rules.json"), "{}", ct);
            var backups = Path.Combine(root, "backups");

            var backup = await RunAsync(
                ct,
                "backup",
                "--game", game,
                "--database", connection,
                "--to", backups,
                "--password", "backup-pass-1",
                "--json");
            Assert.True(backup.ExitCode == 0, backup.Output);
            using var backupJson = JsonDocument.Parse(backup.Output);
            Assert.True(backupJson.RootElement.GetProperty("success").GetBoolean());
            Assert.True(backupJson.RootElement.GetProperty("encrypted").GetBoolean());
            var backupPath = backupJson.RootElement.GetProperty("path").GetString()!;
            Assert.True(File.Exists(backupPath));

            // Delete the originals, then restore into a new test-server folder.
            File.Delete(database);
            Directory.Delete(game, recursive: true);
            var restoredFolder = Path.Combine(root, "test-server");
            var restore = await RunAsync(
                ct,
                "restore", backupPath,
                "--to", restoredFolder,
                "--password", "backup-pass-1",
                "--json");
            Assert.Equal(0, restore.ExitCode);
            using var restoreJson = JsonDocument.Parse(restore.Output);
            Assert.Equal(1, restoreJson.RootElement.GetProperty("characters").GetInt32());
            var restoredDatabase = Path.Combine(restoredFolder, "database", "crybits.db");
            Assert.True(File.Exists(restoredDatabase));
            Assert.Equal("{}", File.ReadAllText(Path.Combine(restoredFolder, "game", "rules.json")));
            await using (var store = EfPersistenceStore.CreateSqlite($"Data Source={restoredDatabase};Pooling=False"))
            {
                var loaded = await store.Characters.GetAsync(CharacterId, ct);
                Assert.True(loaded.IsSuccess);
                Assert.Equal(7, loaded.Value.State.Level);
            }

            // Change the character, then compare without --force: nothing is written and exit code is 2.
            await using (var store = EfPersistenceStore.CreateSqlite($"Data Source={restoredDatabase};Pooling=False"))
            {
                var loaded = await store.Characters.GetAsync(CharacterId, ct);
                Assert.True(loaded.IsSuccess);
                var updated = await store.Characters.UpdateAsync(
                    loaded.Value.WithState(
                        loaded.Value.State with { Level = 99 },
                        loaded.Value.ContentRevision,
                        DateTimeOffset.UnixEpoch.AddDays(2),
                        null),
                    loaded.Value.Version,
                    ct);
                Assert.True(updated.IsSuccess);
            }

            var compare = await RunAsync(
                ct,
                "restore", backupPath,
                "--character", "Aria",
                "--database", $"Data Source={restoredDatabase};Pooling=False",
                "--password", "backup-pass-1",
                "--json");
            Assert.Equal(2, compare.ExitCode);
            using var compareJson = JsonDocument.Parse(compare.Output);
            Assert.False(compareJson.RootElement.GetProperty("applied").GetBoolean());
            Assert.Contains(
                "level 99 -> 7",
                compareJson.RootElement.GetProperty("changes")[0].GetString(),
                StringComparison.Ordinal);

            var apply = await RunAsync(
                ct,
                "restore", backupPath,
                "--character", "Aria",
                "--database", $"Data Source={restoredDatabase};Pooling=False",
                "--password", "backup-pass-1",
                "--force",
                "--json");
            Assert.Equal(0, apply.ExitCode);
            using var applyJson = JsonDocument.Parse(apply.Output);
            Assert.True(applyJson.RootElement.GetProperty("applied").GetBoolean());
            await using (var store = EfPersistenceStore.CreateSqlite($"Data Source={restoredDatabase};Pooling=False"))
            {
                var reloaded = await store.Characters.GetAsync(CharacterId, ct);
                Assert.True(reloaded.IsSuccess);
                Assert.Equal(7, reloaded.Value.State.Level);
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A temporary folder still locked is left to the system.
            }
        }
    }

    private static readonly Guid AccountId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid CharacterId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static async Task SeedAsync(string connection, CancellationToken ct)
    {
        await using (var context = new SqliteCryBitsDbContext(connection))
        {
            await EfPersistenceSchema.ApplyMigrationsAsync(context, ct);
        }

        var now = DateTimeOffset.UnixEpoch.AddDays(1);
        var classId = new ContentId<ClassDefinition>(Guid.Parse("77777777-7777-7777-7777-777777777777"));
        var revision = new ContentRevision(Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"));
        var state = new CharacterState(
            CharacterState.CurrentSchemaVersion,
            new ZoneId(Guid.Parse("99999999-9999-9999-9999-999999999999")),
            new MapId(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa")),
            new TilePosition(1, 2),
            new WorldPosition(1 * WorldUnits.PerTile, 2 * WorldUnits.PerTile),
            Direction.Down,
            classId,
            "Aria",
            7,
            100,
            0,
            StatBlock.Zero,
            new Vitals(10, 10, 10, 10),
            [new InventorySlotState(0, new ContentId<ItemDefinition>(Guid.Parse("88888888-8888-8888-8888-888888888888")), 3)],
            ImmutableArray<EquipmentSlotState>.Empty,
            ImmutableArray<HotbarSlotState>.Empty,
            ImmutableArray<QuestSlotState>.Empty,
            null,
            42,
            now);
        var account = new AccountRecord(
            AccountId,
            "ALICE",
            "Alice",
            "hash",
            "argon2id",
            1,
            1,
            0,
            now,
            now);
        var character = new CharacterRecord(
            CharacterId,
            AccountId,
            "ARIA",
            "Aria",
            classId,
            state,
            state.SchemaVersion,
            revision,
            0,
            now,
            now,
            null);

        await using var store = EfPersistenceStore.CreateSqlite(connection);
        Assert.True((await store.Accounts.CreateAsync(account, ct)).IsSuccess);
        Assert.True((await store.Characters.CreateAsync(character, ct)).IsSuccess);
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(
        CancellationToken ct,
        params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "crybits.dll"));
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("The CLI did not start.");
        var output = await process.StandardOutput.ReadToEndAsync(ct);
        var error = await process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        return (process.ExitCode, (output + error).Trim());
    }
}
