using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Localization;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Areas;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Statuses;

namespace CryBits.Gameplay.Server.Tests.Characters;

/// <summary>Covers the single shared stat derivation used by trap perception and summoned creatures.</summary>
public sealed class SingleStatDerivationTests
{
    private static readonly ContentId<ItemDefinition> CharmId = new(Guid.Parse("94000000-0000-4000-8000-000000000010"));

    private static readonly ContentId<StatusDefinition> BlessingId = new(
        Guid.Parse("94000000-0000-4000-8000-000000000011")
    );

    private static readonly ContentId<AreaDefinition> TrapId = new(Guid.Parse("94000000-0000-4000-8000-000000000012"));

    private static readonly ContentId<StatDefinition> BasePerceptionId = new(
        Guid.Parse("94000000-0000-4000-8000-000000000013")
    );

    private static readonly ContentId<StatDefinition> PerceptionId = new(
        Guid.Parse("94000000-0000-4000-8000-000000000014")
    );

    /// <summary>The allocation-free single-stat path matches the full derivation with class, item and status modifiers.</summary>
    [Fact]
    public void Single_stat_resolution_matches_the_full_derivation_and_trap_perception()
    {
        var content = Content(difficulty: 0);
        var zone = CoreSystemTestKit.NewZone(content, withSystems: false);
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2), hp: 100, mp: 50, level: 3);
        _ = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(5, 2), hp: 100, mp: 50);
        var equipment = EquipmentState.Empty.With(EquipmentSlot.Weapon, new ItemStack(CharmId, 1));
        zone.World.Add(player, equipment);
        var statuses = ActiveStatuses.Empty.WithSlot(0, new StatusInstance(BlessingId, default, 0, 0, 0, 1));
        zone.World.Add(player, statuses);

        Assert.True(DerivedVitals.TryResolveAttributes(content, zone.World, player, out var attributes));
        Assert.Equal(attributes.Will, DerivedVitals.ResolveStat(content, zone.World, player, "will"));
        Assert.Equal(attributes.Strength, DerivedVitals.ResolveStat(content, zone.World, player, "strength"));

        var progression = zone.World.Read<ProgressionState>(player);
        var profile = zone.World.Read<PlayerProfile>(player);
        var changes = new List<StatChange>();
        StatusRules.AddStatusChanges(changes, content, in statuses);
        var custom = DerivedVitals.ResolveCustomStats(content, progression, equipment, profile, changes);
        Assert.Equal(custom.Get(1), DerivedVitals.ResolveStat(content, zone.World, player, "perception"));

        var threshold = custom.Get(1);
        var atThreshold = WithTrap(content, threshold);
        var atZone = CoreSystemTestKit.NewZone(atThreshold, withSystems: false);
        var atPlayer = CoreSystemTestKit.AddPlayer(atZone, 1, new TilePosition(2, 2), hp: 100, mp: 50, level: 3);
        var atSource = CoreSystemTestKit.AddPlayer(atZone, 2, new TilePosition(5, 2), hp: 100, mp: 50);
        atZone.World.Add(atPlayer, equipment);
        atZone.World.Add(atPlayer, statuses);
        var trap = AddTrap(atZone, atSource);
        Assert.False(TrapSight.Hidden(atThreshold, atZone.World, atPlayer, [], trap));

        var above = WithTrap(content, threshold + 1);
        var aboveZone = CoreSystemTestKit.NewZone(above, withSystems: false);
        var abovePlayer = CoreSystemTestKit.AddPlayer(aboveZone, 1, new TilePosition(2, 2), hp: 100, mp: 50, level: 3);
        var aboveSource = CoreSystemTestKit.AddPlayer(aboveZone, 2, new TilePosition(5, 2), hp: 100, mp: 50);
        aboveZone.World.Add(abovePlayer, equipment);
        aboveZone.World.Add(abovePlayer, statuses);
        var aboveTrap = AddTrap(aboveZone, aboveSource);
        Assert.True(TrapSight.Hidden(above, aboveZone.World, abovePlayer, [], aboveTrap));
    }

    private static EntityHandle AddTrap(CoreZone zone, EntityHandle source)
    {
        var trap = zone.World.Create(CoreSystemTestKit.Key(99));
        zone.World.Add(
            trap,
            new Position(CoreSystemTestKit.Map, new TilePosition(2, 2).ToWorldCenter(), Direction.Down)
        );
        zone.World.Add(
            trap,
            new AreaState(
                TrapId,
                source,
                AreaShape.Circle,
                1,
                1,
                1,
                1,
                WarningUntilTick: 0,
                NextPulseTick: 0,
                PulsesLeft: 1,
                CreatedTick: 0
            )
        );
        return trap;
    }

    private static ContentSnapshot Content(int difficulty)
    {
        var baseContent = CoreSystemTestKit.NewContent();
        var baseClass = baseContent.Definitions.Classes.Items[0];
        var characterClass = baseClass with
        {
            BaseStats = new StatBlock(2, 4, 3, 1, 1),
            Modifiers =
            [
                new AttributeModifier(AttributeKind.Strength, 4),
                new AttributeModifier(AttributeKind.Will, 2, PerLevel: true),
            ],
            StatModifiers = [new StatModifier("perception_flat", 1)],
        };
        var charm = new ItemDefinition
        {
            Id = CharmId,
            Name = new LocalizationKey("item.charm.name"),
            Icon = CoreSystemTestKit.Asset,
            Kind = ItemKind.Equipment,
            Stackable = false,
            MaxStack = 1,
            Price = 1,
            EquipSlot = EquipmentSlot.Weapon,
            Modifiers = [new AttributeModifier(AttributeKind.Will, 2)],
            StatModifiers = [new StatModifier("perception_flat", 1)],
        };
        var blessing = new StatusDefinition
        {
            Id = BlessingId,
            Name = new LocalizationKey("status.blessing.name"),
            Key = "blessing",
            Polarity = StatusPolarity.Positive,
            Modifiers = [new AttributeModifier(AttributeKind.Will, 3)],
            StatModifiers = [new StatModifier("perception_flat", 2)],
        };
        var basePerception = new StatDefinition
        {
            Id = BasePerceptionId,
            Key = "perception_flat",
            Name = new LocalizationKey("stat.perception_flat.name"),
            StartingValue = 1,
            Minimum = 0,
            Maximum = 100,
        };
        var perception = new StatDefinition
        {
            Id = PerceptionId,
            Key = "perception",
            Name = new LocalizationKey("stat.perception.name"),
            Formula = "will + perception_flat",
            Minimum = 0,
            Maximum = 100,
        };
        var trap = TrapDefinition(difficulty);
        var definitions = baseContent.Definitions with
        {
            Classes = new DefinitionCatalog<ClassDefinition>([characterClass]),
            Items = new DefinitionCatalog<ItemDefinition>([charm]),
            Statuses = new DefinitionCatalog<StatusDefinition>([blessing]),
            Stats = new DefinitionCatalog<StatDefinition>([basePerception, perception]),
            Areas = new DefinitionCatalog<AreaDefinition>([trap]),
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

    private static ContentSnapshot WithTrap(ContentSnapshot content, int difficulty)
    {
        var definitions = content.Definitions.With(new DefinitionCatalog<AreaDefinition>([TrapDefinition(difficulty)]));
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

    private static AreaDefinition TrapDefinition(int difficulty) =>
        new()
        {
            Id = TrapId,
            Name = new LocalizationKey("area.perception_trap.name"),
            Description = new LocalizationKey("area.perception_trap.description"),
            IsTrap = true,
            Shape = AreaShape.Circle,
            RadiusTiles = 1,
            WarningTicks = 0,
            Pulses = 1,
            PulseIntervalTicks = 10,
            Targets = AreaTargets.Enemies,
            MaxPerOwner = 1,
            DetectionStatusKey = string.Empty,
            PerceptionStatKey = "perception",
            PerceptionDifficulty = difficulty,
            DetectionRadiusTiles = 8,
            EnterEffects = [new DamageEffect(1)],
        };
}
