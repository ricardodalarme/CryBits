using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Bank;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.Records;
using CryBits.Server.Options;
using CryBits.Server.Saving;
using CryBits.Server.Setup;
using Microsoft.Data.Sqlite;

namespace CryBits.Server.Tests.Saving;

/// <summary>Pulling the plug during a thousand random bank moves never loses or copies anything.</summary>
public sealed class BankPlugPullTests
{
    private const int Moves = 1000;
    private const int Gold = 500;

    private static readonly ContentId<BankDefinition> Vault = new(Guid.Parse("ba110000-0000-4000-8000-000000000001"));
    private static readonly ContentId<ItemDefinition> Coin = new(Guid.Parse("10000000-0000-4000-8000-000000000001"));
    private static readonly ContentId<ItemDefinition> Potion = new(Guid.Parse("10000000-0000-4000-8000-000000000002"));
    private static readonly ContentId<ItemDefinition> Blade = new(Guid.Parse("10000000-0000-4000-8000-000000000003"));

    private static readonly BankDefinition Bank = new()
    {
        Id = Vault,
        Name = new LocalizationKey("bank.vault.name"),
        TabSlots = 4,
        SharedTabs = 1,
        BuyableTabs = 2,
        TabPrice = 10,
        Fee = 1,
        StackSize = 25,
    };

    /// <summary>
    /// Two characters of one account move things around while the writer is killed again and again. Whatever
    /// reached the database is one whole number of moves: nothing is missing and nothing is there twice.
    /// </summary>
    [Fact]
    public async Task A_thousand_random_moves_with_the_plug_pulled_keep_every_item_and_coin()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("crybits-plug-").FullName;
        try
        {
            var options = Disk(Path.Combine(root, "disk-0.db"));
            await PersistenceBootstrapper.ApplyMigrationsAsync(options, ct);

            var account = Guid.CreateVersion7();
            CharacterRecord[] seed =
            [
                Seeded(TestData.Character("Aria", account, Guid.CreateVersion7())),
                Seeded(TestData.Character("Bryn", account, Guid.CreateVersion7())),
            ];
            await using (var store = EfPersistenceStore.CreateSqlite(options.ConnectionString))
            {
                Assert.True((await store.Accounts.CreateAsync(TestData.Account("aria", id: account), ct)).IsSuccess);
                foreach (var character in seed)
                {
                    Assert.True((await store.Characters.CreateAsync(character, ct)).IsSuccess);
                }
            }

            var content = Content();
            var random = new Random(30);
            var made = 0;
            var pulls = 0;
            var cutShort = 0;
            while (made < Moves)
            {
                var worker = new EfCharacterPersistenceWorker(options);
                using var power = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var loop = worker.RunAsync(power.Token);
                var (persistence, records) = await BootAsync(worker, options, seed, ct);
                InventoryState[] bags = [Bag(records[0]), Bag(records[1])];

                var until = made + 20 + random.Next(80);
                for (var attempt = 0; made < Math.Min(until, Moves) && attempt < 5000; attempt++)
                {
                    var who = random.Next(2);
                    var key = new EntityKey(records[who].Id);
                    if (!TryMove(content, persistence.Banks, random, key, ref bags[who]))
                    {
                        continue;
                    }

                    made++;
                    if (random.Next(6) == 0)
                    {
                        await Task.Delay(random.Next(4), ct);
                    }
                }

                // The plug: the disk as it is this instant, in the middle of the writing, is all that is left.
                var disk = Disk(Path.Combine(root, $"disk-{pulls + 1}.db"));
                await CopyAsync(options, disk, ct);
                options = disk;
                cutShort +=
                    persistence.Banks.IsBusy(new EntityKey(seed[0].Id))
                    || persistence.Banks.IsBusy(new EntityKey(seed[1].Id))
                        ? 1
                        : 0;
                await power.CancelAsync();
                try
                {
                    await loop.WaitAsync(TimeSpan.FromSeconds(10), ct);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }

                pulls++;
                await AssertNothingLostOrCopiedAsync(options, seed, ct);

                // Saves already running outlive the cancellation, unlike in a killed process. They only
                // touch the old disk, and have to end before its file can be deleted.
                Assert.True(await worker.FlushAsync(cancellationToken: ct));
            }

            Assert.True(pulls >= 10, $"Only {pulls} restarts.");
            Assert.True(cutShort > 0, "No restart cut a write short, so this run proved nothing.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    private static ServerOptions Disk(string path) =>
        new()
        {
            ConnectionString = $"Data Source={path};Pooling=False",
            Persistence = new ServerPersistenceOptions { Provider = ServerPersistenceProvider.Sqlite },
            Backup = new ServerBackupOptions { Enabled = false },
        };

    // SQLite's own copy holds whole committed transactions and nothing else, which is what a power cut leaves.
    private static async Task CopyAsync(ServerOptions from, ServerOptions to, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var source = new SqliteConnection(from.ConnectionString);
                await using var target = new SqliteConnection(to.ConnectionString);
                await source.OpenAsync(ct);
                await target.OpenAsync(ct);
                source.BackupDatabase(target);
                return;
            }
            catch (SqliteException) when (attempt < 100)
            {
                await Task.Delay(5, ct);
            }
        }
    }

    // One random thing a player could ask for; false when the rules refuse it, which changes nothing.
    private static bool TryMove(
        ContentSnapshot content,
        IBankVaults banks,
        Random random,
        EntityKey key,
        ref InventoryState bag
    )
    {
        var place = random.Next(2) == 0 ? BankPlace.Personal : BankPlace.Shared;
        if (place == BankPlace.Shared && !banks.TryHold(key, new Tick(10)))
        {
            return false;
        }

        try
        {
            Assert.True(banks.TryRead(key, Vault, place, out var vault));
            var next = bag;
            var changed = vault;
            var capacity = BankOperations.Capacity(Bank, place, vault);
            var refusal = random.Next(8) switch
            {
                0 or 1 or 2 => BankOperations.Move(
                    content,
                    Bank,
                    Random(random, BankPlace.Bag, random.Next(8), place, capacity),
                    ref next,
                    ref changed
                ),
                3 or 4 => BankOperations.Move(
                    content,
                    Bank,
                    Random(random, place, random.Next(capacity), BankPlace.Bag, 8),
                    ref next,
                    ref changed
                ),
                5 => BankOperations.Move(
                    content,
                    Bank,
                    Random(random, place, random.Next(capacity), place, capacity),
                    ref next,
                    ref changed
                ),
                6 => BankOperations.MoveMoney(
                    content,
                    Bank,
                    new(place, 1 + random.Next(40), random.Next(2) == 0),
                    key,
                    ref next,
                    ref changed
                ),
                _ => random.Next(10) == 0
                    ? BankOperations.BuyTab(content, Bank, place, key, ref next, ref changed)
                    : BankOperations.Sort(content, Bank, place, 0, ref changed),
            };
            if (refusal is not null)
            {
                return false;
            }

            var paid = Total(bag, Coin) - Total(next, Coin) - (changed.Money - vault.Money);
            var change = new BankChange(key, new Tick(10), bag, next, null, Vault, place, changed)
            {
                Currency = Coin,
                Spent = (int)Math.Max(0, paid),
            };

            // A full write queue refuses, and then nothing has moved.
            if (!banks.TryRecord(in change))
            {
                return false;
            }

            bag = next;
            return true;
        }
        finally
        {
            banks.Release(key);
        }
    }

    private static MoveBankItem Random(Random random, BankPlace from, int fromSlot, BankPlace to, int toSlots) =>
        new(
            from,
            fromSlot,
            to,
            random.Next(2) == 0 ? MoveBankItem.AnySlot : random.Next(toSlots),
            1 + random.Next(random.Next(3) == 0 ? 25 : 5),
            0
        );

    private static async Task<(TickCharacterPersistence Persistence, CharacterRecord[] Records)> BootAsync(
        ICharacterPersistenceWorker worker,
        ServerOptions options,
        CharacterRecord[] seed,
        CancellationToken ct
    )
    {
        var history = new ItemHistoryWriter(
            new ServerItemHistoryJournal(),
            EfPersistenceStoreFactory.FromOptions(options)
        );
        var persistence = new TickCharacterPersistence(worker, new TickRate(30), history: history);
        var records = new CharacterRecord[seed.Length];
        await using (var store = EfPersistenceStore.CreateSqlite(options.ConnectionString))
        {
            for (var index = 0; index < seed.Length; index++)
            {
                records[index] = (await store.Characters.GetAsync(seed[index].Id, ct)).Value;
                await persistence.Banks.LoadAsync(store.Banks, records[index], ct);
            }
        }

        foreach (var record in records)
        {
            persistence.Roster.BindCharacter(new EntityKey(record.Id), record);
        }

        persistence.BeginTick(new Tick(10));
        return (persistence, records);
    }

    private static async Task AssertNothingLostOrCopiedAsync(
        ServerOptions options,
        CharacterRecord[] seed,
        CancellationToken ct
    )
    {
        await using var store = EfPersistenceStore.CreateSqlite(options.ConnectionString);
        var totals = new Dictionary<ContentId<ItemDefinition>, long>();
        void Count(ContentId<ItemDefinition> item, long amount) =>
            totals[item] = totals.GetValueOrDefault(item) + amount;

        List<string> owners = [BankRecord.AccountOwner(seed[0].AccountId)];
        foreach (var character in seed)
        {
            owners.Add(BankRecord.CharacterOwner(character.Id));
            foreach (var slot in (await store.Characters.GetAsync(character.Id, ct)).Value.State.Inventory)
            {
                Count(slot.Item, slot.Amount);
            }
        }

        foreach (var row in await store.Banks.ListAsync([.. owners], ct))
        {
            using var json = System.Text.Json.JsonDocument.Parse(row.StateJson);
            var state = json.RootElement;
            Count(Coin, Property(state, "money").GetInt32());
            foreach (var stack in Property(state, "items").EnumerateArray())
            {
                Count(
                    new ContentId<ItemDefinition>(Property(stack, "item").GetGuid()),
                    Property(stack, "amount").GetInt32()
                );
            }
        }

        // Fees and tab prices leave the world, and the history written with each move says how much.
        foreach (var row in (await store.History.ListAllAsync(null, null, ct)).Value)
        {
            if (row.Kind == ItemHistoryKind.Destroyed)
            {
                Count(Coin, row.Amount);
            }
        }

        Assert.Equal(Gold * 2, totals.GetValueOrDefault(Coin));
        Assert.Equal(60, totals.GetValueOrDefault(Potion));
        Assert.Equal(6, totals.GetValueOrDefault(Blade));

        static System.Text.Json.JsonElement Property(System.Text.Json.JsonElement element, string name) =>
            element
                .EnumerateObject()
                .First(property => property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                .Value;
    }

    private static CharacterRecord Seeded(CharacterRecord record) =>
        record.WithState(
            record.State with
            {
                Inventory =
                [
                    new InventorySlotState(0, Coin, Gold),
                    new InventorySlotState(1, Potion, 10),
                    new InventorySlotState(2, Potion, 10),
                    new InventorySlotState(3, Potion, 10),
                    new InventorySlotState(4, Blade, 1),
                    new InventorySlotState(5, Blade, 1),
                    new InventorySlotState(6, Blade, 1),
                ],
            },
            record.ContentRevision,
            record.UpdatedAt,
            record.LastSeenAt
        );

    private static InventoryState Bag(CharacterRecord record) =>
        record.State.Inventory.Aggregate(InventoryState.Empty, static (bag, slot) =>
            bag.WithSlot(slot.Slot, new ItemStack(slot.Item, slot.Amount))
        );

    private static long Total(in InventoryState bag, ContentId<ItemDefinition> item)
    {
        long total = 0;
        for (var slot = 0; slot < InventoryState.Capacity; slot++)
        {
            var stack = bag.GetSlot(slot);
            total += stack.Item.Equals(item) ? stack.Amount : 0;
        }

        return total;
    }

    private static ContentSnapshot Content()
    {
        static ItemDefinition Item(ContentId<ItemDefinition> id, ItemKind kind, int stack) =>
            new()
            {
                Id = id,
                Name = new LocalizationKey("item." + id.Value.ToString("N")),
                Icon = new AssetId(id.Value),
                Kind = kind,
                Stackable = stack > 1,
                MaxStack = stack,
                Price = 1,
            };

        return new ContentSnapshot(
            TestData.Revision,
            ContentSchemaVersion.Current,
            new DefinitionSet(
                DefinitionCatalog<ClassDefinition>.Empty,
                new DefinitionCatalog<ItemDefinition>([
                    Item(Coin, ItemKind.Currency, 999),
                    Item(Potion, ItemKind.Consumable, 10),
                    Item(Blade, ItemKind.Material, 1),
                ]),
                DefinitionCatalog<NpcDefinition>.Empty,
                DefinitionCatalog<ShopDefinition>.Empty,
                DefinitionCatalog<TilesetDefinition>.Empty
            ),
            MapCatalog.Empty,
            AssetCatalog.Empty,
            GameRules.Default,
            LocalizationSet.Empty
        );
    }
}
