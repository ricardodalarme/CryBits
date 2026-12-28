using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.GroundItems;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Persistence.Models;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Saving;
using static CryBits.Server.Tests.Saving.PendingReturnKit;

namespace CryBits.Server.Tests.Saving;

/// <summary>Proves a dropped stack nobody picks up is given back exactly once, whatever ends the server.</summary>
public sealed class PendingReturnTests
{
    private readonly CharacterRecord _owner = TestData.Character();
    private readonly EntityKey _key = PersistenceTestKit.Key;
    private readonly EntityKey _ground = new(Guid.CreateVersion7());
    private readonly RecordingWorker _worker = new();
    private readonly TickCharacterPersistence _persistence;
    private long _tick = 1;

    public PendingReturnTests()
    {
        _persistence = new TickCharacterPersistence(_worker, new TickRate(30));
        _persistence.Roster.BindCharacter(_key, _owner);
        _persistence.BeginTick(new Tick(_tick));
    }

    [Fact]
    public void A_kill_after_a_drop_gives_the_stack_back_once()
    {
        Drop();
        var saved = Save(_owner);
        Assert.Equal(Total(_owner) - 1, Total(saved));

        var returned = EnterAgain(saved, _key);
        Assert.Equal(Total(_owner), Total(returned));
        Assert.Equal(Total(_owner), Total(EnterAgain(returned, _key)));

        // Until that record is stored the old one stands, and returning from it again adds nothing extra.
        Assert.Equal(Total(_owner), Total(EnterAgain(saved, _key)));
    }

    /// <summary>The host projects a tick's snapshot before it commits that tick's drop.</summary>
    [Fact]
    public void The_save_of_the_tick_that_dropped_lists_the_stack()
    {
        _persistence.BeginZoneEffects(_owner.State.Zone);
        var afterDrop = Drop();
        var snapshot = PersistenceTestKit.Snapshot(tick: _tick, inventoryOverride: afterDrop);
        Assert.True(_persistence.TryEnqueue(in snapshot));
        _persistence.PrepareZoneEffects();
        _persistence.CommitZoneEffects();
        _ = _persistence.Pump(new Tick(_tick += 600));

        var saved = _worker.Saved[^1];
        Assert.Equal(Total(_owner) - 1, Total(saved));
        Assert.Equal(Total(_owner), Total(EnterAgain(saved, _key)));
    }

    /// <summary>A joint save must not keep an item in a content-defined slot the same tick emptied.</summary>
    [Fact]
    public void A_pickup_in_the_tick_of_an_unequip_saves_the_slot_empty()
    {
        var dropper = TestData.Character(name: "Dropper", characterId: Guid.CreateVersion7());
        var dropperKey = new EntityKey(dropper.Id);
        var ring = _owner.State.Inventory[0].Item;
        _ = _persistence.Roster.UnbindCharacter(_key);
        _persistence.Roster.BindCharacter(
            _key,
            _owner with
            {
                State = _owner.State with { CustomEquipment = [new CustomEquipmentSlotState("ring", 0, ring)] },
            }
        );
        _persistence.Roster.BindCharacter(dropperKey, dropper);
        var afterDrop = InventoryState.Empty;
        var drop = new ItemDropCustody(_owner.State.Zone, _ground, dropperKey, 0, ring, 1, new Tick(_tick), afterDrop);
        Assert.True(_persistence.Ledger.TryRecordDrop(in drop));

        _persistence.BeginZoneEffects(_owner.State.Zone);
        var bag = InventoryState.Empty.WithSlot(0, new ItemStack(ring, 2));
        var pickup = new ItemPickupCustody(_owner.State.Zone, _ground, _key, new Tick(++_tick), bag);
        Assert.True(_persistence.Ledger.TryRecordPickup(in pickup));
        var snapshot = PersistenceTestKit.Snapshot(
            tick: _tick,
            inventoryOverride: bag,
            customEquipment: [new Gameplay.Shared.Equipment.EquipmentSaveSlot("ring", 0, default)]
        );
        Assert.True(_persistence.TryEnqueue(in snapshot));
        _persistence.PrepareZoneEffects();
        _persistence.CommitZoneEffects();

        Assert.Empty(Assert.Single(_worker.Joint, record => record.Id == _owner.Id).State.CustomEquipment);
    }

    /// <summary>A trade in the same tick as another player's pickup must not restore the picked-up return.</summary>
    [Fact]
    public void A_pickup_and_trade_in_the_same_tick_do_not_duplicate_the_stack()
    {
        var picker = TestData.Character(name: "Picker", characterId: Guid.CreateVersion7());
        var partner = TestData.Character(name: "Partner", characterId: Guid.CreateVersion7());
        var pickerKey = new EntityKey(picker.Id);
        var partnerKey = new EntityKey(partner.Id);
        _persistence.Roster.BindCharacter(pickerKey, picker);
        _persistence.Roster.BindCharacter(partnerKey, partner);
        var afterDrop = Drop();

        _persistence.BeginZoneEffects(_owner.State.Zone);
        var pickup = new ItemPickupCustody(_owner.State.Zone, _ground, pickerKey, new Tick(++_tick), afterDrop);
        Assert.True(_persistence.Ledger.TryRecordPickup(in pickup));
        var trade = new TradeJournalEntry(
            new TradeId(1),
            new Tick(_tick),
            _key,
            partnerKey,
            afterDrop,
            InventoryState.Empty
        );
        Assert.True(_persistence.Trades.TryRecord(in trade));
        _persistence.PrepareZoneEffects();
        _persistence.CommitZoneEffects();

        var stored = _worker.Joint.Last(record => record.Id == _owner.Id);
        Assert.Equal(Total(_owner) - 1, Total(stored));
        Assert.Equal(Total(stored), Total(EnterAgain(stored, _key)));
    }

    /// <summary>A trade in the same tick as a drop must keep the new pending return in the joint save.</summary>
    [Fact]
    public void A_drop_and_trade_in_the_same_tick_keep_the_dropped_stack_pending()
    {
        var partner = TestData.Character(name: "Partner", characterId: Guid.CreateVersion7());
        var partnerKey = new EntityKey(partner.Id);
        _persistence.Roster.BindCharacter(partnerKey, partner);

        _persistence.BeginZoneEffects(_owner.State.Zone);
        var afterDrop = Drop();
        var trade = new TradeJournalEntry(
            new TradeId(1),
            new Tick(_tick),
            _key,
            partnerKey,
            afterDrop,
            InventoryState.Empty
        );
        Assert.True(_persistence.Trades.TryRecord(in trade));
        _persistence.PrepareZoneEffects();
        _persistence.CommitZoneEffects();

        var stored = Assert.Single(_worker.Joint, record => record.Id == _owner.Id);
        Assert.Equal(Total(_owner) - 1, Total(stored));
        Assert.Equal(Total(_owner), Total(EnterAgain(stored, _key)));
    }

    /// <summary>A trade joint save must not keep an item in a content-defined slot the same tick emptied.</summary>
    [Fact]
    public void A_trade_in_the_tick_of_an_unequip_saves_the_slot_empty()
    {
        var partner = TestData.Character(name: "Partner", characterId: Guid.CreateVersion7());
        var partnerKey = new EntityKey(partner.Id);
        var ring = _owner.State.Inventory[0].Item;
        _ = _persistence.Roster.UnbindCharacter(_key);
        _persistence.Roster.BindCharacter(
            _key,
            _owner with
            {
                State = _owner.State with { CustomEquipment = [new CustomEquipmentSlotState("ring", 0, ring)] },
            }
        );
        _persistence.Roster.BindCharacter(partnerKey, partner);

        _persistence.BeginZoneEffects(_owner.State.Zone);
        var bag = InventoryState.Empty.WithSlot(0, new ItemStack(ring, 2));
        var trade = new TradeJournalEntry(
            new TradeId(1),
            new Tick(++_tick),
            _key,
            partnerKey,
            bag,
            InventoryState.Empty
        );
        Assert.True(_persistence.Trades.TryRecord(in trade));
        var snapshot = PersistenceTestKit.Snapshot(
            tick: _tick,
            inventoryOverride: bag,
            customEquipment: [new Gameplay.Shared.Equipment.EquipmentSaveSlot("ring", 0, default)]
        );
        Assert.True(_persistence.TryEnqueue(in snapshot));
        _persistence.PrepareZoneEffects();
        _persistence.CommitZoneEffects();

        Assert.Empty(Assert.Single(_worker.Joint, record => record.Id == _owner.Id).State.CustomEquipment);
    }

    [Fact]
    public void A_stack_still_on_the_ground_is_not_given_back()
    {
        Drop();
        var saved = Save(_owner);

        var spawn = TestSpawns.Spawn(saved, _key);

        Assert.Equal(Total(saved), Total(_persistence.Ledger.ReturnPending(spawn).Record));
    }

    [Fact]
    public void A_stack_another_player_picked_up_is_not_given_back()
    {
        var picker = TestData.Character(name: "Picker", characterId: Guid.CreateVersion7());
        var pickerKey = new EntityKey(picker.Id);
        _persistence.Roster.BindCharacter(pickerKey, picker);
        var afterDrop = Drop();
        var loadedBeforeThePickup = Save(_owner);

        var pickup = new ItemPickupCustody(_owner.State.Zone, _ground, pickerKey, new Tick(++_tick), afterDrop);
        Assert.True(_persistence.Ledger.TryRecordPickup(in pickup));

        var stored = Assert.Single(_worker.Joint, record => record.Id == _owner.Id);
        Assert.Equal(Total(stored), Total(EnterAgain(stored, _key)));

        // A session that loaded its record just before the pickup must not get the stack either.
        var spawn = TestSpawns.Spawn(loadedBeforeThePickup, _key);
        Assert.Equal(Total(stored), Total(_persistence.Ledger.ReturnPending(spawn).Record));
    }

    [Fact]
    public void A_full_bag_keeps_the_stack_pending_until_there_is_room()
    {
        Drop();
        var saved = Save(_owner);
        var filler = new ContentId<Content.Definitions.ItemDefinition>(Guid.CreateVersion7());
        var full = saved with
        {
            State = saved.State with
            {
                Inventory =
                [
                    .. Enumerable
                        .Range(0, InventorySlotState.Capacity)
                        .Select(slot => new InventorySlotState(slot, filler, 1)),
                ],
            },
        };

        var stillFull = EnterAgain(full, _key);
        Assert.Equal(Total(full), Total(stillFull));

        var roomy = stillFull with
        {
            State = stillFull.State with { Inventory = [.. stillFull.State.Inventory.Skip(1)] },
        };
        Assert.Equal(Total(roomy) + 1, Total(EnterAgain(roomy, _key)));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(int.MaxValue)]
    public void A_full_bag_of_maxed_stacks_keeps_the_return_pending_without_overfill_or_overflow(int maxStack)
    {
        var item = _owner.State.Inventory[0].Item;
        var afterDrop = InventoryState.Empty.WithSlot(0, new ItemStack(item, _owner.State.Inventory[0].Amount - 1));
        var drop = new ItemDropCustody(_owner.State.Zone, _ground, _key, 0, item, 1, new Tick(_tick), afterDrop)
        {
            MaxStack = maxStack,
        };
        Assert.True(_persistence.Ledger.TryRecordDrop(in drop));
        var saved = Save(_owner);

        var full = saved with
        {
            State = saved.State with
            {
                Inventory =
                [
                    .. Enumerable
                        .Range(0, InventorySlotState.Capacity)
                        .Select(slot => new InventorySlotState(slot, item, maxStack)),
                ],
            },
        };

        var stillFull = EnterAgain(full, _key);
        Assert.Equal(InventorySlotState.Capacity, stillFull.State.Inventory.Length);
        Assert.All(stillFull.State.Inventory, slot => Assert.Equal(maxStack, slot.Amount));

        var roomy = stillFull with
        {
            State = stillFull.State with { Inventory = [.. stillFull.State.Inventory.Skip(1)] },
        };
        var returned = EnterAgain(roomy, _key);
        Assert.Equal(InventorySlotState.Capacity, returned.State.Inventory.Length);
        Assert.Contains(returned.State.Inventory, slot => slot.Amount == 1);
    }

    [Fact]
    public void An_expired_stack_is_not_given_back()
    {
        Drop();
        _ = Save(_owner);

        _persistence.Ledger.DiscardGround(_owner.State.Zone, _ground);
        _ = _persistence.Pump(new Tick(_tick += 600));

        var stored = _worker.Saved[^1];
        Assert.Equal(Total(stored), Total(EnterAgain(stored, _key)));
    }

    [Fact]
    public void Many_drops_of_one_item_keep_one_line_and_each_pickup_or_expiry_takes_its_share()
    {
        var item = _owner.State.Inventory[0].Item;
        var held = _owner.State.Inventory[0].Amount;
        var grounds = Enumerable.Range(0, 3).Select(_ => new EntityKey(Guid.CreateVersion7())).ToArray();
        for (var index = 0; index < grounds.Length; index++)
        {
            var left = InventoryState.Empty.WithSlot(0, new ItemStack(item, held - index - 1));
            var drop = new ItemDropCustody(_owner.State.Zone, grounds[index], _key, 0, item, 1, new Tick(_tick), left);
            Assert.True(_persistence.Ledger.TryRecordDrop(in drop));
        }

        var saved = Save(_owner);
        Assert.Equal(3, Assert.Single(PendingAmounts(saved)));

        _persistence.Ledger.DiscardGround(_owner.State.Zone, grounds[0]);
        _ = _persistence.Pump(new Tick(_tick += 600));
        Assert.Equal(2, Assert.Single(PendingAmounts(_worker.Saved[^1])));

        // Two still lie on the ground: they are not given back while they do.
        var spawn = TestSpawns.Spawn(_worker.Saved[^1], _key);
        Assert.Equal(Total(_worker.Saved[^1]), Total(_persistence.Ledger.ReturnPending(spawn).Record));

        // After a restart nothing lies on the ground, so both come back.
        Assert.Equal(Total(_worker.Saved[^1]) + 2, Total(EnterAgain(_worker.Saved[^1], _key)));
    }

    [Fact]
    public void An_expiry_after_the_owner_left_does_not_keep_the_character_in_memory()
    {
        Drop();
        Assert.True(_persistence.Roster.UnbindCharacter(_key));
        var listing = Save(_owner);
        Assert.Single(PendingAmounts(listing));

        _persistence.Ledger.DiscardGround(_owner.State.Zone, _ground);
        _ = _persistence.Pump(new Tick(_tick += 600));

        // A retained entry would still overrule the old record from memory; a pruned one takes it as given.
        var spawn = TestSpawns.Spawn(listing, _key);
        Assert.Equal(Total(listing) + 1, Total(_persistence.Ledger.ReturnPending(spawn).Record));
    }

    /// <summary>The amount on each line of the list of dropped stacks in a record.</summary>
    private static int[] PendingAmounts(CharacterRecord record) =>
        [.. record.State.Owed.Select(static owed => owed.Amount)];

    private InventoryState Drop()
    {
        var item = _owner.State.Inventory[0].Item;
        var afterDrop = InventoryState.Empty.WithSlot(0, new ItemStack(item, _owner.State.Inventory[0].Amount - 1));
        var drop = new ItemDropCustody(_owner.State.Zone, _ground, _key, 0, item, 1, new Tick(_tick), afterDrop)
        {
            MaxStack = 100,
        };
        Assert.True(_persistence.Ledger.TryRecordDrop(in drop));
        return afterDrop;
    }

    private CharacterRecord Save(CharacterRecord loaded)
    {
        var spawn = TestSpawns.Spawn(loaded, _key);
        Assert.True(_persistence.RequestSave(new SessionCharacter(spawn), CharacterSavePriority.Disconnect));
        _ = _persistence.Pump(new Tick(++_tick));
        return _worker.Saved[^1];
    }

    private sealed class RecordingWorker : ICharacterPersistenceWorker
    {
        public List<CharacterRecord> Saved { get; } = [];

        public List<CharacterRecord> Joint { get; } = [];

        public int SavedCount => Saved.Count;

        public int FailedCount => 0;

        public Task RunAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public bool TryEnqueue(CharacterRecord record, bool disconnectPriority)
        {
            Saved.Add(record);
            return true;
        }

        public bool HasPending(Guid characterId) => false;

        public bool CanEnqueueTrades(int count) => true;

        public bool TryEnqueueJointSave(
            CharacterRecord first,
            CharacterRecord second,
            string changeType,
            string changeJson,
            Guid changeId,
            System.Collections.Immutable.ImmutableArray<ItemHistoryRecord> history = default
        )
        {
            Joint.Add(first);
            Joint.Add(second);
            return true;
        }

        public bool IsJointSavePending(Guid changeId) => false;

        public Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }
}
