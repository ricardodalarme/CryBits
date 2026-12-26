using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.GroundItems;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.Models;
using CryBits.Server.Characters;
using CryBits.Server.Composition;
using CryBits.Server.Options;
using CryBits.Server.Persistence;
using System.Collections.Immutable;

namespace CryBits.Server.Tests.Durability;

/// <summary>
/// Proves a dropped stack returned on shutdown reaches the real SQLite database through the real EF
/// character persistence worker before the flush completes.
/// </summary>
public sealed class DropFlushTests
{
    [Fact]
    public async Task A_graceful_stop_saves_the_returned_drop_to_sqlite_exactly_once()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("crybits-drop-flush-").FullName;
        try
        {
            var database = Path.Combine(root, "server.db");
            var connection = $"Data Source={database};Pooling=False";
            var options = new ServerOptions
            {
                ConnectionString = connection,
                Persistence = new ServerPersistenceOptions { Provider = ServerPersistenceProvider.Sqlite },
                Backup = new ServerBackupOptions { Enabled = false },
            };
            await PersistenceBootstrapper.ApplyMigrationsAsync(options, ct);

            var character = TestData.Character();
            await using (var store = EfPersistenceStore.CreateSqlite(connection))
            {
                Assert.True((await store.Accounts.CreateAsync(TestData.Account(id: character.AccountId), ct)).IsSuccess);
                Assert.True((await store.Characters.CreateAsync(character, ct)).IsSuccess);
            }

            var worker = new EfCharacterPersistenceWorker(options);
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var loop = worker.RunAsync(lifetime.Token);
            var persistence = new TickCharacterPersistence(
                worker,
                new TickRate(30),
                new TickPersistenceOptions { Capacity = 16, DebounceSeconds = 1 });

            var key = new EntityKey(character.Id);
            var inventory = TestSpawns.Spawn(character, key);
            var original = character.State.Inventory.Aggregate(
                InventoryState.Empty,
                static (bag, slot) => bag.WithSlot(slot.Slot, new ItemStack(slot.Item, slot.Amount)));
            var item = original.GetSlot(0).Item;
            var originalTotal = TotalItems(original);
            var afterDrop = original.WithAmount(0, original.GetSlot(0).Amount - 1);

            persistence.Roster.BindCharacter(key, character);
            persistence.BeginTick(new Tick(10));
            var drop = new ItemDropCustody(
                character.State.Zone,
                new EntityKey(Guid.CreateVersion7()),
                key,
                0,
                item,
                1,
                new Tick(10),
                afterDrop)
            {
                MaxStack = 10,
            };
            Assert.True(persistence.Ledger.TryRecordDrop(in drop));

            // The shutdown path: the session drains, the ground is cleared, and the flush writes through the worker.
            Assert.True(persistence.RequestSave(
                new CryBits.Server.Characters.SessionCharacter(inventory), CharacterSavePriority.Disconnect));
            persistence.Ledger.ReturnAllGround();
            Assert.Equal(1, persistence.Pump(new Tick(11)).Enqueued);
            Assert.True(await persistence.Scheduler.FlushAsync(TimeSpan.FromSeconds(10), ct));

            lifetime.Cancel();
            await loop.WaitAsync(TimeSpan.FromSeconds(10), ct);

            await using var verify = EfPersistenceStore.CreateSqlite(connection);
            var stored = await verify.Characters.GetAsync(character.Id, ct);
            Assert.True(stored.IsSuccess, stored.IsFailure ? stored.Error.Message : null);
            Assert.Equal(originalTotal - 1, TotalItems(stored.Value.State.Inventory));
            Assert.Equal(originalTotal, PendingReturnKit.Total(PendingReturnKit.EnterAgain(stored.Value, key)));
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

    private static int TotalItems(ImmutableArray<InventorySlotState> slots)
    {
        var total = 0;
        foreach (var slot in slots)
        {
            total += slot.Amount;
        }

        return total;
    }

    private static int TotalItems(InventoryState inventory)
    {
        var total = 0;
        foreach (var slot in inventory.Slots)
        {
            total += slot.Amount;
        }

        return total;
    }
}
