using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Tests.Inventory;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;

namespace CryBits.Gameplay.Server.Tests.Characters;

/// <summary>Covers the written stat order, modifier sources and stat limits.</summary>
public sealed class StatPipelineTests
{
    [Fact]
    public void Changes_apply_in_the_written_order_base_flat_percent_limits()
    {
        StatChange[] changes =
        [
            new(StatChangeSource.Class, "strength", 5, Percent: false),
            new(StatChangeSource.Equipment, "strength", 500, Percent: true),
            new(StatChangeSource.Status, "strength", 1000, Percent: true),
            new(StatChangeSource.Passive, "strength", 500, Percent: true),
            new(StatChangeSource.Variable, "strength", 500, Percent: true),
        ];

        var resolved = StatPipeline.Resolve("strength", 10, changes, 0, 50);

        // base 10 + flat 5 = 15; +2500 per mille = 52; limited to 50.
        Assert.Equal(10, resolved.Base);
        Assert.Equal(5, resolved.Flat);
        Assert.Equal(2500, resolved.PercentPerMille);
        Assert.Equal(50, resolved.Value);
    }

    [Fact]
    public void Class_level_and_equipment_modifiers_feed_the_attributes()
    {
        var baseContent = InventoryTestKit.NewContent();
        var item = baseContent.Definitions.Items.Get(InventoryTestKit.Sword) with
        {
            Modifiers = [new AttributeModifier(AttributeKind.Strength, 500, Percent: true)],
        };
        var baseClass = baseContent.Definitions.Classes.Items[0];
        var characterClass = baseClass with
        {
            BaseStats = baseClass.BaseStats with { Strength = 2 },
            Modifiers =
            [
                new AttributeModifier(AttributeKind.Strength, 4),
                new AttributeModifier(AttributeKind.Strength, 2, PerLevel: true),
            ],
        };
        var content = WithDefinitions(
            baseContent,
            new DefinitionCatalog<ClassDefinition>([characterClass]),
            new DefinitionCatalog<ItemDefinition>([
                .. baseContent.Definitions.Items.Items.Select(value => value.Id == item.Id ? item : value),
            ])
        );
        var progression = new ProgressionState(0, 3, 0, 0, 0, 0, 0, 0);
        var equipment = EquipmentState.Empty.With((int)EquipmentSlot.Weapon, new ItemStack(InventoryTestKit.Sword, 1));

        Assert.True(
            DerivedVitals.TryResolveAttributes(
                content,
                new PlayerProfile(Core.Collections.FixedString64.From("Hero"), InventoryTestKit.HeroClass, 0),
                progression,
                equipment,
                out var attributes
            )
        );

        // base 2 + class flat 4 + per-level 2 * (3 - 1) = 10; +50% = 15.
        Assert.Equal(15, attributes.Strength);
    }

    [Fact]
    public void A_derived_stat_limit_keeps_dodge_below_one_hundred_percent()
    {
        var baseContent = InventoryTestKit.NewContent();
        var stats = new DefinitionCatalog<StatDefinition>([
            new StatDefinition
            {
                Id = new ContentId<StatDefinition>(Guid.Parse("94000000-0000-4000-8000-000000000001")),
                Key = "agility_bonus",
                Name = new LocalizationKey("stat.agility_bonus.name"),
                StartingValue = 80,
                Maximum = 999,
            },
            new StatDefinition
            {
                Id = new ContentId<StatDefinition>(Guid.Parse("94000000-0000-4000-8000-000000000002")),
                Key = "dodge",
                Name = new LocalizationKey("stat.dodge.name"),
                Formula = "agility_bonus + 50",
                Minimum = 0,
                Maximum = 99,
            },
        ]);
        var definitions = new DefinitionSet(
            baseContent.Definitions.Classes,
            baseContent.Definitions.Items,
            baseContent.Definitions.Npcs,
            baseContent.Definitions.Shops,
            baseContent.Definitions.Tilesets
        ) with
        {
            Stats = stats,
        };
        var content = new ContentSnapshot(
            baseContent.Revision,
            baseContent.SchemaVersion,
            definitions,
            baseContent.Maps,
            baseContent.Assets,
            baseContent.Rules,
            baseContent.Localization
        );
        var progression = new ProgressionState(0, 1, 0, 0, 0, 0, 0, 0);
        var extra = new[] { new StatChange(StatChangeSource.Status, "agility_bonus", 1000, Percent: true) };

        var values = DerivedVitals.ResolveCustomStats(
            content,
            progression,
            EquipmentState.Empty,
            profile: null,
            extraChanges: extra
        );

        // 80 + 100% = 160; dodge = 160 + 50 = 210, limited to 99, so 100% is unreachable.
        Assert.Equal(160, values.Get(0));
        Assert.Equal(99, values.Get(1));
    }

    private static ContentSnapshot WithDefinitions(
        ContentSnapshot content,
        DefinitionCatalog<ClassDefinition> classes,
        DefinitionCatalog<ItemDefinition> items
    )
    {
        var definitions = new DefinitionSet(
            classes,
            items,
            content.Definitions.Npcs,
            content.Definitions.Shops,
            content.Definitions.Tilesets
        ) with
        {
            Stats = content.Definitions.Stats,
            Vitals = content.Definitions.Vitals,
            EquipmentSlots = content.Definitions.EquipmentSlots,
            ItemCategories = content.Definitions.ItemCategories,
            DamageTypes = content.Definitions.DamageTypes,
            Rarities = content.Definitions.Rarities,
        };
        return new ContentSnapshot(
            content.Revision,
            content.SchemaVersion,
            definitions,
            content.Maps,
            content.Assets,
            content.Rules,
            content.Localization
        );
    }
}
