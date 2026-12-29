using CryBits.Content.Definitions.Items;
using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.History;
using CryBits.Persistence.EntityFrameworkCore;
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
                Fact(ItemHistoryKind.Created, ItemHistoryReasons.Shop, false, CharacterA, default, Item, 1, 0, 1, 10)
            )
        );
        Assert.True(
            journal.TryRecord(
                Fact(
                    ItemHistoryKind.Moved,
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
                    ItemHistoryKind.Moved,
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
                Fact(ItemHistoryKind.Created, ItemHistoryReasons.Shop, true, CharacterA, default, Money, 5, 0, 5, 20)
            )
        );
        Assert.True(
            journal.TryRecord(
                Fact(ItemHistoryKind.Destroyed, ItemHistoryReasons.Use, true, CharacterA, default, Money, 2, 5, 3, 21)
            )
        );
        Assert.True(
            journal.TryRecord(
                Fact(ItemHistoryKind.Destroyed, ItemHistoryReasons.Use, true, CharacterA, default, Money, 1, 3, 2, 23)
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
                Fact(ItemHistoryKind.Created, ItemHistoryReasons.Shop, false, CharacterA, default, Item, 1, 0, 1, 10)
            )
        );
        Assert.True(
            journal.TryRecord(
                Fact(ItemHistoryKind.Created, ItemHistoryReasons.Shop, false, CharacterB, default, Item, 1, 0, 1, 10)
            )
        );
        Assert.True(
            journal.TryRecord(
                Fact(
                    ItemHistoryKind.Moved,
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
                    ItemHistoryKind.Moved,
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
                    ItemHistoryKind.Moved,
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
                    ItemHistoryKind.Moved,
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
                Fact(ItemHistoryKind.Created, ItemHistoryReasons.Quest, false, CharacterA, default, Item, 2, 0, 2, 30)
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
                        ItemHistoryKind.Created,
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
                Fact(ItemHistoryKind.Created, ItemHistoryReasons.Quest, false, CharacterA, default, Item, 2, 0, 2, 30)
            )
        );

        stores.FailNext = true;
        await Assert.ThrowsAsync<IOException>(() => writer.DrainOnceAsync(TestContext.Current.CancellationToken));

        Assert.Equal(1, await writer.DrainOnceAsync(TestContext.Current.CancellationToken));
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
        ItemHistoryKind kind,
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
