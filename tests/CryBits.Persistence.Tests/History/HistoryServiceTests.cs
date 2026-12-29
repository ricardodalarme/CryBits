using CryBits.Content.Definitions;
using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.History;
using CryBits.Persistence.EntityFrameworkCore.Schema;
using CryBits.Persistence.Models;
#pragma warning disable xUnit1051 // These tests use explicit repository scopes and bounded waits, not the test token.

using CryBits.Persistence.Tests.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;

namespace CryBits.Persistence.Tests.History;

/// <summary>
/// Covers the item and money history service: following, day and daily reports with alerts, the
/// administrator give/take/undo repairs with audit rows, and the retention prune.
/// </summary>
public sealed class HistoryServiceTests
{
    private static readonly Guid Sword = Guid.Parse("88888888-0000-0000-0000-000000000001");
    private static readonly Guid Gold = Guid.Parse("88888888-0000-0000-0000-000000000002");
    private static readonly Guid Trace = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset Day = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Following_a_trace_an_entry_or_an_item_returns_the_trail()
    {
        using var workspace = new Workspace();
        var connection = workspace.Connection;
        await MigrateAsync(connection);
        var aria = TestData.Character(id: TestData.CharacterId, nameNormalized: "ARIA", nameDisplay: "Aria");
        var bruna = TestData.Character(
            id: TestData.OtherCharacterId,
            accountId: TestData.OtherAccountId,
            nameNormalized: "BRUNA",
            nameDisplay: "Bruna"
        );
        await SeedAsync(connection, aria, bruna);

        var created = Row(
            Trace,
            10,
            ItemHistoryKind.Created,
            ItemHistoryReasons.Shop,
            false,
            aria.Id,
            null,
            Sword,
            1,
            0,
            1
        );
        var outRow = Row(
            Trace,
            11,
            ItemHistoryKind.Moved,
            ItemHistoryReasons.Trade,
            false,
            aria.Id,
            bruna.Id,
            Sword,
            1,
            1,
            0,
            reference: 42
        );
        var inRow = Row(
            Trace,
            11,
            ItemHistoryKind.Moved,
            ItemHistoryReasons.Trade,
            false,
            bruna.Id,
            aria.Id,
            Sword,
            1,
            0,
            1,
            reference: 42
        );
        await AppendAsync(connection, created, outRow, inRow);

        var service = new HistoryService();
        var byTrace = await service.FollowAsync(connection, PersistenceProvider.Sqlite, Trace.ToString("D"));
        Assert.True(byTrace.IsSuccess, byTrace.IsFailure ? byTrace.Error.Message : null);
        Assert.Equal("trace", byTrace.Value.MatchedBy);
        Assert.Equal(3, byTrace.Value.Entries.Length);
        Assert.Equal("Aria", byTrace.Value.Names[aria.Id]);
        Assert.Equal("Bruna", byTrace.Value.Names[bruna.Id]);

        var byEntry = await service.FollowAsync(connection, PersistenceProvider.Sqlite, outRow.Id.ToString("D"));
        Assert.True(byEntry.IsSuccess);
        Assert.Equal("entry", byEntry.Value.MatchedBy);
        Assert.Equal(3, byEntry.Value.Entries.Length);

        var byItem = await service.FollowAsync(connection, PersistenceProvider.Sqlite, Sword.ToString("D"));
        Assert.True(byItem.IsSuccess);
        Assert.Equal("item", byItem.Value.MatchedBy);
        Assert.Equal(3, byItem.Value.Entries.Length);

        var missing = await service.FollowAsync(connection, PersistenceProvider.Sqlite, Guid.NewGuid().ToString("D"));
        Assert.True(missing.IsFailure);
        Assert.Equal(HistoryErrors.NotFound, missing.Error.Code);
    }

    [Fact]
    public async Task A_day_report_and_the_daily_report_show_money_reasons_richest_and_alerts()
    {
        using var workspace = new Workspace();
        var connection = workspace.Connection;
        await MigrateAsync(connection);
        var aria = TestData.Character(id: TestData.CharacterId, nameNormalized: "ARIA", nameDisplay: "Aria");
        var bruna = TestData.Character(
            id: TestData.OtherCharacterId,
            accountId: TestData.AccountId,
            nameNormalized: "BRUNA",
            nameDisplay: "Bruna"
        );
        await SeedAsync(connection, aria, bruna);

        var rows = new List<ItemHistoryRecord>
        {
            Row(
                Guid.CreateVersion7(),
                1,
                ItemHistoryKind.Created,
                ItemHistoryReasons.Shop,
                true,
                aria.Id,
                null,
                Gold,
                2000,
                0,
                2000
            ),
            Row(
                Guid.CreateVersion7(),
                2,
                ItemHistoryKind.Destroyed,
                ItemHistoryReasons.Shop,
                true,
                aria.Id,
                null,
                Gold,
                1500,
                2000,
                500
            ),
            Row(
                Guid.CreateVersion7(),
                3,
                ItemHistoryKind.Moved,
                ItemHistoryReasons.Trade,
                true,
                aria.Id,
                bruna.Id,
                Gold,
                300,
                500,
                200,
                reference: 7
            ),
            Row(
                Guid.CreateVersion7(),
                3,
                ItemHistoryKind.Moved,
                ItemHistoryReasons.Trade,
                true,
                bruna.Id,
                aria.Id,
                Gold,
                300,
                0,
                300,
                reference: 7
            ),
            Row(
                Guid.CreateVersion7(),
                4,
                ItemHistoryKind.Created,
                ItemHistoryReasons.Quest,
                false,
                aria.Id,
                null,
                Sword,
                2,
                0,
                2
            ),
        };
        // Two rows claiming the same unique trace at creation look like a duplicated item.
        var duplicate = Guid.CreateVersion7();
        rows.Add(
            Row(duplicate, 5, ItemHistoryKind.Created, ItemHistoryReasons.Kill, false, aria.Id, null, Sword, 1, 2, 3)
        );
        rows.Add(
            Row(duplicate, 6, ItemHistoryKind.Created, ItemHistoryReasons.Kill, false, bruna.Id, null, Sword, 1, 0, 1)
        );
        await AppendAsync(connection, [.. rows]);

        var service = new HistoryService(new FakeTimeProvider(Day));
        var day = DateOnly.FromDateTime(Day.UtcDateTime);
        var report = await service.DailyReportAsync(
            connection,
            PersistenceProvider.Sqlite,
            day,
            new HistoryAlertThresholds
            {
                SuddenJumpAmount = 1000,
                DailyMoneyVolume = 1000,
                OneWayTransferMinimum = 100,
            }
        );
        Assert.True(report.IsSuccess, report.IsFailure ? report.Error.Message : null);
        var money = report.Value.MoneyByReason.Single(entry => entry.Reason == ItemHistoryReasons.Shop);
        Assert.Equal(2000, money.Made);
        Assert.Equal(1500, money.Spent);
        Assert.Equal(200, report.Value.Richest.Single(entry => entry.CharacterId == aria.Id).Money);
        Assert.Equal(300, report.Value.Richest.Single(entry => entry.CharacterId == bruna.Id).Money);
        Assert.Contains(report.Value.Alerts, alert => alert.Code == "money.large_change");
        Assert.Contains(report.Value.Alerts, alert => alert.Code == "money.daily_volume");
        Assert.Contains(report.Value.Alerts, alert => alert.Code == "money.one_way_same_account");
        Assert.Contains(report.Value.Alerts, alert => alert.Code == "item.duplicate_trace");

        var ariaDay = await service.CharacterDayAsync(connection, PersistenceProvider.Sqlite, "Aria", day);
        Assert.True(ariaDay.IsSuccess, ariaDay.IsFailure ? ariaDay.Error.Message : null);
        Assert.Equal("Aria", ariaDay.Value.Name);
        Assert.Equal("Aria", ariaDay.Value.Names[aria.Id]);
        Assert.Equal(2000, ariaDay.Value.MoneyGained);
        Assert.Equal(1800, ariaDay.Value.MoneyLost);
        Assert.Equal(3, ariaDay.Value.ItemsGained);
    }

    [Fact]
    public async Task Give_take_and_undo_trade_preview_apply_and_are_audited()
    {
        using var workspace = new Workspace();
        var connection = workspace.Connection;
        await MigrateAsync(connection);
        var aria = TestData.Character(
            id: TestData.CharacterId,
            nameNormalized: "ARIA",
            nameDisplay: "Aria",
            state: TestData.State(
                displayName: "Aria",
                inventory: [new InventorySlotState(0, new ContentId<ItemDefinition>(Gold), 10)]
            )
        );
        var bruna = TestData.Character(
            id: TestData.OtherCharacterId,
            accountId: TestData.OtherAccountId,
            nameNormalized: "BRUNA",
            nameDisplay: "Bruna",
            state: TestData.State(
                displayName: "Bruna",
                inventory:
                [
                    new InventorySlotState(0, new ContentId<ItemDefinition>(Sword), 1),
                    new InventorySlotState(1, new ContentId<ItemDefinition>(Gold), 10),
                ]
            )
        );
        await SeedAsync(connection, aria, bruna);

        // Trade 55: Aria gave the sword to Bruna and Bruna paid 10 gold to Aria; these are the post-trade state.
        var tradeRows = new[]
        {
            Row(
                Trace,
                20,
                ItemHistoryKind.Moved,
                ItemHistoryReasons.Trade,
                false,
                aria.Id,
                bruna.Id,
                Sword,
                1,
                1,
                0,
                reference: 55
            ),
            Row(
                Trace,
                20,
                ItemHistoryKind.Moved,
                ItemHistoryReasons.Trade,
                false,
                bruna.Id,
                aria.Id,
                Sword,
                1,
                0,
                1,
                reference: 55
            ),
            Row(
                Guid.CreateVersion7(),
                20,
                ItemHistoryKind.Moved,
                ItemHistoryReasons.Trade,
                true,
                bruna.Id,
                aria.Id,
                Gold,
                10,
                20,
                10,
                reference: 55
            ),
            Row(
                Guid.CreateVersion7(),
                20,
                ItemHistoryKind.Moved,
                ItemHistoryReasons.Trade,
                true,
                aria.Id,
                bruna.Id,
                Gold,
                10,
                0,
                10,
                reference: 55
            ),
        };
        await AppendAsync(connection, tradeRows);

        var service = new HistoryService(new FakeTimeProvider(Day));
        var preview = await service.UndoTradeAsync(
            connection,
            PersistenceProvider.Sqlite,
            55,
            apply: false,
            requester: "reviewer"
        );
        Assert.True(preview.IsSuccess, preview.IsFailure ? preview.Error.Message : null);
        Assert.False(preview.Value.Applied);
        Assert.Equal(2, preview.Value.Moves.Length);
        Assert.Contains("Preview", preview.Value.Warning, StringComparison.Ordinal);
        Assert.Empty(preview.Value.Written);

        await using (var store = EfPersistenceStore.CreateSqlite(connection))
        {
            var stillAria = (await store.Characters.GetAsync(aria.Id)).Value;
            Assert.Equal(0, Total(stillAria.State, Sword));
        }

        var applied = await service.UndoTradeAsync(
            connection,
            PersistenceProvider.Sqlite,
            55,
            apply: true,
            requester: "reviewer"
        );
        Assert.True(applied.IsSuccess, applied.IsFailure ? applied.Error.Message : null);
        Assert.True(applied.Value.Applied);
        Assert.NotEmpty(applied.Value.Written);
        Assert.All(applied.Value.Written, row => Assert.Equal(ItemHistoryReasons.Repair, row.Reason));

        await using (var store = EfPersistenceStore.CreateSqlite(connection))
        {
            var afterAria = (await store.Characters.GetAsync(aria.Id)).Value;
            var afterBruna = (await store.Characters.GetAsync(bruna.Id)).Value;
            Assert.Equal(1, Total(afterAria.State, Sword));
            Assert.Equal(0, Total(afterAria.State, Gold));
            Assert.Equal(0, Total(afterBruna.State, Sword));
            Assert.Equal(20, Total(afterBruna.State, Gold));
            var audits = await store.AdminAudit.ListRecentAsync(10);
            Assert.True(audits.IsSuccess);
            Assert.Contains(audits.Value, audit =>
                audit.Command == "history undo-trade" && audit.Requester == "reviewer"
            );
        }

        var again = await service.UndoTradeAsync(
            connection,
            PersistenceProvider.Sqlite,
            55,
            apply: true,
            requester: "reviewer"
        );
        Assert.True(again.IsFailure);
        Assert.Equal(HistoryErrors.Conflict, again.Error.Code);

        var give = await service.GiveAsync(
            connection,
            PersistenceProvider.Sqlite,
            "Aria",
            Sword,
            2,
            isMoney: false,
            "reviewer",
            maxStack: 10
        );
        Assert.True(give.IsSuccess, give.IsFailure ? give.Error.Message : null);
        Assert.Equal(1, give.Value.Before);
        Assert.Equal(3, give.Value.After);
        Assert.Equal(ItemHistoryKind.Created, give.Value.Written.Kind);
        Assert.Equal(ItemHistoryReasons.Admin, give.Value.Written.Reason);

        var take = await service.TakeAsync(
            connection,
            PersistenceProvider.Sqlite,
            "Aria",
            Sword,
            1,
            isMoney: false,
            "reviewer"
        );
        Assert.True(take.IsSuccess, take.IsFailure ? take.Error.Message : null);
        Assert.Equal(3, take.Value.Before);
        Assert.Equal(2, take.Value.After);

        // A gift fills the stacks it may, spills into free slots and is refused whole when it cannot fit.
        var spilled = await service.GiveAsync(
            connection,
            PersistenceProvider.Sqlite,
            "Aria",
            Sword,
            5,
            isMoney: false,
            "reviewer",
            maxStack: 3
        );
        Assert.True(spilled.IsSuccess, spilled.IsFailure ? spilled.Error.Message : null);
        await using (var stacks = EfPersistenceStore.CreateSqlite(connection))
        {
            var held = (await stacks.Characters.GetAsync(aria.Id))
                .Value.State.Inventory.Where(slot => slot.Item.Value == Sword)
                .Select(slot => slot.Amount)
                .ToArray();
            Assert.Equal(7, held.Sum());
            Assert.All(held, amount => Assert.InRange(amount, 1, 3));
        }

        var tooBig = await service.GiveAsync(
            connection,
            PersistenceProvider.Sqlite,
            "Aria",
            Sword,
            int.MaxValue,
            isMoney: false,
            "reviewer",
            maxStack: 3
        );
        Assert.Equal(HistoryErrors.InventoryFull, tooBig.Error.Code);
        Assert.True(
            (
                await service.TakeAsync(
                    connection,
                    PersistenceProvider.Sqlite,
                    "Aria",
                    Sword,
                    5,
                    isMoney: false,
                    "reviewer"
                )
            ).IsSuccess
        );

        var tooMuch = await service.TakeAsync(
            connection,
            PersistenceProvider.Sqlite,
            "Aria",
            Sword,
            99,
            isMoney: false,
            "reviewer"
        );
        Assert.True(tooMuch.IsFailure);
        Assert.Equal(HistoryErrors.InsufficientItems, tooMuch.Error.Code);

        await using (var store = EfPersistenceStore.CreateSqlite(connection))
        {
            var final = (await store.Characters.GetAsync(aria.Id)).Value;
            Assert.Equal(2, Total(final.State, Sword));
            var audits = await store.AdminAudit.ListRecentAsync(20);
            Assert.Contains(audits.Value, audit => audit.Command == "history give");
            Assert.Contains(audits.Value, audit => audit.Command == "history take");
        }
    }

    [Fact]
    public async Task Repairs_are_refused_while_a_server_holds_the_database()
    {
        using var workspace = new Workspace();
        var connection = workspace.Connection;
        await MigrateAsync(connection);
        var aria = TestData.Character(id: TestData.CharacterId, nameNormalized: "ARIA", nameDisplay: "Aria");
        await SeedAsync(connection, aria);
        var service = new HistoryService();

        using (var server = ServerDatabaseLock.TryAcquire(connection, PersistenceProvider.Sqlite))
        {
            Assert.NotNull(server);
            var refused = await service.GiveAsync(
                connection,
                PersistenceProvider.Sqlite,
                "Aria",
                Sword,
                1,
                isMoney: false,
                "reviewer",
                maxStack: 10
            );
            Assert.Equal(HistoryErrors.Conflict, refused.Error.Code);
        }

        var given = await service.GiveAsync(
            connection,
            PersistenceProvider.Sqlite,
            "Aria",
            Sword,
            1,
            isMoney: false,
            "reviewer",
            maxStack: 10
        );
        Assert.True(given.IsSuccess, given.IsFailure ? given.Error.Message : null);
    }

    [Fact]
    public async Task Rows_are_listed_in_time_order_across_a_restart_that_resets_the_tick()
    {
        using var workspace = new Workspace();
        var connection = workspace.Connection;
        await MigrateAsync(connection);
        var aria = TestData.Character(id: TestData.CharacterId, nameNormalized: "ARIA", nameDisplay: "Aria");
        await SeedAsync(connection, aria);
        var before = Row(
            Guid.CreateVersion7(),
            900,
            ItemHistoryKind.Created,
            ItemHistoryReasons.Shop,
            false,
            aria.Id,
            null,
            Sword,
            1,
            0,
            1,
            occurredAt: Day
        );
        var after = Row(
            Guid.CreateVersion7(),
            5,
            ItemHistoryKind.Destroyed,
            ItemHistoryReasons.Shop,
            false,
            aria.Id,
            null,
            Sword,
            1,
            1,
            0,
            occurredAt: Day.AddMinutes(1)
        );
        await AppendAsync(connection, after, before);

        await using var store = EfPersistenceStore.CreateSqlite(connection);
        var rows = await store.History.ListAllAsync();

        Assert.Equal([before.Id, after.Id], rows.Value.Select(row => row.Id));
    }

    [Fact]
    public async Task Prune_removes_only_the_selected_kind_before_the_cutoff()
    {
        using var workspace = new Workspace();
        var connection = workspace.Connection;
        await MigrateAsync(connection);
        var aria = TestData.Character(id: TestData.CharacterId, nameNormalized: "ARIA", nameDisplay: "Aria");
        await SeedAsync(connection, aria);

        var oldCreated = Row(
            Guid.CreateVersion7(),
            1,
            ItemHistoryKind.Created,
            ItemHistoryReasons.Shop,
            false,
            aria.Id,
            null,
            Sword,
            1,
            0,
            1,
            occurredAt: Day.AddDays(-10)
        );
        var oldMoved = Row(
            Guid.CreateVersion7(),
            2,
            ItemHistoryKind.Moved,
            ItemHistoryReasons.Trade,
            false,
            aria.Id,
            null,
            Sword,
            1,
            1,
            0,
            occurredAt: Day.AddDays(-10)
        );
        var newCreated = Row(
            Guid.CreateVersion7(),
            3,
            ItemHistoryKind.Created,
            ItemHistoryReasons.Shop,
            false,
            aria.Id,
            null,
            Sword,
            1,
            0,
            1,
            occurredAt: Day
        );
        await AppendAsync(connection, oldCreated, oldMoved, newCreated);

        var service = new HistoryService();
        var pruned = await service.PruneAsync(
            connection,
            PersistenceProvider.Sqlite,
            Day.AddDays(-1),
            ItemHistoryKind.Created
        );
        Assert.True(pruned.IsSuccess);
        Assert.Equal(1, pruned.Value);

        await using var store = EfPersistenceStore.CreateSqlite(connection);
        var remaining = await store.History.ListAllAsync();
        Assert.True(remaining.IsSuccess);
        Assert.Equal(2, remaining.Value.Length);
        Assert.DoesNotContain(remaining.Value, row => row.Id == oldCreated.Id);
        Assert.Contains(remaining.Value, row => row.Id == oldMoved.Id);
        Assert.Contains(remaining.Value, row => row.Id == newCreated.Id);
    }

    private static ItemHistoryRecord Row(
        Guid traceId,
        long tick,
        ItemHistoryKind kind,
        string reason,
        bool isMoney,
        Guid characterId,
        Guid? otherCharacterId,
        Guid itemId,
        int amount,
        int before,
        int after,
        long reference = 0,
        DateTimeOffset? occurredAt = null
    ) =>
        new(
            Guid.CreateVersion7(),
            traceId == Guid.Empty ? Guid.CreateVersion7() : traceId,
            occurredAt ?? Day,
            tick,
            kind,
            reason,
            isMoney,
            characterId,
            otherCharacterId,
            itemId,
            amount,
            before,
            after,
            reference,
            null
        );

    private static int Total(CharacterState state, Guid itemId)
    {
        var total = 0;
        foreach (var slot in state.Inventory)
        {
            if (!slot.IsEmpty && slot.Item.Value == itemId)
            {
                total += slot.Amount;
            }
        }

        return total;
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
                var created = await store.Accounts.CreateAsync(
                    TestData.Account(usernameNormalized: $"user-{accountId:N}", usernameDisplay: "User", id: accountId),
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

    private static async Task AppendAsync(string connection, params ItemHistoryRecord[] rows)
    {
        await using var store = EfPersistenceStore.CreateSqlite(connection);
        var result = await store.History.AppendBatchAsync([.. rows], TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
    }

    private sealed class Workspace : IDisposable
    {
        public Workspace()
        {
            Root = Directory.CreateTempSubdirectory("crybits-history-").FullName;
            Connection = $"Data Source={Path.Combine(Root, "server.db")};Pooling=False";
        }

        public string Root { get; }

        public string Connection { get; }

        public void Dispose()
        {
            try
            {
                SqliteConnection.ClearAllPools();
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
