using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.Outbox;
using CryBits.Persistence.Records;
using CryBits.Persistence.Repositories;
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

    [Fact]
    public async Task Offline_character_banks_are_evicted_once_writes_drain_and_reload_on_relogin()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("crybits-bank-evict-").FullName;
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

            var key = new EntityKey(aria.Id);
            var item = new ContentId<ItemDefinition>(aria.State.Inventory[0].Item.Value);
            var held = aria.State.Inventory[0].Amount;

            using var worker = new EfCharacterPersistenceWorker(options);
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var loop = worker.RunAsync(lifetime.Token);

            var persistence = await LoadedAsync(worker, options, aria, ct);
            Assert.Equal(2, persistence.Banks.LoadedOwnerCount);

            var before = InventoryState.Empty.WithSlot(0, new ItemStack(item, held));
            var stored = new BankVault(12, BankVault.Empty.With(1, new ItemStack(item, held)).Items);
            Assert.True(
                persistence.Banks.TryRecord(
                    new BankChange(
                        key,
                        new Tick(10),
                        before,
                        InventoryState.Empty,
                        null,
                        Vault,
                        BankPlace.Personal,
                        stored
                    )
                )
            );
            Assert.Equal(1, persistence.Banks.CachedVaultCount);

            // Disconnect and drain the character.
            Assert.True(persistence.Roster.UnbindCharacter(key));
            Assert.True(
                persistence.RequestSave(
                    new SessionCharacter(new CharacterSpawnRequest(aria, key, AccessLevel: 0)),
                    CharacterSavePriority.Disconnect
                )
            );

            // Wait until the worker finishes writing both the bank change and the disconnect save.
            var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(10);
            while (
                (worker.HasPending(aria.Id) || persistence.Banks.LoadedOwnerCount > 0)
                && DateTimeOffset.UtcNow < deadline
            )
            {
                persistence.Pump(new Tick(20));
                await Task.Delay(15, ct);
            }

            Assert.Equal(0, persistence.Banks.LoadedOwnerCount);
            Assert.Equal(0, persistence.Banks.CachedVaultCount);

            // Re-login reloads the persisted bank cleanly from the database.
            await using (var store = EfPersistenceStore.CreateSqlite(options.ConnectionString))
            {
                var reloaded = (await store.Characters.GetAsync(aria.Id, ct)).Value;
                await persistence.Banks.LoadAsync(store.Banks, reloaded, ct);
                persistence.Roster.BindCharacter(key, reloaded);
            }

            Assert.Equal(2, persistence.Banks.LoadedOwnerCount);
            Assert.True(persistence.Banks.TryRead(key, Vault, BankPlace.Personal, out var vault));
            Assert.Equal(12, vault.Money);
            Assert.Equal(new ItemStack(item, held), vault.Slot(1));

            await lifetime.CancelAsync();
            await loop.WaitAsync(TimeSpan.FromSeconds(10), ct);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Shared_account_bank_is_not_evicted_while_an_earlier_bank_write_is_still_pending()
    {
        var ct = TestContext.Current.CancellationToken;
        var accountId = Guid.CreateVersion7();
        var charA = TestData.Character("Aria", accountId: accountId, characterId: Guid.CreateVersion7());
        var charB = TestData.Character("Bruna", accountId: accountId, characterId: Guid.CreateVersion7());
        var keyA = new EntityKey(charA.Id);
        var keyB = new EntityKey(charB.Id);
        var bank2 = new ContentId<BankDefinition>(Guid.Parse("ba110000-0000-4000-8000-000000000002"));

        var worker = new ControllableBankWorker();
        var repo = new ControllableBankRepository();
        var persistence = new TickCharacterPersistence(worker, new TickRate(30));
        await persistence.Banks.LoadAsync(repo, charA, ct);
        await persistence.Banks.LoadAsync(repo, charB, ct);
        persistence.Roster.BindCharacter(keyA, charA);
        persistence.Roster.BindCharacter(keyB, charB);
        persistence.BeginTick(new Tick(10));

        // Character A writes to Vault (changeId1, stays pending/retrying) and disconnects.
        Assert.True(persistence.Banks.TryHold(keyA, new Tick(10)));
        Assert.True(
            persistence.Banks.TryRecord(
                new BankChange(
                    keyA,
                    new Tick(10),
                    InventoryState.Empty,
                    InventoryState.Empty,
                    null,
                    Vault,
                    BankPlace.Shared,
                    new BankVault(5, BankVault.Empty.Items)
                )
            )
        );
        var changeId1 = Assert.Single(worker.PendingChanges);
        persistence.Banks.Release(keyA);
        Assert.True(persistence.Roster.UnbindCharacter(keyA));
        Assert.True(
            persistence.RequestSave(
                new SessionCharacter(new CharacterSpawnRequest(charA, keyA, AccessLevel: 0)),
                CharacterSavePriority.Disconnect
            )
        );

        // Character B writes to bank2 (changeId2, completes immediately) and disconnects.
        Assert.True(persistence.Banks.TryHold(keyB, new Tick(11)));
        Assert.True(
            persistence.Banks.TryRecord(
                new BankChange(
                    keyB,
                    new Tick(11),
                    InventoryState.Empty,
                    InventoryState.Empty,
                    null,
                    bank2,
                    BankPlace.Shared,
                    new BankVault(9, BankVault.Empty.Items)
                )
            )
        );
        var changeId2 = worker.PendingChanges.Single(id => id != changeId1);
        worker.Complete(changeId2);
        persistence.Banks.Release(keyB);
        Assert.True(persistence.Roster.UnbindCharacter(keyB));
        Assert.True(
            persistence.RequestSave(
                new SessionCharacter(new CharacterSpawnRequest(charB, keyB, AccessLevel: 0)),
                CharacterSavePriority.Disconnect
            )
        );

        // Pumping while changeId1 is still pending MUST keep the shared account owner loaded.
        persistence.Pump(new Tick(12));
        Assert.Equal(1, persistence.Banks.LoadedOwnerCount);
        Assert.Equal(2, persistence.Banks.CachedVaultCount);

        // Once changeId1 completes, the shared account owner is evicted cleanly.
        worker.Complete(changeId1);
        persistence.Pump(new Tick(13));
        Assert.Equal(0, persistence.Banks.LoadedOwnerCount);
        Assert.Equal(0, persistence.Banks.CachedVaultCount);
    }

    [Fact]
    public async Task LoadAsync_overlapping_eviction_keeps_owner_pinned_and_ignores_stale_load_over_mutated_bank()
    {
        var ct = TestContext.Current.CancellationToken;
        var accountId = Guid.CreateVersion7();
        var charA = TestData.Character("Aria", accountId: accountId, characterId: Guid.CreateVersion7());
        var charB = TestData.Character("Bruna", accountId: accountId, characterId: Guid.CreateVersion7());
        var keyA = new EntityKey(charA.Id);
        var keyB = new EntityKey(charB.Id);

        var worker = new ControllableBankWorker();
        var repo = new ControllableBankRepository();
        var persistence = new TickCharacterPersistence(worker, new TickRate(30));

        // Character A loads, binds, and deposits 50 money into the shared account bank.
        await persistence.Banks.LoadAsync(repo, charA, ct);
        persistence.Roster.BindCharacter(keyA, charA);
        persistence.BeginTick(new Tick(10));
        Assert.True(persistence.Banks.TryHold(keyA, new Tick(10)));
        Assert.True(
            persistence.Banks.TryRecord(
                new BankChange(
                    keyA,
                    new Tick(10),
                    InventoryState.Empty,
                    InventoryState.Empty,
                    null,
                    Vault,
                    BankPlace.Shared,
                    new BankVault(50, BankVault.Empty.Items)
                )
            )
        );
        worker.CompleteAll();
        persistence.Banks.Release(keyA);

        // Character B begins LoadAsync (pauses inside DB ListAsync for charB's personal bank while accountX is pinned).
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        repo.OnList = async () =>
        {
            entered.TrySetResult();
            await gate.Task;
        };
        var loadB = persistence.Banks.LoadAsync(repo, charB, ct);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        // Character A disconnects and drains while Character B's LoadAsync is still awaiting DB!
        Assert.True(persistence.Roster.UnbindCharacter(keyA));
        Assert.True(
            persistence.RequestSave(
                new SessionCharacter(new CharacterSpawnRequest(charA, keyA, AccessLevel: 0)),
                CharacterSavePriority.Disconnect
            )
        );
        persistence.Pump(new Tick(11));

        // Account owner MUST still be loaded because Character B is loading/selecting it.
        gate.SetResult();
        await loadB;

        // Even before Character B binds, pumping again MUST NOT evict the newly loaded account or charB owner.
        persistence.Pump(new Tick(12));
        Assert.Equal(2, persistence.Banks.LoadedOwnerCount);

        // Bind Character B and verify it sees Character A's 50 money in the shared vault.
        persistence.Roster.BindCharacter(keyB, charB);
        Assert.True(persistence.Banks.TryHold(keyB, new Tick(13)));
        Assert.True(persistence.Banks.TryRead(keyB, Vault, BankPlace.Shared, out var shared));
        Assert.Equal(50, shared.Money);
    }

    private sealed class ControllableBankWorker : ICharacterPersistenceWorker
    {
        public HashSet<Guid> PendingChanges { get; } = [];

        public int SavedCount => 0;

        public int FailedCount => 0;

        public Task RunAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public bool TryEnqueue(CharacterRecord record, bool disconnectPriority) => true;

        public bool HasPending(Guid characterId) => false;

        public bool CanEnqueueTrades(int count) => true;

        public bool TryEnqueueJointSave(
            CharacterRecord first,
            CharacterRecord second,
            string changeType,
            string changeJson,
            Guid changeId,
            ImmutableArray<ItemHistoryRecord> history = default
        ) => true;

        public bool TryEnqueueChange(CharacterRecord record, OutboxMessage change)
        {
            PendingChanges.Add(change.Id);
            return true;
        }

        public bool IsJointSavePending(Guid changeId) => PendingChanges.Contains(changeId);

        public void Complete(Guid changeId) => PendingChanges.Remove(changeId);

        public void CompleteAll() => PendingChanges.Clear();

        public Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }

    private sealed class ControllableBankRepository : IBankRepository
    {
        public Func<Task>? OnList { get; set; }

        public async Task<IReadOnlyList<BankRecord>> ListAsync(
            IReadOnlyCollection<string> owners,
            CancellationToken cancellationToken = default
        )
        {
            if (OnList is not null)
            {
                await OnList().ConfigureAwait(false);
            }

            return [];
        }

        public Task SaveAsync(BankRecord record, CancellationToken cancellationToken = default) => Task.CompletedTask;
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
