using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.Records;
using CryBits.Server.Options;
using CryBits.Server.Saving;
using CryBits.Server.Setup;

namespace CryBits.Server.Tests.Saving;

/// <summary>A bank move reaches the database together with the character who made it.</summary>
public sealed class BankDurabilityTests
{
    private static readonly ContentId<BankDefinition> Vault = new(Guid.Parse("ba110000-0000-4000-8000-000000000001"));

    [Fact]
    public async Task A_restarted_server_reads_back_the_bank_and_the_bag_of_a_move()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("crybits-bank-").FullName;
        try
        {
            var options = new ServerOptions
            {
                ConnectionString = $"Data Source={Path.Combine(root, "server.db")};Pooling=False",
                Persistence = new ServerPersistenceOptions { Provider = ServerPersistenceProvider.Sqlite },
                Backup = new ServerBackupOptions { Enabled = false },
            };
            await PersistenceBootstrapper.ApplyMigrationsAsync(options, ct);
            var aria = TestData.Character("Aria", Guid.CreateVersion7(), Guid.CreateVersion7());
            await using (var store = EfPersistenceStore.CreateSqlite(options.ConnectionString))
            {
                Assert.True(
                    (await store.Accounts.CreateAsync(TestData.Account("aria", id: aria.AccountId), ct)).IsSuccess
                );
                Assert.True((await store.Characters.CreateAsync(aria, ct)).IsSuccess);
            }

            var item = new ContentId<ItemDefinition>(aria.State.Inventory[0].Item.Value);
            var held = aria.State.Inventory[0].Amount;
            var key = new EntityKey(aria.Id);
            var vault = new BankVault(7, BankVault.Empty.With(3, new ItemStack(item, held)).Items);

            var worker = new EfCharacterPersistenceWorker(options);
            using (var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                var loop = worker.RunAsync(lifetime.Token);
                // The writer is never started: nothing but the bank change can put the row in the ledger.
                var history = new ItemHistoryWriter(
                    new ServerItemHistoryJournal(),
                    EfPersistenceStoreFactory.FromOptions(options)
                );
                var persistence = await LoadedAsync(worker, options, aria, ct, history);
                Assert.True(
                    persistence.Banks.TryRecord(
                        new BankChange(
                            key,
                            new Tick(10),
                            InventoryState.Empty.WithSlot(0, new ItemStack(item, held)),
                            InventoryState.Empty,
                            null,
                            Vault,
                            BankPlace.Personal,
                            vault
                        )
                    )
                );
                // Until it is stored the character cannot make another, so a slow database cannot be flooded.
                Assert.True(persistence.Banks.IsBusy(key));
                Assert.True(persistence.Banks.TryRead(key, Vault, BankPlace.Personal, out var now));
                Assert.Equal(7, now.Money);
                Assert.True(await persistence.Scheduler.FlushAsync(TimeSpan.FromSeconds(10), ct));
                await lifetime.CancelAsync();
                await loop.WaitAsync(TimeSpan.FromSeconds(10), ct);
            }

            var restarted = await LoadedAsync(new EfCharacterPersistenceWorker(options), options, aria, ct);
            Assert.True(restarted.Banks.TryRead(key, Vault, BankPlace.Personal, out var read));
            Assert.Equal(7, read.Money);
            Assert.Equal(new ItemStack(item, held), read.Slot(3));
            await using var after = EfPersistenceStore.CreateSqlite(options.ConnectionString);
            Assert.Empty((await after.Characters.GetAsync(aria.Id, ct)).Value.State.Inventory);
            var row = Assert.Single((await after.History.ListAllAsync(null, null, ct)).Value);
            Assert.Equal(
                (ItemHistoryKind.Moved, ItemHistoryReasons.Bank, held, 0),
                (row.Kind, row.Reason, row.Before, row.After)
            );

            Assert.True((await after.Characters.DeleteAsync(aria.Id, ct)).IsSuccess);
            Assert.Empty(await after.Banks.ListAsync([BankRecord.CharacterOwner(aria.Id)], ct));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_bank_that_was_never_read_cannot_be_used()
    {
        var persistence = new TickCharacterPersistence(
            new EfCharacterPersistenceWorker(new ServerOptions { ConnectionString = "Data Source=:memory:" }),
            new TickRate(30)
        );

        Assert.False(persistence.Banks.TryRead(new EntityKey(Guid.CreateVersion7()), Vault, BankPlace.Personal, out _));
    }

    private static async Task<TickCharacterPersistence> LoadedAsync(
        ICharacterPersistenceWorker worker,
        ServerOptions options,
        CharacterRecord character,
        CancellationToken ct,
        ItemHistoryWriter? history = null
    )
    {
        var persistence = new TickCharacterPersistence(worker, new TickRate(30), history: history);
        await using (var store = EfPersistenceStore.CreateSqlite(options.ConnectionString))
        {
            await persistence.Banks.LoadAsync(store.Banks, character, ct);
        }

        persistence.Roster.BindCharacter(new EntityKey(character.Id), character);
        persistence.BeginTick(new Tick(10));
        return persistence;
    }
}
