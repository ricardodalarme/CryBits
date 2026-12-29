using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Localization;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Tests.Inventory;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Equipment;

/// <summary>Covers content-defined equipment slots and stats.</summary>
public sealed class CustomEquipmentTests
{
    private static readonly ContentId<EquipmentSlotDefinition> RingSlot = new(
        Guid.Parse("90000000-0000-4000-8000-000000000001")
    );

    private static readonly ContentId<ItemCategoryDefinition> RingCategory = new(
        Guid.Parse("90000000-0000-4000-8000-000000000002")
    );

    private static readonly ContentId<ItemCategoryDefinition> WeaponCategory = new(
        Guid.Parse("90000000-0000-4000-8000-000000000006")
    );

    private static readonly ContentId<ItemCategoryDefinition> SwordCategory = new(
        Guid.Parse("90000000-0000-4000-8000-000000000007")
    );

    private static readonly ContentId<ItemDefinition> Ring = new(Guid.Parse("90000000-0000-4000-8000-000000000003"));

    private static readonly ContentId<ItemDefinition> SecondRing = new(
        Guid.Parse("90000000-0000-4000-8000-000000000004")
    );

    private static readonly ContentId<ItemDefinition> Charm = new(Guid.Parse("90000000-0000-4000-8000-000000000008"));

    private static readonly ContentId<ItemDefinition> PlainShield = new(
        Guid.Parse("90000000-0000-4000-8000-000000000009")
    );

    private static readonly ContentId<StatDefinition> Luck = new(Guid.Parse("90000000-0000-4000-8000-000000000005"));

    private static ContentSnapshot Content(
        int requiredLevel = 0,
        bool categoryTree = false,
        bool itemInRingCategory = true,
        string? requiredStatKey = null,
        int requiredStatValue = 0
    )
    {
        var baseContent = InventoryTestKit.NewContent();
        var slotCategory = categoryTree ? WeaponCategory : RingCategory;
        var ringSlot = new EquipmentSlotDefinition
        {
            Id = RingSlot,
            Key = "ring",
            Name = new LocalizationKey("slot.ring.name"),
            Categories = [slotCategory],
            Copies = 2,
            Position = 60,
            RequiredLevel = requiredLevel,
            RequiredStatKey = requiredStatKey,
            RequiredStatValue = requiredStatValue,
        };
        var category = new ItemCategoryDefinition
        {
            Id = RingCategory,
            Key = "ring",
            Name = new LocalizationKey("category.ring.name"),
        };
        var weapon = new ItemCategoryDefinition
        {
            Id = WeaponCategory,
            Key = "weapon",
            Name = new LocalizationKey("category.weapon.name"),
        };
        var sword = new ItemCategoryDefinition
        {
            Id = SwordCategory,
            Key = "sword",
            Name = new LocalizationKey("category.sword.name"),
            Parent = WeaponCategory,
        };
        var luck = new StatDefinition
        {
            Id = Luck,
            Key = "luck",
            Name = new LocalizationKey("stat.luck.name"),
            StartingValue = 1,
            Maximum = 99,
        };
        var ring = new ItemDefinition
        {
            Id = Ring,
            Name = new LocalizationKey("item.ring.name"),
            Icon = baseContent.Definitions.Items.Items[0].Icon,
            Kind = ItemKind.Equipment,
            Stackable = false,
            MaxStack = 1,
            Price = 10,
            EquipSlotId = RingSlot,
            Category = categoryTree
                ? itemInRingCategory
                    ? SwordCategory
                    : RingCategory
                : itemInRingCategory
                    ? RingCategory
                    : WeaponCategory,
            StatModifiers = [new StatModifier("luck", 2)],
        };
        var second = ring with { Id = SecondRing, Name = new LocalizationKey("item.ring2.name") };
        var charm = ring with { Id = Charm, EquipSlotId = null, EquipSlot = EquipmentSlot.Shield, Category = null };
        var shield = charm with { Id = PlainShield, StatModifiers = [] };
        var definitions = new DefinitionSet(
            baseContent.Definitions.Classes,
            new DefinitionCatalog<ItemDefinition>([
                .. baseContent.Definitions.Items.Items,
                ring,
                second,
                charm,
                shield,
            ]),
            baseContent.Definitions.Npcs,
            baseContent.Definitions.Shops,
            baseContent.Definitions.Tilesets
        ) with
        {
            EquipmentSlots = new DefinitionCatalog<EquipmentSlotDefinition>([ringSlot]),
            ItemCategories = new DefinitionCatalog<ItemCategoryDefinition>(
                categoryTree ? [category, weapon, sword] : [category, weapon, sword]
            ),
            Stats = new DefinitionCatalog<StatDefinition>([luck]),
        };
        return new ContentSnapshot(
            baseContent.Revision,
            baseContent.SchemaVersion,
            definitions,
            baseContent.Maps,
            baseContent.Assets,
            baseContent.Rules,
            baseContent.Localization
        );
    }

    [Fact]
    public void Two_copies_of_a_ring_slot_hold_two_rings()
    {
        var zone = InventoryTestKit.NewZone(Content());
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((Ring, 1), (SecondRing, 1))
        );

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.AddCommand(new PlayerCommand<EquipItem>(player, 2, new EquipItem(1)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        var equipment = zone.World.Read<EquipmentState>(player);
        Assert.Equal(new ItemStack(Ring, 1), equipment.Get(6));
        Assert.Equal(new ItemStack(SecondRing, 1), equipment.Get(7));
        Assert.True(zone.World.Read<InventoryState>(player).GetSlot(0).IsEmpty);
        Assert.True(zone.World.Read<InventoryState>(player).GetSlot(1).IsEmpty);
    }

    [Fact]
    public void A_third_ring_swaps_with_the_first_ring_slot()
    {
        var zone = InventoryTestKit.NewZone(Content());
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((Ring, 1), (SecondRing, 2))
        );

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.AddCommand(new PlayerCommand<EquipItem>(player, 2, new EquipItem(1)));
        zone.AddCommand(new PlayerCommand<EquipItem>(player, 3, new EquipItem(1)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        var equipment = zone.World.Read<EquipmentState>(player);
        Assert.Equal(new ItemStack(SecondRing, 1), equipment.Get(6));
        Assert.Equal(new ItemStack(SecondRing, 1), equipment.Get(7));
        Assert.Equal(new ItemStack(Ring, 1), zone.World.Read<InventoryState>(player).GetSlot(1));
    }

    [Fact]
    public void A_ring_stat_modifier_raises_the_effective_stat()
    {
        var content = Content();
        var progression = new ProgressionState(0, 1, 0, 0, 0, 0, 0, 0);
        var equipment = EquipmentState.Empty.With(6, new ItemStack(Ring, 1));

        var stats = DerivedVitals.ResolveCustomStats(content, progression, equipment);

        Assert.Equal(3, stats.Get(0));
    }

    [Fact]
    public void A_ring_slot_that_requires_a_level_rejects_a_low_level_character()
    {
        var content = Content(requiredLevel: 5);
        var zone = InventoryTestKit.NewZone(content);
        var low = zone.AddPlayer(1, new TilePosition(1, 1), inventory: InventoryTestKit.Inventory((Ring, 1)));
        zone.AddCommand(new PlayerCommand<EquipItem>(low, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);
        Assert.True(zone.World.Read<EquipmentState>(low).Get(6).IsEmpty);

        var high = zone.AddPlayer(
            2,
            new TilePosition(2, 2),
            inventory: InventoryTestKit.Inventory((Ring, 1)),
            level: 5
        );
        zone.AddCommand(new PlayerCommand<EquipItem>(high, 2, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 2);
        Assert.Equal(new ItemStack(Ring, 1), zone.World.Read<EquipmentState>(high).Get(6));
    }

    [Fact]
    public void A_slot_condition_beyond_level_checks_the_effective_stat()
    {
        var content = Content(requiredStatKey: "luck", requiredStatValue: 2);
        var zone = InventoryTestKit.NewZone(content);
        var low = zone.AddPlayer(1, new TilePosition(1, 1), inventory: InventoryTestKit.Inventory((Ring, 1)));
        zone.AddCommand(new PlayerCommand<EquipItem>(low, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);
        Assert.True(zone.World.Read<EquipmentState>(low).Get(6).IsEmpty);

        var ready = zone.AddPlayer(2, new TilePosition(2, 2), inventory: InventoryTestKit.Inventory((Ring, 1)));
        using (var write = zone.World.Write<ProgressionState>(ready))
        {
            write.Value = write.Value with { StatPoints = 1 };
        }

        zone.AddCommand(new PlayerCommand<AllocateStat>(ready, 1, new AllocateStat(AttributeKind.Strength, "luck")));
        zone.RunPhase(SystemPhase.PostSimulation, 2);
        zone.AddCommand(new PlayerCommand<EquipItem>(ready, 2, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 3);
        Assert.Equal(new ItemStack(Ring, 1), zone.World.Read<EquipmentState>(ready).Get(6));
    }

    [Fact]
    public void An_item_a_worn_ring_depends_on_cannot_be_taken_off_or_swapped_away()
    {
        var zone = InventoryTestKit.NewZone(Content(requiredStatKey: "luck", requiredStatValue: 3));
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((Charm, 1), (Ring, 1), (PlainShield, 1))
        );
        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.AddCommand(new PlayerCommand<EquipItem>(player, 2, new EquipItem(1)));
        zone.RunPhase(SystemPhase.Simulation, 1);
        var worn = zone.World.Read<EquipmentState>(player);
        var shieldSlot = (int)EquipmentSlot.Shield;
        Assert.Equal(new ItemStack(Ring, 1), worn.Get(6));

        zone.AddCommand(new PlayerCommand<UnequipItem>(player, 3, new UnequipItem(EquipmentSlot.Weapon, shieldSlot)));
        zone.AddCommand(new PlayerCommand<EquipItem>(player, 4, new EquipItem(2)));
        zone.RunPhase(SystemPhase.Simulation, 2);

        Assert.Equal(worn, zone.World.Read<EquipmentState>(player));
        Assert.Equal(
            [CommandRejectionReason.RequirementNotMet, CommandRejectionReason.RequirementNotMet],
            zone.Events<CommandRejectedEvent>().ToArray().Select(static rejected => rejected.Reason)
        );

        zone.AddCommand(new PlayerCommand<UnequipItem>(player, 5, new UnequipItem(EquipmentSlot.Weapon, 6)));
        zone.AddCommand(new PlayerCommand<UnequipItem>(player, 6, new UnequipItem(EquipmentSlot.Weapon, shieldSlot)));
        zone.RunPhase(SystemPhase.Simulation, 3);

        Assert.True(zone.World.Read<EquipmentState>(player).Get(shieldSlot).IsEmpty);
        Assert.True(zone.World.Read<EquipmentState>(player).Get(6).IsEmpty);
    }

    [Fact]
    public void The_ring_being_replaced_does_not_count_toward_the_requirement()
    {
        var zone = InventoryTestKit.NewZone(Content(requiredStatKey: "luck", requiredStatValue: 5));
        var player = zone.AddPlayer(1, new TilePosition(1, 1), inventory: InventoryTestKit.Inventory((Ring, 1)));
        using (var write = zone.World.Write<EquipmentState>(player))
        {
            write.Value = EquipmentState
                .Empty.With(6, new ItemStack(SecondRing, 1))
                .With(7, new ItemStack(SecondRing, 1));
        }

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(new ItemStack(SecondRing, 1), zone.World.Read<EquipmentState>(player).Get(6));
        Assert.Equal(new ItemStack(Ring, 1), zone.World.Read<InventoryState>(player).GetSlot(0));
    }

    [Fact]
    public void Spending_a_point_on_a_named_stat_raises_it_and_uses_a_point()
    {
        var zone = InventoryTestKit.NewZone(Content());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        using (var write = zone.World.Write<ProgressionState>(player))
        {
            write.Value = write.Value with { StatPoints = 1 };
        }

        zone.AddCommand(new PlayerCommand<AllocateStat>(player, 1, new AllocateStat(AttributeKind.Strength, "luck")));
        zone.RunPhase(SystemPhase.PostSimulation, 1);

        var progression = zone.World.Read<ProgressionState>(player);
        Assert.Equal(0, progression.StatPoints);
        Assert.Equal(1, progression.CustomStats.Get(0));
    }

    [Theory]
    [InlineData("")]
    [InlineData("luck")]
    public void Presses_that_arrive_together_never_spend_more_points_than_the_player_has(string stat)
    {
        var zone = InventoryTestKit.NewZone(Content());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        using (var write = zone.World.Write<ProgressionState>(player))
        {
            write.Value = write.Value with { StatPoints = 2 };
        }

        for (var press = 1u; press <= 5; press++)
        {
            zone.AddCommand(
                new PlayerCommand<AllocateStat>(player, press, new AllocateStat(AttributeKind.Strength, stat))
            );
        }

        zone.RunPhase(SystemPhase.PostSimulation, 1);

        var progression = zone.World.Read<ProgressionState>(player);
        Assert.Equal(0, progression.StatPoints);
        Assert.Equal(2, stat.Length == 0 ? progression.Strength : progression.CustomStats.Get(0));
    }

    [Fact]
    public void Unequipping_a_custom_slot_returns_the_ring()
    {
        var zone = InventoryTestKit.NewZone(Content());
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((Ring, 1), (SecondRing, 1))
        );

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.AddCommand(new PlayerCommand<EquipItem>(player, 2, new EquipItem(1)));
        zone.AddCommand(new PlayerCommand<UnequipItem>(player, 3, new UnequipItem(EquipmentSlot.Weapon, 7)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        var equipment = zone.World.Read<EquipmentState>(player);
        Assert.Equal(new ItemStack(Ring, 1), equipment.Get(6));
        Assert.True(equipment.Get(7).IsEmpty);
        Assert.Contains(SecondRing, zone.World.Read<InventoryState>(player).Slots.ToArray().Select(static s => s.Item));
    }

    [Fact]
    public void A_rule_for_weapon_covers_a_sword_item_in_the_slot()
    {
        var zone = InventoryTestKit.NewZone(Content(categoryTree: true));
        var player = zone.AddPlayer(1, new TilePosition(1, 1), inventory: InventoryTestKit.Inventory((Ring, 1)));

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(new ItemStack(Ring, 1), zone.World.Read<EquipmentState>(player).Get(6));
    }

    [Fact]
    public void An_item_category_that_does_not_fit_the_slot_is_rejected()
    {
        var zone = InventoryTestKit.NewZone(Content(categoryTree: true, itemInRingCategory: false));
        var player = zone.AddPlayer(1, new TilePosition(1, 1), inventory: InventoryTestKit.Inventory((Ring, 1)));

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.True(zone.World.Read<EquipmentState>(player).Get(6).IsEmpty);
        Assert.Equal(new ItemStack(Ring, 1), zone.World.Read<InventoryState>(player).GetSlot(0));
    }

    [Fact]
    public void Two_players_spend_points_and_wear_rings_in_the_same_tick()
    {
        var zone = InventoryTestKit.NewZone(Content());
        var first = zone.AddPlayer(1, new TilePosition(1, 1), inventory: InventoryTestKit.Inventory((Ring, 1)));
        var second = zone.AddPlayer(2, new TilePosition(2, 2), inventory: InventoryTestKit.Inventory((SecondRing, 1)));
        using (var write = zone.World.Write<ProgressionState>(first))
        {
            write.Value = write.Value with { StatPoints = 2 };
        }

        using (var write = zone.World.Write<ProgressionState>(second))
        {
            write.Value = write.Value with { StatPoints = 1 };
        }

        zone.AddCommand(new PlayerCommand<EquipItem>(first, 1, new EquipItem(0)));
        zone.AddCommand(new PlayerCommand<EquipItem>(second, 2, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);
        zone.AddCommand(new PlayerCommand<AllocateStat>(first, 3, new AllocateStat(AttributeKind.Strength, "luck")));
        zone.AddCommand(new PlayerCommand<AllocateStat>(second, 4, new AllocateStat(AttributeKind.Strength, "luck")));
        zone.RunPhase(SystemPhase.PostSimulation, 1);

        Assert.Equal(new ItemStack(Ring, 1), zone.World.Read<EquipmentState>(first).Get(6));
        Assert.Equal(new ItemStack(SecondRing, 1), zone.World.Read<EquipmentState>(second).Get(6));
        Assert.Equal(1, zone.World.Read<ProgressionState>(first).StatPoints);
        Assert.Equal(1, zone.World.Read<ProgressionState>(first).CustomStats.Get(0));
        Assert.Equal(0, zone.World.Read<ProgressionState>(second).StatPoints);
        Assert.Equal(1, zone.World.Read<ProgressionState>(second).CustomStats.Get(0));
    }

    [Fact]
    public void Fixed_seed_spending_and_equipping_produce_the_same_state_hash()
    {
        static Core.Hashing.ContentHash Run()
        {
            var zone = InventoryTestKit.NewZone(Content());
            var player = zone.AddPlayer(
                1,
                new TilePosition(1, 1),
                inventory: InventoryTestKit.Inventory((Ring, 1), (SecondRing, 1))
            );
            using (var write = zone.World.Write<ProgressionState>(player))
            {
                write.Value = write.Value with { StatPoints = 2 };
            }

            zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
            zone.AddCommand(new PlayerCommand<EquipItem>(player, 2, new EquipItem(1)));
            zone.RunPhase(SystemPhase.Simulation, 1);
            zone.AddCommand(
                new PlayerCommand<AllocateStat>(player, 3, new AllocateStat(AttributeKind.Strength, "luck"))
            );
            zone.RunPhase(SystemPhase.PostSimulation, 1);
            return TestStateHasher.Hash(zone.World);
        }

        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void A_stat_formula_uses_another_stat_and_level()
    {
        var values = new Dictionary<string, int> { ["stamina"] = 50, ["level"] = 1 };

        Assert.True(StatFormula.TryEvaluate("stamina * 2 + level", values, out var result));
        Assert.Equal(101, result);
        Assert.False(StatFormula.TryEvaluate("stamina / 0", values, out _));
        Assert.False(StatFormula.TryEvaluate("luck + 1", values, out _));
    }
}
