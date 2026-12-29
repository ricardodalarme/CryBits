using System.Buffers;
using CryBits.Client.Content;
using CryBits.Client.Hotbar;
using CryBits.Client.Interface;
using CryBits.Client.Inventory;
using CryBits.Client.Items;
using CryBits.Client.Progression;
using CryBits.Client.Replication;
using CryBits.Client.Session;
using CryBits.Client.Shops;
using CryBits.Client.Startup;
using CryBits.Client.Tests.Replication;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Modules.Wire;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;
using CryBits.Testing;

namespace CryBits.Client.Tests.Screens.Inventory;

public sealed class ItemGridScreenTests
{
    private static readonly EntityKey Local = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));

    [Fact]
    public async Task A_content_defined_vital_bar_binding_reads_the_replicated_pool()
    {
        await using var fixture = await ScreenFixture.StartAsync(
            InventorySlots(),
            customVitals: CustomVitalsBody(0, 50, 100)
        );

        Assert.True(fixture.Screens.Bindings.TryGetPercent("vital.stamina.percent", out var percent));
        Assert.Equal(50, percent());
        Assert.True(fixture.Screens.Bindings.TryGetValue("vital.stamina.value", out var text));
        Assert.Contains("Stamina 50/100", text(), StringComparison.Ordinal);
        Assert.True(fixture.Screens.Bindings.TryGetFlag("vital.stamina.visible", out var visible));
        Assert.True(visible());
    }

    [Fact]
    public async Task Category_filter_cycles_and_keeps_only_matching_inventory_items()
    {
        await using var fixture = await ScreenFixture.StartAsync(
            InventorySlots((0, ClientContentFixture.Sword.Value, 1), (1, ClientContentFixture.Potion.Value, 2))
        );

        Assert.True(fixture.Screens.Bindings.TryGetAction("rpg.inventory_filter_next", out var next));
        next();

        var rows = fixture.Screens.Bindings.Lists[InventoryWindow.InventoryGrid]();
        Assert.False(rows[0].Slot!.IsEmpty);
        Assert.True(rows[1].Slot!.IsEmpty);
        Assert.Equal("Weapon", fixture.Screens.Bindings.Values["inventory.filter"]());

        next();
        rows = fixture.Screens.Bindings.Lists[InventoryWindow.InventoryGrid]();
        Assert.False(rows[1].Slot!.IsEmpty);
        Assert.Equal("All", fixture.Screens.Bindings.Values["inventory.filter"]());
    }

    [Fact]
    public async Task A_content_rarity_colours_the_item_slot_and_tooltip()
    {
        await using var fixture = await ScreenFixture.StartAsync(
            InventorySlots((0, ClientContentFixture.Sword.Value, 1))
        );

        var slot = fixture.Screens.Bindings.Lists[InventoryWindow.InventoryGrid]()[0].Slot!;
        Assert.Equal(ItemRarity.Rare, slot.Rarity);
        Assert.Equal(new LookTint(110, 170, 255), slot.Accent);
    }

    [Fact]
    public async Task Dragging_inventory_item_to_another_slot_sends_a_move_and_waits()
    {
        await using var fixture = await ScreenFixture.StartAsync(
            InventorySlots((0, ClientContentFixture.Potion.Value, 5))
        );

        var dropped = fixture
            .Screens.Get<ItemGrids>()
            .Apply(new ItemGridDrop(InventoryWindow.InventoryGrid, 0, InventoryWindow.InventoryGrid, 1, Split: false));

        Assert.True(dropped);
        var frame = await fixture.SingleSentAsync<MoveItem>();
        var decoded = frame.Payload;
        var move = ModuleFrames.ReadCommand<MoveItem>(decoded);
        Assert.Equal(0, move.FromSlot);
        Assert.Equal(1, move.ToSlot);
        Assert.Equal(5, move.Amount);
        Assert.True(fixture.Screens.Bindings.Flags["inventory.waiting"]());
        Assert.Contains("Waiting", fixture.Screens.Bindings.Values["inventory.status"](), StringComparison.Ordinal);

        var second = fixture
            .Screens.Get<ItemGrids>()
            .Apply(new ItemGridDrop(InventoryWindow.InventoryGrid, 0, InventoryWindow.InventoryGrid, 2, Split: false));
        Assert.False(second);

        await fixture.EnqueueSnapshotAsync(
            SnapshotFactory.Update(
                7,
                ReplicaComponentMask.Inventory([(null, 0), (ClientContentFixture.Potion.Value, 5)])
            ),
            () => fixture.Screens.Player?.Inventory?[0].IsEmpty == true
        );
        Assert.False(fixture.Screens.Bindings.Flags["inventory.waiting"]());
    }

    [Fact]
    public async Task Shift_dragging_splits_a_stack_in_half_and_a_single_item_moves_whole()
    {
        await using var fixture = await ScreenFixture.StartAsync(
            InventorySlots((0, ClientContentFixture.Potion.Value, 5))
        );

        Assert.True(
            fixture
                .Screens.Get<ItemGrids>()
                .Apply(
                    new ItemGridDrop(InventoryWindow.InventoryGrid, 0, InventoryWindow.InventoryGrid, 1, Split: true)
                )
        );
        var split = await fixture.SingleSentAsync<MoveItem>();
        var decoded = split.Payload;
        Assert.Equal(2, ModuleFrames.ReadCommand<MoveItem>(decoded).Amount);

        await using var single = await ScreenFixture.StartAsync(
            InventorySlots((0, ClientContentFixture.Potion.Value, 1))
        );
        Assert.True(
            single
                .Screens.Get<ItemGrids>()
                .Apply(
                    new ItemGridDrop(InventoryWindow.InventoryGrid, 0, InventoryWindow.InventoryGrid, 1, Split: true)
                )
        );
        var whole = await single.SingleSentAsync<MoveItem>();
        var decodedWhole = whole.Payload;
        Assert.Equal(1, ModuleFrames.ReadCommand<MoveItem>(decodedWhole).Amount);
    }

    [Fact]
    public async Task Dragging_a_weapon_to_the_weapon_slot_equips_it_and_a_potion_is_refused_there()
    {
        await using var fixture = await ScreenFixture.StartAsync(
            InventorySlots((0, ClientContentFixture.Sword.Value, 1), (1, ClientContentFixture.Potion.Value, 3))
        );

        Assert.False(
            fixture
                .Screens.Get<ItemGrids>()
                .Apply(
                    new ItemGridDrop(
                        InventoryWindow.InventoryGrid,
                        1,
                        WornItems.EquipmentGrid,
                        (int)EquipmentSlot.Weapon,
                        Split: false
                    )
                )
        );
        Assert.Equal(0, fixture.Connection.Sends.Count(frame => ModuleFrames.IsCommand<EquipItem>(frame.Payload)));
        Assert.Contains(
            "does not fit",
            fixture.Screens.Bindings.Values["equipment.status"](),
            StringComparison.Ordinal
        );

        Assert.True(
            fixture
                .Screens.Get<ItemGrids>()
                .Apply(
                    new ItemGridDrop(
                        InventoryWindow.InventoryGrid,
                        0,
                        WornItems.EquipmentGrid,
                        (int)EquipmentSlot.Weapon,
                        Split: false
                    )
                )
        );
        var frame = await fixture.SingleSentAsync<EquipItem>();
        var decoded = frame.Payload;
        Assert.Equal(0, ModuleFrames.ReadCommand<EquipItem>(decoded).InventorySlot);
        Assert.True(fixture.Screens.Bindings.Flags["inventory.waiting"]());
        Assert.True(fixture.Screens.Bindings.Flags["equipment.waiting"]());
    }

    [Fact]
    public async Task Dragging_worn_equipment_to_the_bag_takes_it_off()
    {
        await using var fixture = await ScreenFixture.StartAsync(
            InventorySlots(),
            EquipmentSlots((0, ClientContentFixture.Sword.Value, 1))
        );

        Assert.True(
            fixture
                .Screens.Get<ItemGrids>()
                .Apply(new ItemGridDrop(WornItems.EquipmentGrid, 0, InventoryWindow.InventoryGrid, 0, Split: false))
        );
        var frame = await fixture.SingleSentAsync<UnequipItem>();
        var decoded = frame.Payload;
        Assert.Equal(EquipmentSlot.Weapon, ModuleFrames.ReadCommand<UnequipItem>(decoded).Slot);
        Assert.True(fixture.Screens.Bindings.Flags["equipment.waiting"]());
    }

    [Fact]
    public async Task Dragging_a_known_spell_to_the_hotbar_binds_it()
    {
        await using var fixture = await ScreenFixture.StartAsync(InventorySlots());
        await fixture.EnqueueSnapshotAsync(
            SnapshotFactory.Update(7, ReplicaComponentMask.Spellbook(ClientContentFixture.Firebolt.Value)),
            () => fixture.Screens.Player?.Get<Spellbook>().Known.Length == 1
        );

        fixture.Screens.Bindings.GridDrops[ItemGridNames.Spells](
            new ItemGridDrop(ItemGridNames.Spells, 0, HotbarWindow.HotbarGrid, 3, Split: false)
        );

        var bind = ReadBindSpell(await fixture.SingleSentAsync<BindSpell>());
        Assert.Equal((3, ClientContentFixture.Firebolt.Value), (bind.HotbarSlot, bind.Spell.Value));
    }

    [Fact]
    public async Task An_interrupted_spell_from_the_spells_module_is_told_in_the_chat()
    {
        await using var fixture = await ScreenFixture.StartAsync(InventorySlots());
        var model = new GameBuilder().Add<RpgShared>().Build();
        var fact = new SpellEvent(
            new EntityHandle(7, 1),
            EntityHandle.None,
            ClientContentFixture.Firebolt,
            SpellEventKind.Interrupted,
            new Tick(101)
        );
        var payload = new ArrayBufferWriter<byte>(64);
        Assert.True(
            MessageRegistry.TryWrite(
                MessageIds.ModuleEvent,
                new ModuleEvent(
                    model.Events.NumberOf<SpellEvent>(),
                    0,
                    ModuleEventAudience.Zone,
                    101,
                    WireContract.ToBytes(in fact)
                ),
                payload
            )
        );

        fixture.Connection.EnqueueRaw(
            ChannelKind.Control,
            MessageIds.ModuleEvent,
            MessageChannel.Control,
            payload.WrittenSpan.ToArray()
        );

        await fixture.WaitUntilAsync(
            () => fixture.Screens.Bindings.Values["chat.log"]().Contains("interrupted", StringComparison.Ordinal),
            "the interrupted spell was never told"
        );
    }

    [Fact]
    public async Task Dragging_one_hotbar_button_onto_another_swaps_them()
    {
        await using var fixture = await ScreenFixture.StartAsync(
            InventorySlots((4, ClientContentFixture.Potion.Value, 3)),
            hotbar:
            [
                (0, ClientContentFixture.Potion.Value, SlotType.Inventory),
                (1, ClientContentFixture.Firebolt.Value, SlotType.Spell),
            ]
        );

        Assert.True(
            fixture
                .Screens.Get<ItemGrids>()
                .Apply(new ItemGridDrop(HotbarWindow.HotbarGrid, 0, HotbarWindow.HotbarGrid, 1, Split: false))
        );

        var item = await fixture.SingleSentAsync<BindHotbar>();
        var spell = await fixture.SingleSentAsync<BindSpell>();
        var first = item.Payload;
        var toSecond = ModuleFrames.ReadCommand<BindHotbar>(first);
        Assert.Equal((1, 4), (toSecond.HotbarSlot, toSecond.InventorySlot));
        Assert.Equal(0, ReadBindSpell(spell).HotbarSlot);
    }

    [Fact]
    public async Task Dragging_a_bag_item_to_the_hotbar_binds_it_and_clicking_clears_it()
    {
        await using var fixture = await ScreenFixture.StartAsync(
            InventorySlots((0, ClientContentFixture.Potion.Value, 3))
        );

        Assert.Equal(HotbarState.Capacity, fixture.Screens.Bindings.Lists[HotbarWindow.HotbarGrid]().Count);
        Assert.True(
            fixture
                .Screens.Get<ItemGrids>()
                .Apply(new ItemGridDrop(InventoryWindow.InventoryGrid, 0, HotbarWindow.HotbarGrid, 2, Split: false))
        );
        var bind = await fixture.SingleSentAsync<BindHotbar>();
        var decoded = bind.Payload;
        var hotbar = ModuleFrames.ReadCommand<BindHotbar>(decoded);
        Assert.Equal(2, hotbar.HotbarSlot);
        Assert.Equal(0, hotbar.InventorySlot);
        Assert.True(fixture.Screens.Bindings.Flags["hotbar.waiting"]());
        Assert.NotEqual(string.Empty, fixture.Screens.Bindings.Lists[HotbarWindow.HotbarGrid]()[2].Text);

        await fixture.EnqueueSnapshotAsync(
            SnapshotFactory.Update(
                7,
                ReplicaComponentMask.Hotbar((2, ClientContentFixture.Potion.Value, SlotType.Inventory))
            ),
            () => fixture.Screens.Player?.Hotbar is { } view && !view[2].IsEmpty
        );
        Assert.False(fixture.Screens.Bindings.Flags["hotbar.waiting"]());
        Assert.Equal("Potion", fixture.Screens.Bindings.Lists[HotbarWindow.HotbarGrid]()[2].Text);

        fixture.Screens.Bindings.Lists[HotbarWindow.HotbarGrid]()[2].Activate();
        var clear = await fixture.SingleSentAsync<BindHotbar>(skip: 1);
        var decodedClear = clear.Payload;
        Assert.Equal(BindHotbar.Clear, ModuleFrames.ReadCommand<BindHotbar>(decodedClear).InventorySlot);
        Assert.True(fixture.Screens.Bindings.Flags["hotbar.waiting"]());

        await fixture.EnqueueSnapshotAsync(SnapshotFactory.Update(7, ReplicaComponentMask.Hotbar()), () =>
            fixture.Screens.Player?.Hotbar is { } bar && bar.All(slot => slot.IsEmpty)
        );
        Assert.False(fixture.Screens.Bindings.Flags["hotbar.waiting"]());
        Assert.Equal(string.Empty, fixture.Screens.Bindings.Lists[HotbarWindow.HotbarGrid]()[2].Text);
    }

    [Fact]
    public async Task A_bound_hotbar_slot_survives_reconnecting_and_logging_in_again()
    {
        var inventory = InventorySlots((0, ClientContentFixture.Potion.Value, 3));
        (int Index, Guid Item, SlotType Type)[] hotbar = [(2, ClientContentFixture.Potion.Value, SlotType.Inventory)];
        await using var fixture = await ScreenFixture.StartAsync(inventory, hotbar: hotbar);
        Assert.Equal("Potion", fixture.Screens.Bindings.Lists[HotbarWindow.HotbarGrid]()[2].Text);

        // The server persists the binding; a new login receives it in the keyframe snapshot.
        await fixture.RejoinAsync(inventory, hotbar);
        Assert.Equal("Potion", fixture.Screens.Bindings.Lists[HotbarWindow.HotbarGrid]()[2].Text);
        Assert.Equal(string.Empty, fixture.Screens.Bindings.Lists[HotbarWindow.HotbarGrid]()[0].Text);
    }

    [Fact]
    public async Task Dragging_worn_equipment_to_the_hotbar_is_refused_until_the_wire_carries_the_slot_kind()
    {
        await using var fixture = await ScreenFixture.StartAsync(
            InventorySlots(),
            EquipmentSlots((0, ClientContentFixture.Sword.Value, 1))
        );

        Assert.False(
            fixture
                .Screens.Get<ItemGrids>()
                .Apply(new ItemGridDrop(WornItems.EquipmentGrid, 0, HotbarWindow.HotbarGrid, 1, Split: false))
        );
        Assert.DoesNotContain(fixture.Connection.Sends, frame => ModuleFrames.IsCommand<BindHotbar>(frame.Payload));
        Assert.Contains("Only bag items", fixture.Screens.Bindings.Values["hotbar.status"](), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Using_a_hotbar_slot_sends_use_hotbar_and_waits_for_the_server()
    {
        await using var fixture = await ScreenFixture.StartAsync(
            InventorySlots((0, ClientContentFixture.Potion.Value, 3)),
            hotbar: [(2, ClientContentFixture.Potion.Value, SlotType.Inventory)]
        );

        Assert.True(fixture.Screens.Get<HotbarWindow>().UseHotbar(2));
        var use = await fixture.SingleSentAsync<UseHotbar>();
        var decoded = use.Payload;
        Assert.Equal(2, ModuleFrames.ReadCommand<UseHotbar>(decoded).HotbarSlot);
        Assert.True(fixture.Screens.Bindings.Flags["hotbar.waiting"]());
        Assert.Contains("Waiting", fixture.Screens.Bindings.Values["hotbar.status"](), StringComparison.Ordinal);

        await fixture.EnqueueSnapshotAsync(
            SnapshotFactory.Update(7, ReplicaComponentMask.Inventory([(ClientContentFixture.Potion.Value, 2)])),
            () => fixture.Screens.Player?.Inventory?[0].Amount == 2
        );
        Assert.False(fixture.Screens.Bindings.Flags["hotbar.waiting"]());

        Assert.False(fixture.Screens.Get<HotbarWindow>().UseHotbar(5));
        Assert.Single(fixture.Connection.Sends, frame => ModuleFrames.IsCommand<UseHotbar>(frame.Payload));
        Assert.Contains("empty", fixture.Screens.Bindings.Values["hotbar.status"](), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_hotbar_use_shows_the_reason_and_stops_waiting()
    {
        await using var fixture = await ScreenFixture.StartAsync(
            InventorySlots((0, ClientContentFixture.Potion.Value, 3)),
            hotbar: [(2, ClientContentFixture.Potion.Value, SlotType.Inventory)]
        );

        Assert.True(fixture.Screens.Get<HotbarWindow>().UseHotbar(2));
        Assert.True(fixture.Screens.Bindings.Flags["hotbar.waiting"]());
        fixture.EnqueueRejection(CommandRejectionReason.InvalidState);
        await fixture.WaitUntilAsync(
            () => !fixture.Screens.Bindings.Flags["hotbar.waiting"](),
            "the refused hotbar use never ended the waiting state"
        );

        Assert.Contains("cannot do that", fixture.Screens.Bindings.Values["hotbar.status"](), StringComparison.Ordinal);
        Assert.Contains("cannot do that", fixture.Screens.Bindings.Values["chat.log"](), StringComparison.Ordinal);
        Assert.Equal(3, fixture.Screens.Player!.Inventory![0].Amount);
    }

    [Fact]
    public async Task Gamepad_hotbar_selection_cycles_and_uses_the_selected_slot()
    {
        await using var fixture = await ScreenFixture.StartAsync(
            InventorySlots((0, ClientContentFixture.Potion.Value, 3)),
            hotbar: [(9, ClientContentFixture.Potion.Value, SlotType.Inventory)]
        );

        Assert.Equal(0, fixture.Screens.Get<HotbarWindow>().SelectedHotbar);
        fixture.Screens.Get<HotbarWindow>().NextHotbar();
        Assert.Equal(1, fixture.Screens.Get<HotbarWindow>().SelectedHotbar);
        fixture.Screens.Get<HotbarWindow>().PreviousHotbar();
        fixture.Screens.Get<HotbarWindow>().PreviousHotbar();
        Assert.Equal(9, fixture.Screens.Get<HotbarWindow>().SelectedHotbar);

        Assert.True(fixture.Screens.Get<HotbarWindow>().UseHotbar(fixture.Screens.Get<HotbarWindow>().SelectedHotbar));
        var use = await fixture.SingleSentAsync<UseHotbar>();
        var decoded = use.Payload;
        Assert.Equal(9, ModuleFrames.ReadCommand<UseHotbar>(decoded).HotbarSlot);
    }

    [Fact]
    public async Task Shop_stock_buys_on_click_and_bag_drops_sell_to_the_shop()
    {
        await using var fixture = await ScreenFixture.StartAsync(
            InventorySlots((0, ClientContentFixture.Potion.Value, 2))
        );
        fixture.Screens.Get<ShopWindow>().Shop = ClientContentFixture.Shop;

        Assert.True(
            fixture
                .Screens.Get<ItemGrids>()
                .Apply(new ItemGridDrop(ShopWindow.ShopGrid, 0, InventoryWindow.InventoryGrid, 1, Split: false))
        );
        var buy = await fixture.SingleSentAsync<BuyItem>();
        var decodedBuy = buy.Payload;
        var buyMessage = ModuleFrames.ReadCommand<BuyItem>(decodedBuy);
        Assert.Equal(ClientContentFixture.Shop, buyMessage.Shop);
        Assert.Equal(ClientContentFixture.Potion, buyMessage.Item);

        await fixture.EnqueueSnapshotAsync(
            SnapshotFactory.Update(
                7,
                ReplicaComponentMask.Inventory([
                    (ClientContentFixture.Potion.Value, 2),
                    (ClientContentFixture.Potion.Value, 1),
                ])
            ),
            () => fixture.Screens.Player?.Inventory?[1].Amount == 1
        );

        Assert.True(
            fixture
                .Screens.Get<ItemGrids>()
                .Apply(new ItemGridDrop(InventoryWindow.InventoryGrid, 0, ShopWindow.ShopGrid, 0, Split: false))
        );
        var sell = await fixture.SingleSentAsync<SellItem>();
        var decodedSell = sell.Payload;
        Assert.Equal(ClientContentFixture.Potion, ModuleFrames.ReadCommand<SellItem>(decodedSell).Item);
    }

    [Fact]
    public async Task Clicking_a_bag_row_equips_and_an_equipment_row_takes_off()
    {
        await using var fixture = await ScreenFixture.StartAsync(
            InventorySlots((0, ClientContentFixture.Sword.Value, 1))
        );

        var sword = fixture.Screens.Bindings.Lists[InventoryWindow.InventoryGrid]()[0];
        Assert.NotNull(sword.Equip);
        Assert.NotNull(sword.Slot);
        Assert.False(sword.Slot.IsEmpty);
        sword.Activate();
        var equip = await fixture.SingleSentAsync<EquipItem>();
        var decodedEquip = equip.Payload;
        Assert.Equal(0, ModuleFrames.ReadCommand<EquipItem>(decodedEquip).InventorySlot);
        Assert.True(fixture.Screens.Bindings.Flags["inventory.waiting"]());

        await using var worn = await ScreenFixture.StartAsync(
            InventorySlots(),
            EquipmentSlots((0, ClientContentFixture.Sword.Value, 1))
        );
        worn.Screens.Bindings.Lists[WornItems.EquipmentGrid]()[0].Activate();
        var unequip = await worn.SingleSentAsync<UnequipItem>();
        var decodedUnequip = unequip.Payload;
        Assert.Equal(EquipmentSlot.Weapon, ModuleFrames.ReadCommand<UnequipItem>(decodedUnequip).Slot);
    }

    [Fact]
    public async Task A_server_refusal_returns_the_grid_to_idle_with_a_reason()
    {
        await using var fixture = await ScreenFixture.StartAsync(
            InventorySlots((0, ClientContentFixture.Potion.Value, 5))
        );

        Assert.True(
            fixture
                .Screens.Get<ItemGrids>()
                .Apply(
                    new ItemGridDrop(InventoryWindow.InventoryGrid, 0, InventoryWindow.InventoryGrid, 1, Split: false)
                )
        );
        Assert.True(fixture.Screens.Bindings.Flags["inventory.waiting"]());

        fixture.EnqueueRejection(CommandRejectionReason.ReservationConflict);
        await fixture.WaitUntilAsync(
            () => !fixture.Screens.Bindings.Flags["inventory.waiting"](),
            "the refused move never ended the waiting state"
        );

        Assert.Contains(
            "reserved by a trade",
            fixture.Screens.Bindings.Values["inventory.status"](),
            StringComparison.Ordinal
        );
        Assert.False(fixture.Screens.Player!.Inventory![0].IsEmpty);
        Assert.True(fixture.Screens.Player.Inventory[1].IsEmpty);
    }

    [Fact]
    public async Task A_refused_hotbar_binding_is_rolled_back()
    {
        await using var fixture = await ScreenFixture.StartAsync(
            InventorySlots((0, ClientContentFixture.Potion.Value, 3))
        );

        Assert.True(
            fixture
                .Screens.Get<ItemGrids>()
                .Apply(new ItemGridDrop(InventoryWindow.InventoryGrid, 0, HotbarWindow.HotbarGrid, 2, Split: false))
        );
        Assert.NotEqual(string.Empty, fixture.Screens.Bindings.Lists[HotbarWindow.HotbarGrid]()[2].Text);

        fixture.EnqueueRejection(CommandRejectionReason.InvalidState);
        await fixture.WaitUntilAsync(
            () => !fixture.Screens.Bindings.Flags["hotbar.waiting"](),
            "the refused binding never ended the waiting state"
        );

        Assert.Equal(string.Empty, fixture.Screens.Bindings.Lists[HotbarWindow.HotbarGrid]()[2].Text);
        Assert.Contains("cannot do that", fixture.Screens.Bindings.Values["hotbar.status"](), StringComparison.Ordinal);
    }

    [Fact]
    public void The_default_grid_bindings_are_known_to_the_screen_files()
    {
        var world = new ReplicaWorld();
        var screens = new ScreenList(
            HostTestKit.Session(HostTestKit.OnlineOptions()),
            new ClientRuntime(new ReplicaSynchronizer(world, ZoneId.Empty)),
            world,
            new ClientUiLocalPlayer(),
            ClientContentFixture.ItemSnapshot
        );

        Assert.True(screens.Bindings.Knows("ListName", InventoryWindow.InventoryGrid));
        Assert.True(screens.Bindings.Knows("ListName", WornItems.EquipmentGrid));
        Assert.True(screens.Bindings.Knows("ListName", HotbarWindow.HotbarGrid));
        Assert.True(screens.Bindings.Knows("ListName", ShopWindow.ShopGrid));
        Assert.True(screens.Bindings.Knows("ValueName", "inventory.status"));
        Assert.True(screens.Bindings.Knows("VisibleName", "inventory.waiting"));
        Assert.True(screens.Bindings.GridDrops.ContainsKey(InventoryWindow.InventoryGrid));
        Assert.True(screens.Bindings.GridWaiting.ContainsKey(ShopWindow.ShopGrid));
        Assert.Empty(screens.Bindings.Lists[WornItems.EquipmentGrid]());
    }

    private static (Guid? Item, int Amount)[] InventorySlots(params (int Index, Guid Item, int Amount)[] entries) =>
        Slots(InventoryState.Capacity, entries);

    private static (Guid? Item, int Amount)[] EquipmentSlots(params (int Index, Guid Item, int Amount)[] entries) =>
        Slots(EquipmentState.Capacity, entries);

    private static (Guid? Item, int Amount)[] Slots(int count, (int Index, Guid Item, int Amount)[] entries)
    {
        var slots = new (Guid? Item, int Amount)[count];
        foreach ((var index, var item, var amount) in entries)
        {
            slots[index] = (item, amount);
        }

        return slots;
    }

    private static byte[] CustomVitalsBody(int index, int current, int maximum)
    {
        var body = new byte[14 * 2 * sizeof(int)];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(index * sizeof(int)), current);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan((14 + index) * sizeof(int)), maximum);
        return body;
    }

    private sealed class ScreenFixture : IAsyncDisposable
    {
        private readonly ServerConnection _session;
        private readonly ScriptedConnectionFactory _factory;
        private uint _sequence = 1;

        private ScreenFixture(
            ScriptedConnectionFactory factory,
            FakeClientConnection connection,
            ServerConnection session,
            ReplicaWorld world,
            ClientRuntime runtime,
            ClientUiLocalPlayer player,
            ScreenList screens
        )
        {
            _factory = factory;
            Connection = connection;
            _session = session;
            World = world;
            Runtime = runtime;
            Player = player;
            Screens = screens;
        }

        public FakeClientConnection Connection { get; private set; }

        public ReplicaWorld World { get; }

        public ClientRuntime Runtime { get; }

        public ClientUiLocalPlayer Player { get; }

        public ScreenList Screens { get; }

        public static async Task<ScreenFixture> StartAsync(
            (Guid? Item, int Amount)[] inventory,
            (Guid? Item, int Amount)[]? equipment = null,
            (int Index, Guid Item, SlotType Type)[]? hotbar = null,
            byte[]? customVitals = null
        )
        {
            equipment ??= Slots(EquipmentState.Capacity, []);
            hotbar ??= [];
            var factory = new ScriptedConnectionFactory();
            var connection = factory.Enqueue();
            connection.Enqueue(
                MessageIds.ServerHello,
                MessageChannel.Control,
                new ServerHello(
                    Guid.Parse("66666666-6666-6666-6666-666666666666"),
                    30,
                    30,
                    ContentHash.FromUtf8("manifest"),
                    0,
                    (ulong)ProtocolCapabilities.Snapshots
                )
            );
            var characters = new CharacterSummary[8];
            characters[0] = new CharacterSummary(
                Local.Value,
                "Hero",
                Guid.Parse("77777777-7777-7777-7777-777777777777"),
                1
            );
            for (var index = 1; index < characters.Length; index++)
            {
                characters[index] = new CharacterSummary(Guid.Empty, string.Empty, Guid.Empty, 0);
            }

            connection.Enqueue(
                MessageIds.AuthResult,
                MessageChannel.Control,
                new AuthResult(Guid.Parse("33333333-3333-3333-3333-333333333333"), [.. characters], 0)
            );
            connection.Enqueue(
                MessageIds.ContentManifest,
                MessageChannel.Control,
                new ContentManifest(
                    ClientContentFixture.Revision.Value,
                    1,
                    ContentHash.FromUtf8("manifest"),
                    HostTestKit.Zone
                )
            );

            var content = ClientContentFixture.ItemSnapshot();
            var cache = new ContentCache();
            var active = new ActiveContent();
            var loader = new FixtureLoader(cache, content);
            var world = new ReplicaWorld();
            var runtime = new ClientRuntime(new ReplicaSynchronizer(world, ZoneId.Empty), content: () =>
                active.Snapshot ?? content
            );
            var player = new ClientUiLocalPlayer();
            var session = new ServerConnection(
                factory,
                loader,
                runtime,
                player,
                HostTestKit.OnlineOptions(),
                modules: HostTestKit.DefaultModules(),
                cache: cache,
                activeContent: active
            );

            Assert.True(
                (await session.Accounts.LoginAsync("hero", "secret", TestContext.Current.CancellationToken)).Succeeded
            );
            var selected = await session.Characters.SelectCharacterAsync(
                Local.Value.ToString("D"),
                TestContext.Current.CancellationToken
            );
            Assert.True(selected.Succeeded, selected.Error);

            var screens = new ScreenList(session, runtime, world, player, () => active.Snapshot ?? content);
            var fixture = new ScreenFixture(factory, connection, session, world, runtime, player, screens);
            var classId = Guid.Parse("33333333-3333-3333-3333-333333333333");
            var profile = SnapshotFactory.Profile(classId, "Hero");
            var components = SnapshotFactory.Set(
                (
                    ComponentId.Position,
                    SnapshotFactory.Position(
                        4,
                        6,
                        (4 * Core.Math.WorldUnits.PerTile) + 512,
                        (6 * Core.Math.WorldUnits.PerTile) + 512,
                        Core.Math.Direction.Down
                    )
                ),
                (ComponentId.Movement, SnapshotFactory.Movement()),
                (
                    RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.VitalPools>(),
                    SnapshotFactory.Vitals(100, 50, 100, 50)
                ),
                (
                    RpgShared.Model.Components.NumberOf<Appearance>(),
                    SnapshotFactory.Appearance(Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)
                ),
                (RpgShared.Model.Components.NumberOf<PlayerProfile>(), profile),
                (RpgShared.Model.Components.NumberOf<InventoryState>(), SnapshotFactory.Inventory(inventory)),
                (RpgShared.Model.Components.NumberOf<EquipmentState>(), SnapshotFactory.Inventory(equipment)),
                (RpgShared.Model.Components.NumberOf<HotbarState>(), SnapshotFactory.Hotbar(hotbar)),
                (
                    RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.CustomVitals>(),
                    customVitals ?? new byte[14 * 2 * sizeof(int)]
                )
            );
            fixture.EnqueueSnapshot(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    serverTick: 100,
                    spawns: [SnapshotFactory.Spawn(7, Local, EntityKind.Player, components)],
                    map: ClientContentFixture.Map
                )
            );
            await fixture.WaitUntilAsync(() => fixture.Screens.Player is not null, "the local player never spawned");
            return fixture;
        }

        public async Task<FakeClientConnection.SentFrame> SingleSentAsync<T>(int skip = 0)
            where T : struct, IWireContract<T>
        {
            await WaitUntilAsync(
                () => Connection.Sends.Count(frame => ModuleFrames.IsCommand<T>(frame.Payload)) > skip,
                $"no {typeof(T).Name} command was sent"
            );
            return Connection.Sends.Where(frame => ModuleFrames.IsCommand<T>(frame.Payload)).Skip(skip).First();
        }

        public async Task RejoinAsync(
            (Guid? Item, int Amount)[] inventory,
            (int Index, Guid Item, SlotType Type)[]? hotbar = null
        )
        {
            var ct = TestContext.Current.CancellationToken;
            var next = _factory.Enqueue();
            next.Enqueue(
                MessageIds.ServerHello,
                MessageChannel.Control,
                new ServerHello(
                    Guid.Parse("66666666-6666-6666-6666-666666666666"),
                    30,
                    30,
                    ContentHash.FromUtf8("manifest"),
                    0,
                    (ulong)ProtocolCapabilities.Snapshots
                )
            );
            var characters = new CharacterSummary[8];
            characters[0] = new CharacterSummary(
                Local.Value,
                "Hero",
                Guid.Parse("77777777-7777-7777-7777-777777777777"),
                1
            );
            for (var index = 1; index < characters.Length; index++)
            {
                characters[index] = new CharacterSummary(Guid.Empty, string.Empty, Guid.Empty, 0);
            }

            next.Enqueue(
                MessageIds.AuthResult,
                MessageChannel.Control,
                new AuthResult(Guid.Parse("33333333-3333-3333-3333-333333333333"), [.. characters], 0)
            );
            next.Enqueue(
                MessageIds.ContentManifest,
                MessageChannel.Control,
                new ContentManifest(
                    ClientContentFixture.Revision.Value,
                    1,
                    ContentHash.FromUtf8("manifest"),
                    HostTestKit.Zone
                )
            );

            Assert.True((await _session.DisconnectAsync(ct)).Succeeded);
            Assert.True((await _session.Accounts.LoginAsync("hero", "secret", ct)).Succeeded);
            var selected = await _session.Characters.SelectCharacterAsync(Local.Value.ToString("D"), ct);
            Assert.True(selected.Succeeded, selected.Error);
            Connection = next;

            var classId = Guid.Parse("33333333-3333-3333-3333-333333333333");
            var profile = SnapshotFactory.Profile(classId, "Hero");
            var components = SnapshotFactory.Set(
                (
                    ComponentId.Position,
                    SnapshotFactory.Position(
                        4,
                        6,
                        (4 * Core.Math.WorldUnits.PerTile) + 512,
                        (6 * Core.Math.WorldUnits.PerTile) + 512,
                        Core.Math.Direction.Down
                    )
                ),
                (ComponentId.Movement, SnapshotFactory.Movement()),
                (
                    RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.VitalPools>(),
                    SnapshotFactory.Vitals(100, 50, 100, 50)
                ),
                (
                    RpgShared.Model.Components.NumberOf<Appearance>(),
                    SnapshotFactory.Appearance(Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)
                ),
                (RpgShared.Model.Components.NumberOf<PlayerProfile>(), profile),
                (RpgShared.Model.Components.NumberOf<InventoryState>(), SnapshotFactory.Inventory(inventory)),
                (
                    RpgShared.Model.Components.NumberOf<EquipmentState>(),
                    SnapshotFactory.Inventory(Slots(EquipmentState.Capacity, []))
                ),
                (RpgShared.Model.Components.NumberOf<HotbarState>(), SnapshotFactory.Hotbar(hotbar ?? []))
            );
            _sequence = 1;
            EnqueueSnapshot(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    serverTick: 100,
                    spawns: [SnapshotFactory.Spawn(7, Local, EntityKind.Player, components)],
                    map: ClientContentFixture.Map
                )
            );
            await WaitUntilAsync(() => Screens.Player?.Hotbar is not null, "the rejoined player never spawned");
            Screens.Update();
        }

        public void EnqueueRejection(CommandRejectionReason reason)
        {
            var payload = new ArrayBufferWriter<byte>(32);
            Assert.True(
                MessageRegistry.TryWrite(
                    MessageIds.ModuleEvent,
                    ModuleFrames.Event(
                        new CommandRejectedEvent(new EntityHandle(7, 1), _sequence, reason, new Tick(101 + _sequence))
                    ),
                    payload
                )
            );
            Connection.EnqueueRaw(
                ChannelKind.Control,
                MessageIds.ModuleEvent,
                MessageChannel.Control,
                payload.WrittenSpan.ToArray()
            );
        }

        public async Task EnqueueSnapshotAsync(EntityUpdateSnapshot update, Func<bool> condition)
        {
            _sequence++;
            EnqueueSnapshot(
                SnapshotFactory.Encode(
                    _sequence,
                    baselineSequence: _sequence - 1,
                    serverTick: 100 + _sequence,
                    updates: [update],
                    map: ClientContentFixture.Map
                )
            );
            await WaitUntilAsync(condition, "the snapshot update was never applied");
            Screens.Update();
        }

        public async Task WaitUntilAsync(Func<bool> condition, string detail)
        {
            var deadline = TimeProvider.System.GetTimestamp() + TimeProvider.System.TimestampFrequency * 10;

            while (TimeProvider.System.GetTimestamp() < deadline)
            {
                _session.Pump();
                Screens.Update();
                if (condition())
                {
                    return;
                }

                await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            throw new TimeoutException(detail);
        }

        public ValueTask DisposeAsync() => _session.DisposeAsync();

        private void EnqueueSnapshot(byte[] payload) =>
            Connection.EnqueueRaw(ChannelKind.Snapshots, 0, MessageChannel.Snapshots, payload);
    }

    private sealed class FixtureLoader : IContentSnapshotLoader
    {
        private readonly ContentCache _cache;
        private readonly ContentSnapshot _content;
        private readonly byte[] _bundle = "client-item-content-fixture"u8.ToArray();

        public FixtureLoader(ContentCache cache, ContentSnapshot content)
        {
            _cache = cache;
            _content = content;
        }

        public Task<ContentSnapshotLoadResult> LoadAsync(ContentRevision revision, CancellationToken ct = default)
        {
            var hash = ContentHash.From(_bundle);
            Assert.True(_cache.Store(revision, hash, _bundle).Success);
            return Task.FromResult(ContentSnapshotLoadResult.Ok(_content, hash));
        }
    }

    private static BindSpell ReadBindSpell(FakeClientConnection.SentFrame frame)
    {
        Assert.True(MessageRegistry.TryRead(MessageIds.ModuleCommand, frame.Payload, out var decoded));
        var command = Assert.IsType<ModuleCommand>(decoded);
        Assert.True(WireContract.TryRead<BindSpell>(command.Payload.Span, null, out var bind));
        return bind;
    }
}
