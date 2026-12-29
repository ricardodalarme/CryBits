using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.History;
using CryBits.Persistence.EntityFrameworkCore.Workers;
using CryBits.Persistence.Outbox;
using CryBits.Persistence.Records;
using CryBits.Server.Options;
using CryBits.Server.Saving;
using CryBits.Server.Setup;

namespace CryBits.Server.Tests.Saving;

/// <summary>A trade's history reaches the database in the same transaction as the two characters.</summary>
public sealed class TradeHistoryDurabilityTests
{
    [Fact]
    public async Task A_kill_right_after_a_trade_is_saved_leaves_both_characters_and_their_history()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await TradeDatabase.CreateAsync(ct);
        var (aria, bruna) = (database.Aria, database.Bruna);

        var worker = new EfCharacterPersistenceWorker(database.Options);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var loop = worker.RunAsync(lifetime.Token);

        // The writer is never started: nothing but the trade save can put the rows in the ledger.
        var writer = new ItemHistoryWriter(
            new ServerItemHistoryJournal(),
            EfPersistenceStoreFactory.FromOptions(database.Options)
        );
        var persistence = new TickCharacterPersistence(worker, new TickRate(30), history: writer);
        persistence.Roster.BindCharacter(new EntityKey(aria.Id), aria);
        persistence.Roster.BindCharacter(new EntityKey(bruna.Id), bruna);
        persistence.BeginTick(new Tick(10));

        var item = new ContentId<CryBits.Content.Definitions.Items.ItemDefinition>(aria.State.Inventory[0].Item.Value);
        var held = aria.State.Inventory[0].Amount;
        var other = bruna.State.Inventory.Sum(slot => slot.Amount);
        var trade = new TradeId(1);
        var entry = new TradeJournalEntry(
            trade,
            new Tick(10),
            new EntityKey(aria.Id),
            new EntityKey(bruna.Id),
            InventoryState.Empty.WithSlot(0, new ItemStack(item, held - 1)),
            InventoryState.Empty.WithSlot(0, new ItemStack(item, other + 1))
        )
        {
            History =
            [
                Moved(aria.Id, bruna.Id, item, held, held - 1, trade),
                Moved(bruna.Id, aria.Id, item, other, other + 1, trade),
            ],
        };

        Assert.True(persistence.Trades.StoresHistory);
        Assert.True(persistence.Trades.TryRecord(in entry));
        Assert.True(await persistence.Scheduler.FlushAsync(TimeSpan.FromSeconds(10), ct));
        await lifetime.CancelAsync();
        await loop.WaitAsync(TimeSpan.FromSeconds(10), ct);

        var reference = writer.TradeReferenceOf(trade.Value);
        await using (var store = EfPersistenceStore.CreateSqlite(database.Options.ConnectionString))
        {
            var rows = (await store.History.ListAllAsync(null, null, ct)).Value;
            Assert.Equal(2, rows.Length);
            Assert.All(rows, row => Assert.Equal(reference, row.Reference));
            Assert.Single(rows.Select(row => row.TraceId).Distinct());
            Assert.Equal(
                held - 1,
                (await store.Characters.GetAsync(aria.Id, ct)).Value.State.Inventory.Sum(slot => slot.Amount)
            );
            Assert.Equal(
                other + 1,
                (await store.Characters.GetAsync(bruna.Id, ct)).Value.State.Inventory.Sum(slot => slot.Amount)
            );
        }

        var undone = await new HistoryService().UndoTradeAsync(
            database.Options.ConnectionString,
            PersistenceProvider.Sqlite,
            reference,
            apply: true,
            "reviewer",
            ct
        );
        Assert.True(undone.IsSuccess, undone.IsFailure ? undone.Error.Message : null);
    }

    [Fact]
    public async Task A_history_row_that_cannot_be_stored_stores_neither_character()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await TradeDatabase.CreateAsync(ct);
        var (aria, bruna) = (database.Aria, database.Bruna);
        var now = DateTimeOffset.UnixEpoch.AddDays(2);
        var row = new ItemHistoryRecord(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            now,
            10,
            ItemHistoryKind.Moved,
            ItemHistoryReasons.Trade,
            false,
            aria.Id,
            bruna.Id,
            aria.State.Inventory[0].Item.Value,
            1,
            1,
            0,
            5,
            null
        );

        // A row whose key is already in the ledger makes the insert fail inside the transaction.
        await using (var seeded = EfPersistenceStore.CreateSqlite(database.Options.ConnectionString))
        {
            Assert.True((await seeded.History.AppendBatchAsync([row], ct)).IsSuccess);
        }

        var change = new OutboxMessage(Guid.CreateVersion7(), "trade.committed", "{}", now, null, 0)
        {
            History = [row],
        };
        var saved = await EfCharacterPersistenceGateway
            .For(PersistenceProvider.Sqlite, database.Options.ConnectionString)
            .SaveTogetherAsync(
                [aria.WithState(aria.State with { Inventory = [] }, aria.ContentRevision, now, now), bruna],
                [change],
                ct
            );

        Assert.True(saved.IsFailure);
        await using var store = EfPersistenceStore.CreateSqlite(database.Options.ConnectionString);
        Assert.NotEmpty((await store.Characters.GetAsync(aria.Id, ct)).Value.State.Inventory);
        Assert.Single((await store.History.ListAllAsync(null, null, ct)).Value);
    }

    private static ItemHistoryFact Moved(
        Guid character,
        Guid other,
        ContentId<CryBits.Content.Definitions.Items.ItemDefinition> item,
        int before,
        int after,
        TradeId trade
    ) =>
        new(
            ItemHistoryKind.Moved,
            ItemHistoryReasons.Trade,
            new EntityKey(character),
            new EntityKey(other),
            item,
            Math.Abs(after - before),
            before,
            after,
            false,
            new Tick(10),
            trade.Value,
            default
        );

    private sealed class TradeDatabase : IAsyncDisposable
    {
        private readonly string _root;

        private TradeDatabase(string root, ServerOptions options, CharacterRecord aria, CharacterRecord bruna)
        {
            (_root, Options, Aria, Bruna) = (root, options, aria, bruna);
        }

        public ServerOptions Options { get; }

        public CharacterRecord Aria { get; }

        public CharacterRecord Bruna { get; }

        public static async Task<TradeDatabase> CreateAsync(CancellationToken ct)
        {
            var root = Directory.CreateTempSubdirectory("crybits-trade-history-").FullName;
            var options = new ServerOptions
            {
                ConnectionString = $"Data Source={Path.Combine(root, "server.db")};Pooling=False",
                Persistence = new ServerPersistenceOptions { Provider = ServerPersistenceProvider.Sqlite },
                Backup = new ServerBackupOptions { Enabled = false },
            };
            await PersistenceBootstrapper.ApplyMigrationsAsync(options, ct);

            var aria = TestData.Character("Aria", Guid.CreateVersion7(), Guid.CreateVersion7());
            var bruna = TestData.Character("Bruna", Guid.CreateVersion7(), Guid.CreateVersion7());
            await using var store = EfPersistenceStore.CreateSqlite(options.ConnectionString);
            foreach (var character in (CharacterRecord[])[aria, bruna])
            {
                var account = TestData.Account(character.Id == aria.Id ? "aria" : "bruna", id: character.AccountId);
                Assert.True((await store.Accounts.CreateAsync(account, ct)).IsSuccess);
                Assert.True((await store.Characters.CreateAsync(character, ct)).IsSuccess);
            }

            return new TradeDatabase(root, options, aria, bruna);
        }

        public ValueTask DisposeAsync()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(_root, recursive: true);
            return ValueTask.CompletedTask;
        }
    }
}
