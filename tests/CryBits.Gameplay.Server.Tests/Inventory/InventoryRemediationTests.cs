using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Localization;
using CryBits.Content.Rules;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Hotbar;
using CryBits.Gameplay.Server.Shops;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Inventory;

/// <summary>
/// Remediation coverage for ADR-045/046/047: equipment-aware derivation, reservation-aware failures,
/// content boundaries, dead-actor guards, no-op writes, and deterministic replay.
/// </summary>
public sealed class InventoryRemediationTests
{
    /// <summary>A level-up keeps the equipment modifier instead of clamping the maximum down.</summary>
    [Fact]
    public void Level_up_keeps_equipment_vital_bonuses()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 107,
            mp: 53,
            maxHp: 107,
            maxMp: 53,
            equipment: EquipmentState.Empty.With(EquipmentSlot.Weapon, new ItemStack(InventoryTestKit.Sword, 1))
        );

        zone.StageEvent(new ExperienceAwardedEvent(player, 200, new Tick(1)));
        zone.RunPhase(SystemPhase.PostSimulation, 1);

        var vitals = zone.World.Read<VitalPools>(player);

        // Class base 100 + class endurance 4 + sword endurance 3, and class intelligence 3 for mana.
        Assert.Equal(107, vitals.MaxHp);
        Assert.Equal(53, vitals.MaxMp);
        Assert.Equal(107, vitals.Hp);
        Assert.Equal(53, vitals.Mp);
        Assert.True(zone.World.Read<ProgressionState>(player).Level > 1);
    }

    /// <summary>AttackState strength uses class base plus equipment strength.</summary>
    [Fact]
    public void Combat_strength_includes_class_and_equipment()
    {
        var rules = InventoryTestKit.Rules(combat: new CombatRules(10, 0, 0, 1500, 0, 1, 22, 1));
        var content = InventoryTestKit.NewContent(rules: rules);

        var plain = Zone(content: content);
        var plainAttacker = plain.AddPlayer(1, new TilePosition(1, 1));
        var plainTarget = plain.AddNpc(2, new TilePosition(2, 1), InventoryTestKit.Merchant);
        plain.AddCommand(new PlayerCommand<Attack>(plainAttacker, 1, new Attack(plainTarget)));
        plain.RunPhase(SystemPhase.Simulation, 5);

        var equipped = Zone(content: content);
        var equippedAttacker = equipped.AddPlayer(
            1,
            new TilePosition(1, 1),
            equipment: EquipmentState.Empty.With(EquipmentSlot.Weapon, new ItemStack(InventoryTestKit.Sword, 1))
        );
        var equippedTarget = equipped.AddNpc(2, new TilePosition(2, 1), InventoryTestKit.Merchant);
        equipped.AddCommand(new PlayerCommand<Attack>(equippedAttacker, 1, new Attack(equippedTarget)));
        equipped.RunPhase(SystemPhase.Simulation, 5);

        // Base 10 + class strength 2 = 12; the sword adds 2 strength, so 14.
        Assert.Equal(12, plain.Events<DamageDealtEvent>()[0].Amount);
        Assert.Equal(14, equipped.Events<DamageDealtEvent>()[0].Amount);
    }

    /// <summary>AttackState endurance uses class base plus equipment endurance for mitigation.</summary>
    [Fact]
    public void Combat_endurance_includes_class_and_equipment()
    {
        var rules = InventoryTestKit.Rules(combat: new CombatRules(10, 1000, 0, 1500, 0, 1, 22, 1));
        var content = InventoryTestKit.NewContent(rules: rules);

        var plain = Zone(content: content);
        var plainAttacker = plain.AddPlayer(1, new TilePosition(1, 1));
        var plainTarget = plain.AddPlayer(2, new TilePosition(2, 1));
        plain.AddCommand(new PlayerCommand<Attack>(plainAttacker, 1, new Attack(plainTarget)));
        plain.RunPhase(SystemPhase.Simulation, 5);

        var armored = Zone(content: content);
        var armoredAttacker = armored.AddPlayer(1, new TilePosition(1, 1));
        var armoredTarget = armored.AddPlayer(
            2,
            new TilePosition(2, 1),
            equipment: EquipmentState.Empty.With(EquipmentSlot.Armor, new ItemStack(InventoryTestKit.Plate, 1))
        );
        armored.AddCommand(new PlayerCommand<Attack>(armoredAttacker, 1, new Attack(armoredTarget)));
        armored.RunPhase(SystemPhase.Simulation, 5);

        // Raw 12; class endurance 4 mitigates to 8; the plate adds 5 endurance, so damage is 3.
        Assert.Equal(8, plain.Events<DamageDealtEvent>()[0].Amount);
        Assert.Equal(3, armored.Events<DamageDealtEvent>()[0].Amount);
    }

    /// <summary>An equip swap fails when the only free slot is reserved, leaving both components intact.</summary>
    [Fact]
    public void Equip_swap_fails_when_the_only_free_slot_is_reserved()
    {
        var inventory = InventoryTestKit
            .Full(InventoryTestKit.Plate)
            .WithSlot(0, new ItemStack(InventoryTestKit.Sword, 2))
            .ClearSlot(29);
        var zone = Zone(new StubReservations(29));
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: inventory,
            equipment: EquipmentState.Empty.With(EquipmentSlot.Weapon, new ItemStack(InventoryTestKit.MageStaff, 1))
        );

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InventoryFull);
        Assert.True(inventory.Equals(zone.World.Read<InventoryState>(player)));
        Assert.Equal(
            new ItemStack(InventoryTestKit.MageStaff, 1),
            zone.World.Read<EquipmentState>(player).Get(EquipmentSlot.Weapon)
        );
    }

    /// <summary>An unequip fails when the only free slot is reserved, leaving both components intact.</summary>
    [Fact]
    public void Unequip_fails_when_the_only_free_slot_is_reserved()
    {
        var inventory = InventoryTestKit.Full(InventoryTestKit.Plate).ClearSlot(29);
        var zone = Zone(new StubReservations(29));
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: inventory,
            equipment: EquipmentState.Empty.With(EquipmentSlot.Weapon, new ItemStack(InventoryTestKit.Sword, 1))
        );

        zone.AddCommand(new PlayerCommand<UnequipItem>(player, 1, new UnequipItem(EquipmentSlot.Weapon, -1)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InventoryFull);
        Assert.True(inventory.Equals(zone.World.Read<InventoryState>(player)));
        Assert.Equal(
            new ItemStack(InventoryTestKit.Sword, 1),
            zone.World.Read<EquipmentState>(player).Get(EquipmentSlot.Weapon)
        );
    }

    /// <summary>A purchase fails when the item would only fit a reserved empty slot.</summary>
    [Fact]
    public void Buy_fails_when_the_item_only_fits_a_reserved_empty_slot()
    {
        var inventory = InventoryTestKit
            .Full(InventoryTestKit.Plate)
            .WithSlot(0, new ItemStack(InventoryTestKit.Gold, 100))
            .ClearSlot(29);
        var zone = Zone(new StubReservations(29));
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: inventory,
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InventoryFull);
        Assert.True(inventory.Equals(zone.World.Read<InventoryState>(player)));
        Assert.Equal(0, zone.Events<ShopPurchaseEvent>().Length);
    }

    /// <summary>A sale fails when the currency would only fit a reserved empty slot.</summary>
    [Fact]
    public void Sell_fails_when_the_currency_only_fits_a_reserved_empty_slot()
    {
        var inventory = InventoryTestKit
            .Full(InventoryTestKit.Plate)
            .WithSlot(0, new ItemStack(InventoryTestKit.Elixir, 2))
            .ClearSlot(29);
        var zone = Zone(new StubReservations(29));
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: inventory,
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<SellItem>(player, 1, new SellItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InventoryFull);
        Assert.True(inventory.Equals(zone.World.Read<InventoryState>(player)));
        Assert.Equal(0, zone.Events<ShopSaleEvent>().Length);
    }

    /// <summary>A sale uses an unreserved stack while a reserved stack of the same item stays intact.</summary>
    [Fact]
    public void Sell_uses_the_unreserved_stack_when_a_reserved_stack_exists()
    {
        var zone = Zone(new StubReservations(0));
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1), (InventoryTestKit.Elixir, 2)),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<SellItem>(player, 1, new SellItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 2))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        var inventory = zone.World.Read<InventoryState>(player);
        Assert.Equal(new ItemStack(InventoryTestKit.Elixir, 1), inventory.GetSlot(0));
        Assert.Equal(new ItemStack(InventoryTestKit.Gold, 8), inventory.GetSlot(1));
        Assert.Equal(1, zone.Events<ShopSaleEvent>().Length);
    }

    /// <summary>A purchase uses unreserved currency while a reserved currency stack stays intact.</summary>
    [Fact]
    public void Buy_uses_unreserved_currency_when_a_reserved_stack_exists()
    {
        var zone = Zone(new StubReservations(0));
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Gold, 5), (InventoryTestKit.Gold, 20)),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        var inventory = zone.World.Read<InventoryState>(player);
        Assert.Equal(new ItemStack(InventoryTestKit.Gold, 5), inventory.GetSlot(0));
        Assert.Equal(new ItemStack(InventoryTestKit.Gold, 10), inventory.GetSlot(1));
        Assert.Equal(new ItemStack(InventoryTestKit.Elixir, 1), inventory.GetSlot(2));
        Assert.Equal(1, zone.Events<ShopPurchaseEvent>().Length);
    }

    /// <summary>Two currency definitions make every trade ambiguous and are rejected.</summary>
    [Fact]
    public void Two_currency_items_reject_the_purchase_and_conserve()
    {
        var inventory = InventoryTestKit.Inventory((InventoryTestKit.Gold, 50));
        var zone = Zone(content: InventoryTestKit.NewContent(withSecondCurrency: true));
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: inventory,
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.True(inventory.Equals(zone.World.Read<InventoryState>(player)));
    }

    /// <summary>A negative authored buy price is malformed content and is rejected.</summary>
    [Fact]
    public void Negative_buy_price_is_rejected()
    {
        var inventory = InventoryTestKit.Inventory((InventoryTestKit.Gold, 50));
        var zone = Zone(content: InventoryTestKit.NewContent(elixirBuyPrice: -1));
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: inventory,
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.True(inventory.Equals(zone.World.Read<InventoryState>(player)));
    }

    /// <summary>A zero or negative sell price cannot form a sale.</summary>
    /// <param name="sellPrice">The malformed authored sell price.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Non_positive_sell_price_is_rejected(int sellPrice)
    {
        var inventory = InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1));
        var zone = Zone(content: InventoryTestKit.NewContent(elixirSellPrice: sellPrice));
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: inventory,
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<SellItem>(player, 1, new SellItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.True(inventory.Equals(zone.World.Read<InventoryState>(player)));
    }

    /// <summary>A shop entry whose item definition is absent is rejected without spending currency.</summary>
    [Fact]
    public void Shop_entry_without_a_catalog_item_is_rejected()
    {
        var inventory = InventoryTestKit.Inventory((InventoryTestKit.Gold, 50));
        var zone = Zone(content: InventoryTestKit.NewContent(elixirInCatalog: false));
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: inventory,
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.True(inventory.Equals(zone.World.Read<InventoryState>(player)));
    }

    /// <summary>A dead actor cannot open a shop.</summary>
    [Fact]
    public void Open_rejects_a_dead_actor()
    {
        var zone = Zone();
        var player = zone.AddPlayer(1, new TilePosition(1, 1), hp: 0);
        var npc = zone.AddNpc(2, new TilePosition(2, 1), InventoryTestKit.Merchant);

        Assert.False(ShopSystem.TryOpen(zone.World, zone.Content, player, npc, out _));
        Assert.False(zone.World.Read<ShopSession>(player).IsOpen);
    }

    /// <summary>A dead NPC cannot open its shop.</summary>
    [Fact]
    public void Open_rejects_a_dead_npc()
    {
        var zone = Zone();
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var npc = zone.AddNpc(2, new TilePosition(2, 1), InventoryTestKit.Merchant, hp: 0);

        Assert.False(ShopSystem.TryOpen(zone.World, zone.Content, player, npc, out _));
        Assert.False(zone.World.Read<ShopSession>(player).IsOpen);
    }

    /// <summary>A shop identity that the catalog does not publish is rejected.</summary>
    [Fact]
    public void Open_rejects_an_absent_shop_definition()
    {
        var zone = Zone(content: InventoryTestKit.NewContent(withShopDefinition: false));
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var npc = zone.AddNpc(2, new TilePosition(2, 1), InventoryTestKit.Merchant);

        Assert.False(ShopSystem.TryOpen(zone.World, zone.Content, player, npc, out _));
        Assert.False(zone.World.Read<ShopSession>(player).IsOpen);
    }

    /// <summary>An NPC on another map cannot open its shop for the actor.</summary>
    [Fact]
    public void Open_rejects_an_npc_on_another_map()
    {
        var zone = Zone(content: InventoryTestKit.NewContent(includeWarpMap: true));
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var npc = zone.AddNpc(2, new TilePosition(1, 1), InventoryTestKit.Merchant, map: CoreSystemTestKit.WarpMap);

        Assert.False(ShopSystem.TryOpen(zone.World, zone.Content, player, npc, out var reason));
        Assert.Equal(CommandRejectionReason.OutOfRangeTarget, reason);
        Assert.False(zone.World.Read<ShopSession>(player).IsOpen);
    }

    /// <summary>A dead actor with a filled binding still cannot trigger the hotbar.</summary>
    [Fact]
    public void Dead_actor_cannot_use_a_filled_binding()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1))
        );

        Assert.True(HotbarSystem.TryAssign(zone.World, player, 0, InventoryTestKit.Elixir, SlotType.Inventory, out _));

        using (var write = zone.World.Write<VitalPools>(player))
        {
            write.Value = write.Value with { Hp = 0 };
        }

        zone.AddCommand(new PlayerCommand<UseHotbar>(player, 1, new UseHotbar(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>A dead actor cannot sell, and its stale session is closed first.</summary>
    [Fact]
    public void Dead_actor_cannot_sell()
    {
        var inventory = InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1));
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 0,
            inventory: inventory,
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<SellItem>(player, 1, new SellItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.True(inventory.Equals(zone.World.Read<InventoryState>(player)));
        Assert.False(zone.World.Read<ShopSession>(player).IsOpen);
    }

    /// <summary>A dead actor cannot unequip.</summary>
    [Fact]
    public void Dead_actor_cannot_unequip()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 0,
            equipment: EquipmentState.Empty.With(EquipmentSlot.Weapon, new ItemStack(InventoryTestKit.Sword, 1))
        );

        zone.AddCommand(new PlayerCommand<UnequipItem>(player, 1, new UnequipItem(EquipmentSlot.Weapon, -1)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(
            new ItemStack(InventoryTestKit.Sword, 1),
            zone.World.Read<EquipmentState>(player).Get(EquipmentSlot.Weapon)
        );
    }

    /// <summary>Equipping from a stack of two into an empty destination succeeds.</summary>
    [Fact]
    public void Equip_from_a_stack_of_two_into_an_empty_destination()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Sword, 2))
        );

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
        Assert.Equal(
            new ItemStack(InventoryTestKit.Sword, 1),
            zone.World.Read<EquipmentState>(player).Get(EquipmentSlot.Weapon)
        );
        Assert.Equal(1, zone.Events<ItemEquippedEvent>().Length);
    }

    /// <summary>Helpers guard no-op writes so they do not bump the world revision.</summary>
    [Fact]
    public void No_op_helpers_do_not_bump_the_revision()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1))
        );
        var npc = zone.AddNpc(2, new TilePosition(2, 1), InventoryTestKit.Merchant);

        Assert.True(HotbarSystem.TryAssign(zone.World, player, 0, InventoryTestKit.Elixir, SlotType.Inventory, out _));
        var assigned = zone.World.Revision;
        Assert.True(HotbarSystem.TryAssign(zone.World, player, 0, InventoryTestKit.Elixir, SlotType.Inventory, out _));
        Assert.Equal(assigned, zone.World.Revision);

        Assert.True(HotbarSystem.TryUnassign(zone.World, player, 0, out _));
        var unassigned = zone.World.Revision;
        Assert.True(HotbarSystem.TryUnassign(zone.World, player, 0, out _));
        Assert.Equal(unassigned, zone.World.Revision);

        Assert.True(ShopSystem.TryOpen(zone.World, zone.Content, player, npc, out _));
        var opened = zone.World.Revision;
        Assert.True(ShopSystem.TryOpen(zone.World, zone.Content, player, npc, out _));
        Assert.Equal(opened, zone.World.Revision);
    }

    /// <summary>Two runs of the same command log produce the same authoritative state hash.</summary>
    [Fact]
    public void Command_log_replay_is_deterministic()
    {
        var first = RunReplay();
        var second = RunReplay();

        Assert.NotEqual(ContentHash.Empty, first);
        Assert.Equal(first, second);
    }

    /// <summary>A consumable without a vitals component is rejected before consuming the item.</summary>
    [Fact]
    public void Consumable_without_vitals_is_rejected_without_consuming()
    {
        var zone = Zone();
        var actor = zone.World.Create(CoreSystemTestKit.Key(77));
        zone.World.Add(actor, InventoryState.Empty.WithSlot(0, new ItemStack(InventoryTestKit.Elixir, 1)));

        zone.AddCommand(new PlayerCommand<UseItem>(actor, 1, new UseItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(1, zone.World.Read<InventoryState>(actor).GetSlot(0).Amount);
        Assert.Empty(zone.Events<ItemUsedEvent>().ToArray());
    }

    /// <summary>An item above the per-item effect limit is rejected before consuming instead of applying partly.</summary>
    [Fact]
    public void Item_above_effect_limit_is_rejected_without_consuming()
    {
        var baseContent = InventoryTestKit.NewContent();
        var overloadedId = new ContentId<ItemDefinition>(Guid.Parse("10000000-0000-4000-8000-0000000000ff"));
        var overloaded = new ItemDefinition
        {
            Id = overloadedId,
            Name = new LocalizationKey("item.overloaded.name"),
            Icon = CoreSystemTestKit.Asset,
            Kind = ItemKind.Consumable,
            Stackable = true,
            MaxStack = 1,
            Price = 1,
            Effects =
            [
                .. Enumerable
                    .Range(0, EffectLimits.MaxEffectsPerItem + 1)
                    .Select(static _ => (Effect)new HealEffect(1)),
            ],
        };
        var definitions = baseContent.Definitions;
        var content = new ContentSnapshot(
            baseContent.Revision,
            baseContent.SchemaVersion,
            new DefinitionSet(
                definitions.Classes,
                new DefinitionCatalog<ItemDefinition>([.. definitions.Items.Items, overloaded]),
                definitions.Npcs,
                definitions.Shops,
                definitions.Tilesets
            ),
            baseContent.Maps,
            baseContent.Assets,
            baseContent.Rules,
            baseContent.Localization
        );
        var zone = Zone(content: content);
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((overloadedId, 1))
        );

        zone.AddCommand(new PlayerCommand<UseItem>(player, 1, new UseItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
        Assert.Empty(zone.Events<ItemUsedEvent>().ToArray());
    }

    /// <summary>Runs one fixed command-log scenario and returns the final state hash.</summary>
    private static ContentHash RunReplay()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 100,
            mp: 50,
            inventory: InventoryTestKit.Inventory(
                (InventoryTestKit.Gold, 100),
                (InventoryTestKit.Sword, 1),
                (InventoryTestKit.Rock, 3)
            ),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 2))
        );
        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 2, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Rock, 3))
        );
        zone.AddCommand(
            new PlayerCommand<SellItem>(player, 3, new SellItem(InventoryTestKit.Market, InventoryTestKit.Rock, 1))
        );
        zone.AddCommand(new PlayerCommand<EquipItem>(player, 4, new EquipItem(1)));

        zone.RunPhase(SystemPhase.Simulation, 1);
        zone.RunPhase(SystemPhase.PostSimulation, 1);

        return TestStateHasher.Hash(zone.World);
    }

    /// <summary>Builds a zone from the fixture content and an optional reservation stub.</summary>
    private static InventoryZone Zone(StubReservations? reservations = null, ContentSnapshot? content = null) =>
        InventoryTestKit.NewZone(content ?? InventoryTestKit.NewContent(), reservations);

    /// <summary>Asserts the last phase emitted exactly one rejection with the given reason.</summary>
    private static void AssertRejected(InventoryZone zone, CommandRejectionReason expected)
    {
        var rejections = zone.Events<CommandRejectedEvent>();
        Assert.Equal(1, rejections.Length);
        Assert.Equal(expected, rejections[0].Reason);
    }
}
