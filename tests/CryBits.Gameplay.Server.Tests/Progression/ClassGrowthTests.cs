using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Localization;
using CryBits.Contracts.Commands;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Server.Tests.Inventory;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Progression;

/// <summary>Class experience curves, level rewards, class changes and stat resets.</summary>
public sealed class ClassGrowthTests
{
    private static readonly ContentId<ClassDefinition> Paladin = new(
        Guid.Parse("99999999-aaaa-4bbb-8ccc-dddddddddddd")
    );

    [Fact]
    public void Each_class_levels_on_its_own_curve()
    {
        var zone = NewZone();
        var hero = zone.AddPlayer(1, new TilePosition(1, 1));
        var mage = zone.AddPlayer(2, new TilePosition(2, 1));
        SetClass(zone, mage, InventoryTestKit.MageClass);

        Award(zone, 1, (hero, 60), (mage, 60));

        // The hero needs 50 for level 2; the mage's formula asks for 1000.
        Assert.Equal(2, zone.World.Read<ProgressionState>(hero).Level);
        Assert.Equal(1, zone.World.Read<ProgressionState>(mage).Level);
    }

    [Fact]
    public void A_level_reward_pays_items_points_and_effects_once()
    {
        var zone = NewZone();
        var hero = zone.AddPlayer(1, new TilePosition(1, 1));

        Award(zone, 1, (hero, 60));
        zone.RunPhase(SystemPhase.Simulation, 2);
        zone.RunPhase(SystemPhase.Simulation, 3);

        Assert.Equal(2, Count(zone, hero, InventoryTestKit.Rock));
        // Three for the level, four from the reward, five from its effect.
        Assert.Equal(12, zone.World.Read<ProgressionState>(hero).StatPoints);
        Assert.Equal(0, zone.World.Read<PendingLevelReward>(hero).Level);
    }

    [Fact]
    public void A_reward_that_does_not_fit_waits_whole_and_is_paid_once_there_is_room()
    {
        var zone = NewZone();
        var hero = zone.AddPlayer(1, new TilePosition(1, 1), inventory: InventoryTestKit.Full(InventoryTestKit.Sword));

        Award(zone, 1, (hero, 60));
        zone.RunPhase(SystemPhase.Simulation, 2);

        Assert.Equal(
            CommandRejectionReason.RewardWaiting,
            Assert.Single(zone.Events<CommandRejectedEvent>().ToArray()).Reason
        );
        Assert.Equal(0, Count(zone, hero, InventoryTestKit.Rock));
        Assert.Equal(3, zone.World.Read<ProgressionState>(hero).StatPoints);
        Assert.Equal(2, zone.World.Read<PendingLevelReward>(hero).Level);

        // Said once, not every tick.
        zone.RunPhase(SystemPhase.Simulation, 3);
        Assert.Empty(zone.Events<CommandRejectedEvent>().ToArray());

        using (var write = zone.World.Write<InventoryState>(hero))
        {
            write.Value = InventoryState.Empty;
        }

        zone.RunPhase(SystemPhase.Simulation, 4);
        zone.RunPhase(SystemPhase.Simulation, 5);

        Assert.Equal(2, Count(zone, hero, InventoryTestKit.Rock));
        Assert.Equal(12, zone.World.Read<ProgressionState>(hero).StatPoints);
    }

    [Fact]
    public void An_owed_reward_survives_a_save_and_a_restore()
    {
        var zone = NewZone();
        var hero = zone.AddPlayer(1, new TilePosition(1, 1), inventory: InventoryTestKit.Full(InventoryTestKit.Sword));
        Award(zone, 1, (hero, 60));
        zone.RunPhase(SystemPhase.Simulation, 2);

        var scope = new Contracts.Modules.SaveScope(ContentSnapshot.Empty, Tick.Zero);
        var sections = new List<Contracts.Modules.ModuleSaveSection>();
        zone.World.Components.CaptureSaved(zone.World, hero, in scope, sections);
        var saved = Assert.Single(sections, static section => section.Name == "rpg.level_reward");
        var other = zone.AddPlayer(2, new TilePosition(2, 1));

        Assert.True(zone.World.Components.TryRestoreSaved(zone.World, other, in scope, saved));
        Assert.Equal(zone.World.Read<PendingLevelReward>(hero), zone.World.Read<PendingLevelReward>(other));
    }

    [Fact]
    public void Changing_class_needs_the_parent_class_and_the_level()
    {
        var zone = NewZone();
        var young = zone.AddPlayer(1, new TilePosition(1, 1), level: 9);
        var mage = zone.AddPlayer(2, new TilePosition(2, 1), level: 10);
        SetClass(zone, mage, InventoryTestKit.MageClass);

        Run(zone, young, new ChangeClassEffect(Paladin));
        Run(zone, mage, new ChangeClassEffect(Paladin));

        Assert.Equal(InventoryTestKit.HeroClass, zone.World.Read<PlayerProfile>(young).Class);
        Assert.Equal(InventoryTestKit.MageClass, zone.World.Read<PlayerProfile>(mage).Class);
    }

    [Fact]
    public void A_promotion_keeps_the_level_and_derives_vitals_from_the_new_class()
    {
        var zone = NewZone();
        var hero = zone.AddPlayer(1, new TilePosition(1, 1), level: 10, experience: 5000, endurance: 4);

        Run(zone, hero, new ChangeClassEffect(Paladin));

        var progression = zone.World.Read<ProgressionState>(hero);
        Assert.Equal(Paladin, zone.World.Read<PlayerProfile>(hero).Class);
        Assert.Equal(10, progression.Level);
        Assert.Equal(0, progression.Endurance);
        Assert.Equal(4, progression.StatPoints);
        // Base pool 300 plus the paladin's 10 endurance.
        Assert.Equal(310, zone.World.Read<VitalPools>(hero).MaxHp);
    }

    [Fact]
    public void Starting_over_in_another_class_leaves_no_points_and_pays_no_reward_twice()
    {
        var zone = NewZone();
        var hero = zone.AddPlayer(1, new TilePosition(1, 1), endurance: 2);
        Award(zone, 1, (hero, 60));
        zone.RunPhase(SystemPhase.Simulation, 2);

        Run(zone, hero, new ChangeClassEffect(InventoryTestKit.MageClass));

        var reset = zone.World.Read<ProgressionState>(hero);
        Assert.Equal((1, 0, 0), (reset.Level, reset.StatPoints, reset.Endurance));

        Run(zone, hero, new ChangeClassEffect(InventoryTestKit.HeroClass));
        Award(zone, 3, (hero, 60));
        zone.RunPhase(SystemPhase.Simulation, 4);

        // Three for the level again; the class reward of level 2 was already received.
        Assert.Equal(2, zone.World.Read<ProgressionState>(hero).Level);
        Assert.Equal(3, zone.World.Read<ProgressionState>(hero).StatPoints);
        Assert.Equal(2, Count(zone, hero, InventoryTestKit.Rock));
    }

    [Fact]
    public void A_paid_reset_keeps_the_price_when_nothing_was_spent()
    {
        var zone = NewZone();
        var fresh = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Gold, 30))
        );
        var spent = zone.AddPlayer(
            2,
            new TilePosition(2, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Gold, 30)),
            endurance: 2
        );

        Pay(zone, fresh);
        Pay(zone, spent);

        Assert.Equal(30, Count(zone, fresh, InventoryTestKit.Gold));
        Assert.Equal(10, Count(zone, spent, InventoryTestKit.Gold));
        Assert.Equal(2, zone.World.Read<ProgressionState>(spent).StatPoints);

        static void Pay(InventoryZone zone, EntityHandle who)
        {
            var action = new EffectAction(1, [], 0);
            zone.AddCommand(new EffectRequest(who, who, new TakeItemEffect(InventoryTestKit.Gold, 20), Action: action));
            zone.AddCommand(new EffectRequest(who, who, new ResetStatsEffect(), Action: action));
            zone.RunPhase(SystemPhase.Simulation, 1);
        }
    }

    private static void Run(InventoryZone zone, EntityHandle who, Effect effect)
    {
        zone.AddCommand(new EffectRequest(who, who, effect));
        zone.RunPhase(SystemPhase.Simulation, 1);
    }

    private static void Award(InventoryZone zone, long tick, params (EntityHandle Who, long Amount)[] awards)
    {
        foreach (var (who, amount) in awards)
        {
            zone.StageEvent(new ExperienceAwardedEvent(who, amount, new Tick(tick)));
            zone.RunPhase(SystemPhase.PostSimulation, tick);
        }
    }

    private static void SetClass(InventoryZone zone, EntityHandle who, ContentId<ClassDefinition> classId)
    {
        using var write = zone.World.Write<PlayerProfile>(who);
        write.Value = write.Value with { Class = classId };
    }

    private static int Count(InventoryZone zone, EntityHandle who, ContentId<ItemDefinition> item)
    {
        var inventory = zone.World.Read<InventoryState>(who);
        var total = 0;
        for (var slot = 0; slot < InventoryState.Capacity; slot++)
        {
            var stack = inventory.GetSlot(slot);
            if (stack.Item == item)
            {
                total += stack.Amount;
            }
        }

        return total;
    }

    private static InventoryZone NewZone()
    {
        var basis = InventoryTestKit.NewContent();
        var hero = basis.Definitions.Classes.Get(InventoryTestKit.HeroClass) with
        {
            KeepLevelOnChange = false,
            ExperienceTable = [50, 100000],
            LevelRewards =
            [
                new LevelRewardDefinition
                {
                    Level = 2,
                    StatPoints = 4,
                    Effects = [new GiveItemEffect(InventoryTestKit.Rock, 2), new GiveStatPointsEffect(5)],
                },
            ],
        };
        var mage = basis.Definitions.Classes.Get(InventoryTestKit.MageClass) with
        {
            ExperienceFormula = "level * 500",
            KeepLevelOnChange = false,
        };
        var paladin = hero with
        {
            Id = Paladin,
            Name = new LocalizationKey("class.paladin.name"),
            BaseStats = new StatBlock(3, 10, 3, 1, 1),
            BaseVitals = new Content.Definitions.Stats.Vitals(300, 50, 300, 50),
            ExperienceTable = [],
            LevelRewards = [],
            KeepLevelOnChange = true,
            Locked = true,
            ParentClass = InventoryTestKit.HeroClass,
            RequiredLevel = 10,
            ResetStatsOnChange = true,
        };
        var definitions = new DefinitionSet(
            new DefinitionCatalog<ClassDefinition>([hero, mage, paladin]),
            basis.Definitions.Items,
            basis.Definitions.Npcs,
            basis.Definitions.Shops,
            basis.Definitions.Tilesets
        );
        return InventoryTestKit.NewZone(
            new ContentSnapshot(
                basis.Revision,
                basis.SchemaVersion,
                definitions,
                basis.Maps,
                basis.Assets,
                basis.Rules,
                basis.Localization
            )
        );
    }
}
