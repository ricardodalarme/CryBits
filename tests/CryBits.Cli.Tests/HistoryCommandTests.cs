using System.Diagnostics;
using System.Text.Json;
using CryBits.Cli.Services;
using CryBits.Content.Definitions;
using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Schema;
using CryBits.Persistence.Models;

namespace CryBits.Cli.Tests;

/// <summary>Runs the real <c>crybits history</c> commands for the take/give repair path.</summary>
public sealed class HistoryCommandTests
{
    private static readonly Guid Sword = Guid.Parse("0b1de99b-9414-59df-a0c0-9fbb9833456c");
    private static readonly Guid Gold = Guid.Parse("eb9883e0-b5f6-586e-b297-8ea1b7ebb2e3");
    private static readonly Guid Trace = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    [Fact]
    public async Task An_administrator_finds_the_copied_sword_removes_both_copies_and_gives_back_the_money()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("crybits-cli-history-").FullName;
        try
        {
            var database = Path.Combine(root, "server.db");
            var connection = $"Data Source={database};Pooling=False";
            await SeedAsync(connection, ct);
            var game = BuildGame(root);

            var follow = await RunAsync(
                ct,
                "history",
                "follow",
                Sword.ToString("D"),
                "--database",
                connection,
                "--json"
            );
            Assert.Equal(0, follow.ExitCode);
            using var followJson = JsonDocument.Parse(follow.Output);
            var entries = followJson.RootElement.GetProperty("entries");
            Assert.Equal(1, entries.GetArrayLength());
            Assert.Equal("shop", entries[0].GetProperty("reason").GetString());
            Assert.Equal("Created", entries[0].GetProperty("kind").GetString());
            var traceId = entries[0].GetProperty("traceId").GetString()!;
            Assert.Equal(
                "Aria",
                followJson.RootElement.GetProperty("names").GetProperty(CharacterId.ToString("D")).GetString()
            );

            var followText = await RunAsync(ct, "history", "follow", traceId, "--database", connection);
            Assert.Equal(0, followText.ExitCode);
            Assert.Contains("Aria", followText.Output, StringComparison.Ordinal);
            Assert.DoesNotContain(CharacterId.ToString("D"), followText.Output, StringComparison.Ordinal);

            var byTrace = await RunAsync(ct, "history", "follow", traceId, "--database", connection, "--json");
            Assert.Equal(0, byTrace.ExitCode);
            using var traceJson = JsonDocument.Parse(byTrace.Output);
            Assert.Equal("trace", traceJson.RootElement.GetProperty("matchedBy").GetString());

            var take = await RunAsync(
                ct,
                "history",
                "take",
                "Aria",
                Sword.ToString("D"),
                "2",
                "--database",
                connection,
                "--requester",
                "admin",
                "--json"
            );
            Assert.Equal(0, take.ExitCode);

            var give = await RunAsync(
                ct,
                "history",
                "give",
                "Aria",
                Gold.ToString("D"),
                "100",
                "--database",
                connection,
                "--money",
                "--game",
                game,
                "--requester",
                "admin",
                "--json"
            );
            Assert.Equal(0, give.ExitCode);

            var report = await RunAsync(ct, "history", "report", "--database", connection, "--json");
            Assert.Equal(0, report.ExitCode);
            using var reportJson = JsonDocument.Parse(report.Output);
            Assert.Equal(1, reportJson.RootElement.GetProperty("richest").GetArrayLength());

            await using var store = EfPersistenceStore.CreateSqlite(connection);
            var character = await store.Characters.GetAsync(CharacterId, ct);
            Assert.True(character.IsSuccess);
            var inventory = character.Value.State.Inventory;
            var swords = 0;
            var gold = 0;
            foreach (var slot in inventory)
            {
                if (!slot.IsEmpty && slot.Item.Value == Sword)
                {
                    swords += slot.Amount;
                }

                if (!slot.IsEmpty && slot.Item.Value == Gold)
                {
                    gold += slot.Amount;
                }
            }

            Assert.Equal(0, swords);
            Assert.Equal(200, gold);
            var audits = await store.AdminAudit.ListRecentAsync(10, ct);
            Assert.True(audits.IsSuccess);
            Assert.Contains(audits.Value, audit => audit.Command == "history take" && audit.Requester == "admin");
            Assert.Contains(audits.Value, audit => audit.Command == "history give" && audit.Requester == "admin");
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

    [Fact]
    public async Task Give_refuses_unknown_items_and_impossible_amounts_and_changes_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("crybits-cli-history-").FullName;
        try
        {
            var connection = $"Data Source={Path.Combine(root, "server.db")};Pooling=False";
            await SeedAsync(connection, ct);
            var game = BuildGame(root);
            var unknown = Guid.Parse("88888888-0000-0000-0000-000000000009").ToString("D");

            async Task RefusedAsync(string expected, params string[] arguments)
            {
                var run = await RunAsync(ct, ["history", "give", "Aria", .. arguments, "--database", connection]);
                Assert.NotEqual(0, run.ExitCode);
                Assert.Contains(expected, run.Output, StringComparison.OrdinalIgnoreCase);
            }

            await RefusedAsync("no item", unknown, "1", "--game", game);
            await RefusedAsync("--game", Gold.ToString("D"), "1");
            await RefusedAsync("does not exist", Gold.ToString("D"), "1", "--game", Path.Combine(root, "missing"));
            await RefusedAsync("positive amount", Gold.ToString("D"), "0", "--game", game);
            await RefusedAsync("positive amount", Gold.ToString("D"), "-5", "--game", game);
            await RefusedAsync("no inventory room", Gold.ToString("D"), "2147483647", "--game", game);
            await RefusedAsync("99999999999", Gold.ToString("D"), "99999999999", "--game", game);
            await RefusedAsync("no inventory room", Sword.ToString("D"), "1000", "--game", game);

            await using var store = EfPersistenceStore.CreateSqlite(connection);
            var character = (await store.Characters.GetAsync(CharacterId, ct)).Value;
            Assert.Equal([2, 100], character.State.Inventory.Select(slot => slot.Amount));
            Assert.Equal(2, (await store.History.ListAllAsync(null, null, ct)).Value.Length);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    private static string BuildGame(string root)
    {
        var folder = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(folder, "samples", "StarterGame")))
        {
            folder = Path.GetDirectoryName(folder)
                ?? throw new InvalidOperationException("The sample game is missing.");
        }

        var sample = Path.Combine(folder, "samples", "StarterGame");
        var output = Path.Combine(root, "game");
        var outcome = new ContentBuildService().Build(
            sample,
            ContentBuildService.DefaultAssetRoot(sample),
            output,
            default
        );
        Assert.True(outcome.Success);
        return output;
    }

    private static readonly Guid AccountId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid CharacterId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static async Task SeedAsync(string connection, CancellationToken ct)
    {
        await using (var context = new SqliteCryBitsDbContext(connection))
        {
            await EfPersistenceSchema.ApplyMigrationsAsync(context, ct);
        }

        var now = new DateTimeOffset(2026, 12, 23, 5, 0, 0, TimeSpan.Zero);
        var classId = new ContentId<ClassDefinition>(Guid.Parse("77777777-7777-7777-7777-777777777777"));
        var revision = new ContentRevision(Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"));
        var state = new CharacterState(
            new ZoneId(Guid.Parse("99999999-9999-9999-9999-999999999999")),
            new MapId(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa")),
            new WorldPosition(1 * WorldUnits.PerTile, 2 * WorldUnits.PerTile),
            Direction.Down,
            classId,
            "Aria",
            7,
            [
                new InventorySlotState(0, new ContentId<ItemDefinition>(Sword), 2),
                new InventorySlotState(1, new ContentId<ItemDefinition>(Gold), 100),
            ],
            [],
            42,
            now
        );
        var account = new AccountRecord(AccountId, "ALICE", "Alice", "hash", "argon2id", 1, 1, 0, now, now);
        var character = new CharacterRecord(
            CharacterId,
            AccountId,
            "ARIA",
            "Aria",
            classId,
            state,
            revision,
            0,
            now,
            now,
            null
        );

        await using var store = EfPersistenceStore.CreateSqlite(connection);
        Assert.True((await store.Accounts.CreateAsync(account, ct)).IsSuccess);
        Assert.True((await store.Characters.CreateAsync(character, ct)).IsSuccess);
        var shopRows = new ItemHistoryRecord[]
        {
            new(
                Guid.CreateVersion7(),
                Trace,
                now,
                10,
                ItemHistoryKind.Destroyed,
                ItemHistoryReasons.Shop,
                true,
                CharacterId,
                null,
                Gold,
                100,
                200,
                100,
                0,
                null
            ),
            new(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                now,
                10,
                ItemHistoryKind.Created,
                ItemHistoryReasons.Shop,
                false,
                CharacterId,
                null,
                Sword,
                1,
                0,
                1,
                0,
                null
            ),
        };
        Assert.True((await store.History.AppendBatchAsync([.. shopRows], ct)).IsSuccess);
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(CancellationToken ct, params string[] arguments)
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
