using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.History;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.Records;
using CryBits.Server.Options;
using CryBits.Server.Saving;
using CryBits.Server.Setup;
using Microsoft.Extensions.Time.Testing;

namespace CryBits.Server.Tests.Saving;

/// <summary>
/// Covers the off-tick history writer: queueing from the tick, trace linking across a move, joining small
/// changes, and flushing queued facts on shutdown.
/// </summary>
public sealed class ItemHistoryWriterTests
{
    private static readonly Guid Item = Guid.Parse("88888888-0000-0000-0000-000000000001");
    private static readonly Guid Money = Guid.Parse("88888888-0000-0000-0000-000000000002");
    private static readonly EntityKey CharacterA = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));
    private static readonly EntityKey CharacterB = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));

    [Fact]
    public async Task Facts_are_written_off_tick_with_a_shared_trace_and_joined_small_changes()
    {
        using var workspace = new Workspace();
        await MigrateAsync(workspace.Options);

        var journal = new ServerItemHistoryJournal();
        var writer = new ItemHistoryWriter(
            journal,
            EfPersistenceStoreFactory.FromOptions(workspace.Options),
            new FakeTimeProvider(new DateTimeOffset(2026, 12, 23, 5, 0, 0, TimeSpan.Zero)),
            coalesceTicks: 5
        );

        Assert.True(
            journal.TryRecord(
                Fact(ItemChangeKind.Created, ItemHistoryReasons.Shop, false, CharacterA, default, Item, 1, 0, 1, 10)
            )
        );
        Assert.True(
            journal.TryRecord(
                Fact(
                    ItemChangeKind.Moved,
                    ItemHistoryReasons.Trade,
                    false,
                    CharacterA,
                    CharacterB,
                    Item,
                    1,
                    1,
                    0,
                    11,
                    reference: 7
                )
            )
        );
        Assert.True(
            journal.TryRecord(
                Fact(
                    ItemChangeKind.Moved,
                    ItemHistoryReasons.Trade,
                    false,
                    CharacterB,
                    CharacterA,
                    Item,
                    1,
                    0,
                    1,
                    11,
                    reference: 7
                )
            )
        );
        Assert.True(
            journal.TryRecord(
                Fact(ItemChangeKind.Created, ItemHistoryReasons.Shop, true, CharacterA, default, Money, 5, 0, 5, 20)
            )
        );
        Assert.True(
            journal.TryRecord(
                Fact(ItemChangeKind.Destroyed, ItemHistoryReasons.Use, true, CharacterA, default, Money, 2, 5, 3, 21)
            )
        );
        Assert.True(
            journal.TryRecord(
                Fact(ItemChangeKind.Destroyed, ItemHistoryReasons.Use, true, CharacterA, default, Money, 1, 3, 2, 23)
            )
        );

        // Queueing never touches the database; the ledger is empty until the writer drains.
        Assert.Equal(6, journal.Count);
        await using (var before = EfPersistenceStore.CreateSqlite(workspace.Connection))
        {
            var empty = await before.History.ListAllAsync(null, null, TestContext.Current.CancellationToken);
            Assert.True(empty.IsSuccess);
            Assert.Empty(empty.Value);
        }

        var written = await writer.DrainOnceAsync(TestContext.Current.CancellationToken);
        Assert.Equal(5, written);
        Assert.Equal(0, journal.Count);

        await using var store = EfPersistenceStore.CreateSqlite(workspace.Connection);
        var rows = await store.History.ListAllAsync(null, null, TestContext.Current.CancellationToken);
        Assert.True(rows.IsSuccess, rows.IsFailure ? rows.Error.Message : null);
        Assert.Equal(5, rows.Value.Length);

        var created = rows.Value.Single(row => row.ItemId == Item && row.Kind == ItemHistoryKind.Created);
        var moved = rows.Value.Where(row => row.ItemId == Item && row.Kind == ItemHistoryKind.Moved).ToArray();
        Assert.Equal(2, moved.Length);
        Assert.All(moved, row => Assert.Equal(created.TraceId, row.TraceId));
        Assert.All(moved, row => Assert.Equal(writer.TradeReferenceOf(7), row.Reference));
        Assert.Contains(moved, row =>
            row.CharacterId == CharacterA.Value && row.After == 0 && row.OtherCharacterId == CharacterB.Value
        );
        Assert.Contains(moved, row =>
            row.CharacterId == CharacterB.Value && row.After == 1 && row.OtherCharacterId == CharacterA.Value
        );

        var destroyed = rows.Value.Single(row => row.ItemId == Money && row.Kind == ItemHistoryKind.Destroyed);
        Assert.Equal(3, destroyed.Amount);
        Assert.Equal(5, destroyed.Before);
        Assert.Equal(2, destroyed.After);
        Assert.Equal(ItemHistoryReasons.Use, destroyed.Reason);
        Assert.True(destroyed.IsMoney);
    }

    [Fact]
    public async Task Two_players_trading_the_same_item_keep_each_sides_trace()
    {
        using var workspace = new Workspace();
        await MigrateAsync(workspace.Options);
        var journal = new ServerItemHistoryJournal();
        var writer = new ItemHistoryWriter(
            journal,
            EfPersistenceStoreFactory.FromOptions(workspace.Options),
            coalesceTicks: 0
        );

        Assert.True(
            journal.TryRecord(
                Fact(ItemChangeKind.Created, ItemHistoryReasons.Shop, false, CharacterA, default, Item, 1, 0, 1, 10)
            )
        );
        Assert.True(
            journal.TryRecord(
                Fact(ItemChangeKind.Created, ItemHistoryReasons.Shop, false, CharacterB, default, Item, 1, 0, 1, 10)
            )
        );
        Assert.True(
            journal.TryRecord(
                Fact(
                    ItemChangeKind.Moved,
                    ItemHistoryReasons.Trade,
                    false,
                    CharacterA,
                    CharacterB,
                    Item,
                    1,
                    1,
                    0,
                    11,
                    reference: 9
                )
            )
        );
        Assert.True(
            journal.TryRecord(
                Fact(
                    ItemChangeKind.Moved,
                    ItemHistoryReasons.Trade,
                    false,
                    CharacterB,
                    CharacterA,
                    Item,
                    1,
                    1,
                    2,
                    11,
                    reference: 9
                )
            )
        );
        Assert.True(
            journal.TryRecord(
                Fact(
                    ItemChangeKind.Moved,
                    ItemHistoryReasons.Trade,
                    false,
                    CharacterB,
                    CharacterA,
                    Item,
                    1,
                    2,
                    1,
                    11,
                    reference: 9
                )
            )
        );
        Assert.True(
            journal.TryRecord(
                Fact(
                    ItemChangeKind.Moved,
                    ItemHistoryReasons.Trade,
                    false,
                    CharacterA,
                    CharacterB,
                    Item,
                    1,
                    0,
                    1,
                    11,
                    reference: 9
                )
            )
        );

        Assert.Equal(6, await writer.DrainOnceAsync(TestContext.Current.CancellationToken));

        await using var store = EfPersistenceStore.CreateSqlite(workspace.Connection);
        var rows = (await store.History.ListAllAsync(null, null, TestContext.Current.CancellationToken)).Value;
        var createdA = rows.Single(row => row.Kind == ItemHistoryKind.Created && row.CharacterId == CharacterA.Value);
        var createdB = rows.Single(row => row.Kind == ItemHistoryKind.Created && row.CharacterId == CharacterB.Value);
        var movedA = rows.Where(row => row.Kind == ItemHistoryKind.Moved && row.CharacterId == CharacterA.Value)
            .ToArray();
        var movedB = rows.Where(row => row.Kind == ItemHistoryKind.Moved && row.CharacterId == CharacterB.Value)
            .ToArray();

        Assert.Equal(2, movedA.Length);
        Assert.Equal(2, movedB.Length);
        Assert.Equal(createdA.TraceId, movedA.Single(row => row.Before > row.After).TraceId);
        Assert.Equal(createdB.TraceId, movedA.Single(row => row.After > row.Before).TraceId);
        Assert.Equal(createdB.TraceId, movedB.Single(row => row.Before > row.After).TraceId);
        Assert.Equal(createdA.TraceId, movedB.Single(row => row.After > row.Before).TraceId);
    }

    [Fact]
    public void A_trade_reference_is_stable_in_one_run_and_differs_after_a_restart()
    {
        using var workspace = new Workspace();
        var stores = EfPersistenceStoreFactory.FromOptions(workspace.Options);
        var run = new ItemHistoryWriter(new ServerItemHistoryJournal(), stores);
        var restarted = new ItemHistoryWriter(new ServerItemHistoryJournal(), stores);

        // The deterministic trade counter starts over, so the same identity comes back after a restart.
        Assert.True(run.TradeReferenceOf(7) > 0);
        Assert.Equal(run.TradeReferenceOf(7), run.TradeReferenceOf(7));
        Assert.NotEqual(run.TradeReferenceOf(7), restarted.TradeReferenceOf(7));
        Assert.NotEqual(run.TradeReferenceOf(ulong.MaxValue), run.TradeReferenceOf(ulong.MaxValue - 1));
        Assert.Equal(0, run.TradeReferenceOf(0));
    }

    [Fact]
    public async Task Queued_facts_are_flushed_when_the_writer_stops()
    {
        using var workspace = new Workspace();
        await MigrateAsync(workspace.Options);
        var journal = new ServerItemHistoryJournal();
        var writer = new ItemHistoryWriter(
            journal,
            EfPersistenceStoreFactory.FromOptions(workspace.Options),
            TimeProvider.System
        );

        await writer.StartAsync(TestContext.Current.CancellationToken);
        Assert.True(
            journal.TryRecord(
                Fact(ItemChangeKind.Created, ItemHistoryReasons.Quest, false, CharacterA, default, Item, 2, 0, 2, 30)
            )
        );
        await writer.StopAsync(TestContext.Current.CancellationToken);

        await using var store = EfPersistenceStore.CreateSqlite(workspace.Connection);
        var rows = await store.History.ListAllAsync(null, null, TestContext.Current.CancellationToken);
        Assert.True(rows.IsSuccess);
        Assert.Single(rows.Value);
        Assert.Equal(2, rows.Value[0].Amount);
        Assert.Equal(ItemHistoryReasons.Quest, rows.Value[0].Reason);
    }

    [Fact]
    public async Task Stopping_writes_every_queued_batch()
    {
        using var workspace = new Workspace();
        await MigrateAsync(workspace.Options);
        var journal = new ServerItemHistoryJournal();
        var writer = new ItemHistoryWriter(
            journal,
            EfPersistenceStoreFactory.FromOptions(workspace.Options),
            coalesceTicks: 0
        );
        for (var tick = 1; tick <= 1500; tick++)
        {
            Assert.True(
                journal.TryRecord(
                    Fact(
                        ItemChangeKind.Created,
                        ItemHistoryReasons.Quest,
                        false,
                        CharacterA,
                        default,
                        Item,
                        1,
                        0,
                        1,
                        tick
                    )
                )
            );
        }

        await writer.StopAsync(TestContext.Current.CancellationToken);

        await using var store = EfPersistenceStore.CreateSqlite(workspace.Connection);
        var rows = await store.History.ListAllAsync(null, null, TestContext.Current.CancellationToken);
        Assert.Equal(1500, rows.Value.Length);
    }

    [Fact]
    public async Task A_batch_that_failed_to_store_is_written_by_the_next_drain()
    {
        using var workspace = new Workspace();
        await MigrateAsync(workspace.Options);
        var journal = new ServerItemHistoryJournal();
        var stores = new FailingOnceStores(EfPersistenceStoreFactory.FromOptions(workspace.Options));
        var writer = new ItemHistoryWriter(journal, stores);
        await writer.SeedAsync(TestContext.Current.CancellationToken);
        Assert.True(
            journal.TryRecord(
                Fact(ItemChangeKind.Created, ItemHistoryReasons.Quest, false, CharacterA, default, Item, 2, 0, 2, 30)
            )
        );

        stores.FailNext = true;
        await Assert.ThrowsAsync<IOException>(() => writer.DrainOnceAsync(TestContext.Current.CancellationToken));

        Assert.Equal(1, await writer.DrainOnceAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SeedAsync_loads_only_latest_trace_per_character_and_item()
    {
        var ct = TestContext.Current.CancellationToken;
        using var workspace = new Workspace();
        await MigrateAsync(workspace.Options);

        var olderTrace = Guid.CreateVersion7();
        var newerTrace = Guid.CreateVersion7();
        var otherTrace = Guid.CreateVersion7();
        var t0 = new DateTimeOffset(2026, 12, 23, 5, 0, 0, TimeSpan.Zero);

        await using (var store = EfPersistenceStore.CreateSqlite(workspace.Connection))
        {
            var append = await store.History.AppendBatchAsync(
                [
                    new ItemHistoryRecord(
                        Guid.CreateVersion7(),
                        olderTrace,
                        t0,
                        1,
                        ItemHistoryKind.Created,
                        ItemHistoryReasons.Shop,
                        false,
                        CharacterA.Value,
                        null,
                        Item,
                        1,
                        0,
                        1,
                        0,
                        null
                    ),
                    new ItemHistoryRecord(
                        Guid.CreateVersion7(),
                        newerTrace,
                        t0.AddSeconds(5),
                        2,
                        ItemHistoryKind.Created,
                        ItemHistoryReasons.Shop,
                        false,
                        CharacterA.Value,
                        null,
                        Item,
                        1,
                        1,
                        2,
                        0,
                        null
                    ),
                    new ItemHistoryRecord(
                        Guid.CreateVersion7(),
                        otherTrace,
                        t0.AddSeconds(1),
                        1,
                        ItemHistoryKind.Created,
                        ItemHistoryReasons.Shop,
                        true,
                        CharacterB.Value,
                        null,
                        Money,
                        10,
                        0,
                        10,
                        0,
                        null
                    ),
                ],
                ct
            );
            Assert.True(append.IsSuccess, append.IsFailure ? append.Error.Message : null);

            var latest = await store.History.GetLatestTracesAsync(ct);
            Assert.True(latest.IsSuccess, latest.IsFailure ? latest.Error.Message : null);
            Assert.Equal(2, latest.Value.Count);
            Assert.Equal(newerTrace, latest.Value[(CharacterA.Value, Item)]);
            Assert.Equal(otherTrace, latest.Value[(CharacterB.Value, Money)]);
        }

        // SeedAsync must pick up newerTrace so destroying the item continues newerTrace.
        var journal = new ServerItemHistoryJournal();
        var writer = new ItemHistoryWriter(journal, EfPersistenceStoreFactory.FromOptions(workspace.Options));
        await writer.SeedAsync(ct);
        Assert.True(
            journal.TryRecord(
                Fact(ItemChangeKind.Destroyed, ItemHistoryReasons.Use, false, CharacterA, default, Item, 1, 2, 1, 10)
            )
        );
        Assert.Equal(1, await writer.DrainOnceAsync(ct));

        await using (var store = EfPersistenceStore.CreateSqlite(workspace.Connection))
        {
            var rows = (await store.History.ListByCharacterAsync(CharacterA.Value, cancellationToken: ct)).Value;
            var destroyed = rows.Single(row => row.Kind == ItemHistoryKind.Destroyed);
            Assert.Equal(newerTrace, destroyed.TraceId);
        }
    }

    [Fact]
    public void BuildTradeRows_does_not_drain_queued_off_tick_facts()
    {
        using var workspace = new Workspace();
        var journal = new ServerItemHistoryJournal();
        var writer = new ItemHistoryWriter(journal, EfPersistenceStoreFactory.FromOptions(workspace.Options));

        for (var i = 0; i < 50; i++)
        {
            Assert.True(
                journal.TryRecord(
                    Fact(
                        ItemChangeKind.Created,
                        ItemHistoryReasons.Quest,
                        false,
                        CharacterA,
                        default,
                        Item,
                        1,
                        i,
                        i + 1,
                        i + 1
                    )
                )
            );
        }

        var rows = writer.BuildTradeRows([
            Fact(
                ItemChangeKind.Moved,
                ItemHistoryReasons.Trade,
                false,
                CharacterA,
                CharacterB,
                Item,
                1,
                50,
                49,
                60,
                reference: 1
            ),
            Fact(
                ItemChangeKind.Moved,
                ItemHistoryReasons.Trade,
                false,
                CharacterB,
                CharacterA,
                Item,
                1,
                0,
                1,
                60,
                reference: 1
            ),
        ]);

        Assert.Equal(2, rows.Length);
        Assert.Equal(50, journal.Count);
    }

    [Fact]
    public async Task Queued_loot_fact_followed_by_BuildTradeRows_preserves_causal_trace_without_drain_regression()
    {
        var ct = TestContext.Current.CancellationToken;
        using var workspace = new Workspace();
        await MigrateAsync(workspace.Options);

        var journal = new ServerItemHistoryJournal();
        var writer = new ItemHistoryWriter(
            journal,
            EfPersistenceStoreFactory.FromOptions(workspace.Options),
            coalesceTicks: 0
        );

        // CharacterA loots Item on tick 10 (queued, not yet drained to DB).
        Assert.True(
            journal.TryRecord(
                Fact(ItemChangeKind.Created, ItemHistoryReasons.Loot, false, CharacterA, default, Item, 1, 0, 1, 10)
            )
        );
        Assert.Equal(1, journal.Count);

        // Immediately on tick 10, CharacterA trades Item to CharacterB via BuildTradeRows (before DrainOnceAsync).
        var tradeRows = writer.BuildTradeRows([
            Fact(
                ItemChangeKind.Moved,
                ItemHistoryReasons.Trade,
                false,
                CharacterA,
                CharacterB,
                Item,
                1,
                1,
                0,
                10,
                reference: 42
            ),
            Fact(
                ItemChangeKind.Moved,
                ItemHistoryReasons.Trade,
                false,
                CharacterB,
                CharacterA,
                Item,
                1,
                0,
                1,
                10,
                reference: 42
            ),
        ]);

        // Tick-thread BuildTradeRows did NOT drain the queued loot fact, yet linked both trade rows to it.
        Assert.Equal(1, journal.Count);
        Assert.Equal(2, tradeRows.Length);
        var tradeTrace = tradeRows[0].TraceId;
        Assert.Equal(tradeTrace, tradeRows[1].TraceId);

        // CharacterA now receives a brand-new Item via trade from CharacterB on tick 11 (different trace).
        var secondLotRows = writer.BuildTradeRows([
            Fact(ItemChangeKind.Created, ItemHistoryReasons.Shop, false, CharacterA, default, Item, 1, 0, 1, 11),
        ]);
        var newerTraceForA = secondLotRows[0].TraceId;
        Assert.NotEqual(tradeTrace, newerTraceForA);

        // Draining the older queued loot fact must write it with tradeTrace and MUST NOT roll CharacterA's
        // latest trace back from newerTraceForA to tradeTrace.
        Assert.Equal(1, await writer.DrainOnceAsync(ct));

        Assert.True(
            journal.TryRecord(
                Fact(ItemChangeKind.Destroyed, ItemHistoryReasons.Use, false, CharacterA, default, Item, 1, 1, 0, 12)
            )
        );
        Assert.True(
            journal.TryRecord(
                Fact(ItemChangeKind.Destroyed, ItemHistoryReasons.Use, false, CharacterB, default, Item, 1, 1, 0, 12)
            )
        );
        Assert.Equal(2, await writer.DrainOnceAsync(ct));

        await using var store = EfPersistenceStore.CreateSqlite(workspace.Connection);
        var all = (await store.History.ListAllAsync(null, null, ct)).Value;
        var lootRow = all.Single(row => row.Reason == ItemHistoryReasons.Loot);
        var destroyedA = all.Single(row =>
            row.Kind == ItemHistoryKind.Destroyed && row.CharacterId == CharacterA.Value
        );
        var destroyedB = all.Single(row =>
            row.Kind == ItemHistoryKind.Destroyed && row.CharacterId == CharacterB.Value
        );

        Assert.Equal(tradeTrace, lootRow.TraceId);
        Assert.Equal(newerTraceForA, destroyedA.TraceId);
        Assert.Equal(tradeTrace, destroyedB.TraceId);
    }

    [Fact]
    public void Journal_bounds_capacity_and_counts_drops_when_saturated()
    {
        var journal = new ServerItemHistoryJournal(capacity: 3);
        Assert.Equal(3, journal.Capacity);

        for (var i = 0; i < 3; i++)
        {
            Assert.True(
                journal.TryRecord(
                    Fact(
                        ItemChangeKind.Created,
                        ItemHistoryReasons.Quest,
                        false,
                        CharacterA,
                        default,
                        Item,
                        1,
                        i,
                        i + 1,
                        i + 1
                    )
                )
            );
        }

        Assert.Equal(3, journal.Count);
        Assert.Equal(0, journal.DroppedCount);

        Assert.False(
            journal.TryRecord(
                Fact(ItemChangeKind.Created, ItemHistoryReasons.Quest, false, CharacterA, default, Item, 1, 3, 4, 4)
            )
        );
        Assert.False(
            journal.TryRecord(
                Fact(ItemChangeKind.Created, ItemHistoryReasons.Quest, false, CharacterA, default, Item, 1, 4, 5, 5)
            )
        );
        Assert.Equal(3, journal.Count);
        Assert.Equal(2, journal.DroppedCount);

        var drained = new List<ItemHistoryFact>();
        Assert.Equal(2, journal.Drain(drained, 2));
        Assert.Equal(1, journal.Count);

        Assert.True(
            journal.TryRecord(
                Fact(ItemChangeKind.Created, ItemHistoryReasons.Quest, false, CharacterA, default, Item, 1, 5, 6, 6)
            )
        );
        Assert.Equal(2, journal.Count);
        Assert.Equal(2, journal.DroppedCount);
    }

    private sealed class FailingOnceStores(IPersistenceStoreFactory inner) : IPersistenceStoreFactory
    {
        public bool FailNext { get; set; }

        public Task<IPersistenceScope> OpenScopeAsync(CancellationToken cancellationToken = default)
        {
            if (FailNext)
            {
                FailNext = false;
                throw new IOException("The database is down.");
            }

            return inner.OpenScopeAsync(cancellationToken);
        }
    }

    private static ItemHistoryFact Fact(
        ItemChangeKind kind,
        string reason,
        bool isMoney,
        EntityKey character,
        EntityKey other,
        Guid item,
        int amount,
        int before,
        int after,
        long tick,
        ulong reference = 0
    ) =>
        new(
            kind,
            reason,
            character,
            other,
            new ContentId<ItemDefinition>(item),
            amount,
            before,
            after,
            isMoney,
            new Tick(tick),
            reference,
            EntityKey.Empty
        );

    private static async Task MigrateAsync(ServerOptions options)
    {
        await PersistenceBootstrapper.ApplyMigrationsAsync(options, TestContext.Current.CancellationToken);
    }

    private sealed class Workspace : IDisposable
    {
        public Workspace()
        {
            Root = Directory.CreateTempSubdirectory("crybits-history-writer-").FullName;
            Connection = $"Data Source={Path.Combine(Root, "server.db")};Pooling=False";
            Options = new ServerOptions
            {
                ConnectionString = Connection,
                Persistence = new ServerPersistenceOptions { Provider = ServerPersistenceProvider.Sqlite },
                Backup = new ServerBackupOptions { Enabled = false },
            };
        }

        public string Root { get; }

        public string Connection { get; }

        public ServerOptions Options { get; }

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
