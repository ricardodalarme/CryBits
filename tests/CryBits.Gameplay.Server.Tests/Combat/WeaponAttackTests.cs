using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Localization;
using CryBits.Content.Rules;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Combat;
using CryBits.Gameplay.Server.Maps;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Combat;

/// <summary>Fixed-seed scenarios for the reach, shape, speed and shots of weapons.</summary>
public sealed class WeaponAttackTests
{
    private static readonly ContentId<ItemDefinition> Blade = new(Guid.Parse("90000000-0000-4000-8000-000000000021"));
    private static readonly ContentId<ItemDefinition> Other = new(Guid.Parse("90000000-0000-4000-8000-000000000022"));

    [Fact]
    public void A_sweep_hits_the_nearest_up_to_its_limit_all_around()
    {
        var zone = Zone(new WeaponProfile { Shape = WeaponShape.Circle, MaxTargets = 3 });
        var attacker = Armed(zone, new TilePosition(3, 3));
        var right = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(4, 3));
        var left = CoreSystemTestKit.AddNpc(zone, 3, new TilePosition(2, 3));
        var below = CoreSystemTestKit.AddNpc(zone, 4, new TilePosition(3, 4));
        var diagonal = CoreSystemTestKit.AddNpc(zone, 5, new TilePosition(4, 4));

        Attack(zone, attacker, right, 5);

        Assert.All([right, left, below], target => Assert.True(Hp(zone, target) < 20));
        Assert.Equal(20, Hp(zone, diagonal));
    }

    [Fact]
    public void A_thrust_hits_the_row_ahead_and_nothing_beside_it()
    {
        var zone = Zone(new WeaponProfile { Shape = WeaponShape.Line, RangeTiles = 2 });
        var attacker = Armed(zone, new TilePosition(1, 1));
        var near = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));
        var far = CoreSystemTestKit.AddNpc(zone, 3, new TilePosition(3, 1));
        var beside = CoreSystemTestKit.AddNpc(zone, 4, new TilePosition(2, 2));

        Attack(zone, attacker, far, 5);

        Assert.True(Hp(zone, near) < 20);
        Assert.True(Hp(zone, far) < 20);
        Assert.Equal(20, Hp(zone, beside));
    }

    [Fact]
    public void A_line_weapon_refuses_a_target_at_its_side()
    {
        var zone = Zone(new WeaponProfile { Shape = WeaponShape.Line, RangeTiles = 2 });
        var attacker = Armed(zone, new TilePosition(1, 1));
        var diagonal = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 2));

        Attack(zone, attacker, diagonal, 5);

        Assert.Equal(
            CommandRejectionReason.OutOfRangeTarget,
            Assert.Single(zone.Events<CommandRejectedEvent>().ToArray()).Reason
        );
        Assert.Equal(20, Hp(zone, diagonal));
        Assert.Empty(zone.Events<SwungEvent>().ToArray());
    }

    [Fact]
    public void A_line_weapon_whiffs_when_the_target_steps_aside_during_the_wind_up()
    {
        var zone = Zone(
            new WeaponProfile
            {
                Shape = WeaponShape.Line,
                RangeTiles = 2,
                WindUpTicks = 3,
                RecoveryTicks = 6,
            }
        );
        var attacker = Armed(zone, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(3, 1));

        Attack(zone, attacker, target, 5);
        using (var write = zone.World.Write<Position>(target))
        {
            write.Value = write.Value with { World = new TilePosition(2, 2).ToWorldCenter() };
        }

        zone.RunPhase(SystemPhase.Simulation, 8);

        Assert.Empty(zone.Events<DamageDealtEvent>().ToArray());
        Assert.Equal(20, Hp(zone, target));
    }

    [Fact]
    public void A_target_shape_weapon_hits_only_the_aimed_target()
    {
        var zone = Zone(new WeaponProfile { Shape = WeaponShape.Target, RangeTiles = 2 });
        var attacker = Armed(zone, new TilePosition(1, 1));
        var aimed = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));
        var beside = CoreSystemTestKit.AddNpc(zone, 3, new TilePosition(1, 2));

        Attack(zone, attacker, aimed, 5);
        var afterFirst = Hp(zone, aimed);
        Assert.True(afterFirst < 20);
        Assert.Equal(20, Hp(zone, beside));

        Attack(zone, attacker, EntityHandle.None, 28);

        Assert.Equal(afterFirst, Hp(zone, aimed));
        Assert.Equal(20, Hp(zone, beside));
    }

    [Fact]
    public void A_quick_weapon_hits_one_for_its_share_of_the_damage_and_recovers_sooner()
    {
        var zone = Zone(
            new WeaponProfile
            {
                MaxTargets = 1,
                RecoveryTicks = 9,
                DamagePercent = 50,
            }
        );
        var attacker = Armed(zone, new TilePosition(1, 1));
        var aimed = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));
        var other = CoreSystemTestKit.AddNpc(zone, 3, new TilePosition(2, 2));

        Attack(zone, attacker, aimed, 5);
        Assert.Equal(14, Hp(zone, aimed));
        Assert.Equal(20, Hp(zone, other));

        Attack(zone, attacker, aimed, 14);
        Assert.Equal(14, Hp(zone, aimed));

        Attack(zone, attacker, aimed, 15);
        Assert.Equal(8, Hp(zone, aimed));
    }

    [Fact]
    public void Changing_weapon_does_not_shorten_the_recovery_of_the_swing_made()
    {
        var zone = Zone(new WeaponProfile { RecoveryTicks = 39 }, new WeaponProfile { RecoveryTicks = 4 });
        var attacker = Armed(zone, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));
        Attack(zone, attacker, target, 5);
        using (var write = zone.World.Write<EquipmentState>(attacker))
        {
            write.Value = write.Value.With(EquipmentSlot.Weapon, new ItemStack(Other, 1));
        }

        Attack(zone, attacker, target, 15);

        var rejection = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(CommandRejectionReason.OnCooldown, rejection.Reason);
    }

    [Fact]
    public void A_bow_shot_flies_and_hits_the_first_in_its_way()
    {
        var zone = Zone(
            new WeaponProfile
            {
                Shape = WeaponShape.Projectile,
                RangeTiles = 6,
                ProjectileSpeed = 512,
            }
        );
        var attacker = Armed(zone, new TilePosition(1, 1));
        var first = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(4, 1));
        var behind = CoreSystemTestKit.AddNpc(zone, 3, new TilePosition(6, 1));

        Attack(zone, attacker, behind, 5);
        Assert.Equal(20, Hp(zone, first));
        Assert.False(zone.World.Read<Casting>(attacker).Projectiles[0].IsEmpty);

        for (var tick = 6; tick < 20; tick++)
        {
            zone.RunPhase(SystemPhase.Simulation, tick);
        }

        Assert.True(Hp(zone, first) < 20);
        Assert.Equal(20, Hp(zone, behind));
        Assert.True(zone.World.Read<Casting>(attacker).Projectiles[0].IsEmpty);
    }

    [Theory]
    [InlineData(WeaponShape.Arc, true)]
    [InlineData(WeaponShape.Projectile, false)]
    public void A_hit_shows_on_the_one_hit_and_only_a_swing_waits_for_its_blow(WeaponShape shape, bool waits)
    {
        var spark = new ContentId<VisualEffectDefinition>(Guid.Parse("7e000000-0000-4000-8000-000000000001"));
        var zone = Zone(
            new WeaponProfile
            {
                Shape = shape,
                RangeTiles = 3,
                ProjectileSpeed = shape == WeaponShape.Projectile ? 512 : 0,
                ImpactVisual = spark,
            }
        );
        var attacker = Armed(zone, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        var cues = new List<VisualCueEvent>();
        Attack(zone, attacker, target, 5);
        cues.AddRange(zone.Events<VisualCueEvent>().ToArray());
        for (var tick = 6; tick < 12; tick++)
        {
            zone.RunPhase(SystemPhase.Simulation, tick);
            cues.AddRange(zone.Events<VisualCueEvent>().ToArray());
        }

        var cue = Assert.Single(cues);
        Assert.Equal((target, attacker, spark, waits), (cue.Entity, cue.Source, cue.Visual, cue.OnBlow));
    }

    [Fact]
    public void A_swing_shows_on_the_attacker_even_when_nothing_is_hit()
    {
        var arc = new ContentId<VisualEffectDefinition>(Guid.Parse("7e000000-0000-4000-8000-000000000002"));
        var zone = Zone(
            new WeaponProfile
            {
                Shape = WeaponShape.Arc,
                RangeTiles = 1,
                SwingVisual = arc,
            }
        );
        var attacker = Armed(zone, new TilePosition(1, 1));

        Attack(zone, attacker, EntityHandle.None, 5);

        var cue = Assert.Single(zone.Events<VisualCueEvent>().ToArray());
        Assert.Equal((attacker, attacker, arc, true), (cue.Entity, cue.Source, cue.Visual, cue.Swing));
    }

    [Fact]
    public void A_wall_stops_a_bow_shot()
    {
        var zone = Zone(
            tile => tile == new TilePosition(3, 1),
            new WeaponProfile
            {
                Shape = WeaponShape.Projectile,
                RangeTiles = 6,
                ProjectileSpeed = 512,
            }
        );
        var attacker = Armed(zone, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(5, 1));

        // Shot without a target: the way the archer faces.
        using (var write = zone.World.Write<Position>(attacker))
        {
            write.Value = write.Value with { Facing = Direction.Right };
        }

        Attack(zone, attacker, EntityHandle.None, 5);
        for (var tick = 6; tick < 20; tick++)
        {
            zone.RunPhase(SystemPhase.Simulation, tick);
        }

        Assert.Equal(20, Hp(zone, target));
        Assert.True(zone.World.Read<Casting>(attacker).Projectiles[0].IsEmpty);
    }

    private static int Hp(CoreZone zone, EntityHandle entity) => zone.World.Read<VitalPools>(entity).Hp;

    private static void Attack(CoreZone zone, EntityHandle attacker, EntityHandle target, long tick)
    {
        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, tick);
    }

    private static EntityHandle Armed(CoreZone zone, TilePosition tile)
    {
        var player = CoreSystemTestKit.AddPlayer(zone, 1, tile);
        zone.World.Add(player, EquipmentState.Empty.With(EquipmentSlot.Weapon, new ItemStack(Blade, 1)));
        zone.World.Add(player, Casting.Empty);
        return player;
    }

    private static CoreZone Zone(params WeaponProfile[] weapons) => Zone(null, weapons);

    private static CoreZone Zone(Func<TilePosition, bool>? blocked, params WeaponProfile[] weapons)
    {
        var rules = CoreSystemTestKit.Rules(
            movement: new MovementRules(1024, 1024, 3, 2),
            combat: new CombatRules(10, 0, 0, 1500, 0, 1, 22, 1),
            vitals: new VitalsRules(0, 0, 0)
        );
        var basis = CoreSystemTestKit.NewContent(rules, blocked);
        var items = weapons.Select(
            (weapon, index) =>
                new ItemDefinition
                {
                    Id = index == 0 ? Blade : Other,
                    Name = new LocalizationKey("item.blade.name"),
                    Icon = CoreSystemTestKit.Asset,
                    Kind = ItemKind.Equipment,
                    Stackable = false,
                    MaxStack = 1,
                    EquipSlot = EquipmentSlot.Weapon,
                    Price = 1,
                    Weapon = weapon,
                }
        );
        var definitions = new DefinitionSet(
            basis.Definitions.Classes,
            new DefinitionCatalog<ItemDefinition>([.. items]),
            basis.Definitions.Npcs,
            basis.Definitions.Shops,
            basis.Definitions.Tilesets
        );
        return CoreSystemTestKit.NewZone(
            new ContentSnapshot(
                basis.Revision,
                basis.SchemaVersion,
                definitions,
                basis.Maps,
                basis.Assets,
                basis.Rules,
                basis.Localization
            ),
            additional: [new ProjectileSystem(), new MapAreaSystem()]
        );
    }
}
