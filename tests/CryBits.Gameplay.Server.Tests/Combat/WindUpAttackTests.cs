using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Localization;
using CryBits.Content.Rules;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Combat;

/// <summary>Fixed-seed scenarios for wind-up, hit and recovery timing in ticks.</summary>
public sealed class WindUpAttackTests
{
    private static readonly ContentId<ItemDefinition> Blade = new(Guid.Parse("91000000-0000-4000-8000-000000000021"));
    private static readonly ContentId<StatusDefinition> Stun = new(Guid.Parse("92000000-0000-4000-8000-000000000031"));

    /// <summary>The blow lands on its tick, not before, and recovery gates the next attack.</summary>
    [Fact]
    public void Wind_up_lands_on_its_tick_and_recovery_gates_the_next_attack()
    {
        var zone = Zone(
            new WeaponProfile
            {
                WindUpTicks = 3,
                HitTicks = 1,
                RecoveryTicks = 6,
            }
        );
        var attacker = Armed(zone, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        Assert.Equal(20, Hp(zone, target));
        Assert.Equal(5, Assert.Single(zone.Events<SwungEvent>().ToArray()).Tick.Value);
        var started = zone.World.Read<AttackState>(attacker);
        Assert.Equal(
            (target, 8L, 5L, 10),
            (started.PendingTarget, started.PendingHitTick, started.LastSwingTick, started.CooldownTicks)
        );

        zone.RunPhase(SystemPhase.Simulation, 6);
        Assert.Empty(zone.Events<DamageDealtEvent>().ToArray());
        zone.RunPhase(SystemPhase.Simulation, 7);
        Assert.Empty(zone.Events<DamageDealtEvent>().ToArray());
        Assert.Equal(20, Hp(zone, target));

        zone.RunPhase(SystemPhase.Simulation, 8);
        var hit = Assert.Single(zone.Events<DamageDealtEvent>().ToArray());
        Assert.Equal((target, 8L), (hit.Victim, hit.Tick.Value));
        Assert.Equal(8, Hp(zone, target));
        var landed = zone.World.Read<AttackState>(attacker);
        Assert.Equal((0L, 8L), (landed.PendingHitTick, landed.LastAttackTick));

        // The same blow does not land a second time on the following tick.
        zone.RunPhase(SystemPhase.Simulation, 9);
        Assert.Empty(zone.Events<DamageDealtEvent>().ToArray());
        Assert.Equal(8, Hp(zone, target));

        // Ten ticks after the swing began, the next attack starts; before that it is refused.
        zone.AddCommand(new PlayerCommand<Attack>(attacker, 2, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 14);
        Assert.Equal(
            CommandRejectionReason.OnCooldown,
            Assert.Single(zone.Events<CommandRejectedEvent>().ToArray()).Reason
        );

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 3, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 15);
        Assert.Empty(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(18L, zone.World.Read<AttackState>(attacker).PendingHitTick);

        zone.RunPhase(SystemPhase.Simulation, 18);
        Assert.True(Hp(zone, target) < 8);
    }

    /// <summary>A target that leaves reach during the wind-up is not hit.</summary>
    [Fact]
    public void A_target_that_moves_out_of_range_during_wind_up_is_not_hit()
    {
        var zone = Zone(new WeaponProfile { WindUpTicks = 3, RecoveryTicks = 6 });
        var attacker = Armed(zone, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        Move(zone, target, new TilePosition(5, 1));
        zone.RunPhase(SystemPhase.Simulation, 8);

        Assert.Empty(zone.Events<DamageDealtEvent>().ToArray());
        Assert.Equal(20, Hp(zone, target));
        Assert.Equal(0L, zone.World.Read<AttackState>(attacker).PendingHitTick);
    }

    /// <summary>A target that dies during the wind-up is not hit again.</summary>
    [Fact]
    public void A_target_that_dies_during_wind_up_is_not_hit()
    {
        var zone = Zone(new WeaponProfile { WindUpTicks = 3, RecoveryTicks = 6 });
        var attacker = Armed(zone, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        using (var write = zone.World.Write<VitalPools>(target))
        {
            write.Value = new VitalPools(0, 0, 20, 0);
        }

        zone.RunPhase(SystemPhase.Simulation, 8);

        Assert.Empty(zone.Events<DamageDealtEvent>().ToArray());
        Assert.Equal(0, Hp(zone, target));
    }

    /// <summary>A target that warps to another map during the wind-up is not hit.</summary>
    [Fact]
    public void A_target_that_warps_during_wind_up_is_not_hit()
    {
        var zone = Zone(new WeaponProfile { WindUpTicks = 3, RecoveryTicks = 6 });
        var attacker = Armed(zone, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        using (var write = zone.World.Write<Position>(target))
        {
            write.Value = write.Value with { Map = CoreSystemTestKit.WarpMap };
        }

        zone.RunPhase(SystemPhase.Simulation, 8);

        Assert.Empty(zone.Events<DamageDealtEvent>().ToArray());
        Assert.Equal(20, Hp(zone, target));
    }

    /// <summary>A wall between the attacker and where the target stepped during the wind-up blocks the hit.</summary>
    [Fact]
    public void A_target_that_steps_behind_a_wall_during_wind_up_is_not_hit()
    {
        var zone = Zone(
            tile => tile == new TilePosition(3, 1),
            new WeaponProfile
            {
                Shape = WeaponShape.Arc,
                RangeTiles = 3,
                WindUpTicks = 3,
                RecoveryTicks = 6,
            }
        );
        var attacker = Armed(zone, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        Move(zone, target, new TilePosition(4, 1));
        zone.RunPhase(SystemPhase.Simulation, 8);

        Assert.Empty(zone.Events<DamageDealtEvent>().ToArray());
        Assert.Equal(20, Hp(zone, target));
    }

    /// <summary>An attacker that warps away during the wind-up loses the winding-up attack.</summary>
    [Fact]
    public void An_attacker_that_warps_during_wind_up_drops_the_hit()
    {
        var zone = Zone(new WeaponProfile { WindUpTicks = 3, RecoveryTicks = 6 });
        var attacker = Armed(zone, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);
        zone.World.MoveToNewPlace(attacker);

        Assert.Equal(0L, zone.World.Read<AttackState>(attacker).PendingHitTick);
        zone.RunPhase(SystemPhase.Simulation, 8);

        Assert.Empty(zone.Events<DamageDealtEvent>().ToArray());
        Assert.Equal(20, Hp(zone, target));
    }

    /// <summary>An attacker that dies during the wind-up does not land its blow.</summary>
    [Fact]
    public void An_attacker_that_dies_during_wind_up_does_not_hit()
    {
        var zone = Zone(new WeaponProfile { WindUpTicks = 3, RecoveryTicks = 6 });
        var attacker = Armed(zone, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);
        using (var write = zone.World.Write<VitalPools>(attacker))
        {
            write.Value = new VitalPools(0, 0, 100, 50);
        }

        zone.RunPhase(SystemPhase.Simulation, 8);

        Assert.Empty(zone.Events<DamageDealtEvent>().ToArray());
        Assert.Equal(20, Hp(zone, target));
    }

    /// <summary>An attacker that is stunned with CannotAttack during the wind-up does not land its blow.</summary>
    [Fact]
    public void An_attacker_stunned_during_wind_up_does_not_hit()
    {
        var zone = StunZone(new WeaponProfile { WindUpTicks = 3, RecoveryTicks = 6 });
        var attacker = Armed(zone, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);
        zone.World.Add(
            attacker,
            ActiveStatuses.Empty.WithSlot(0, new StatusInstance(Stun, EntityKey.Empty, 100, 0, 0, 1))
        );

        zone.RunPhase(SystemPhase.Simulation, 6);
        zone.RunPhase(SystemPhase.Simulation, 7);
        zone.RunPhase(SystemPhase.Simulation, 8);

        Assert.Empty(zone.Events<DamageDealtEvent>().ToArray());
        Assert.Equal(20, Hp(zone, target));
    }

    /// <summary>An attacker that disconnects (its entity is gone) during the wind-up does not land its blow.</summary>
    [Fact]
    public void An_attacker_that_disconnects_during_wind_up_does_not_hit()
    {
        var zone = Zone(new WeaponProfile { WindUpTicks = 3, RecoveryTicks = 6 });
        var attacker = Armed(zone, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);
        Assert.True(zone.World.Destroy(attacker));

        zone.RunPhase(SystemPhase.Simulation, 8);

        Assert.Empty(zone.Events<DamageDealtEvent>().ToArray());
        Assert.Equal(20, Hp(zone, target));
    }

    /// <summary>A hit phase longer than one tick still lands on its first tick and lengthens the cycle.</summary>
    [Fact]
    public void A_longer_hit_phase_lands_once_and_extends_the_recovery_gate()
    {
        var zone = Zone(
            new WeaponProfile
            {
                WindUpTicks = 2,
                HitTicks = 3,
                RecoveryTicks = 4,
            }
        );
        var attacker = Armed(zone, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);
        Assert.Equal(20, Hp(zone, target));
        zone.RunPhase(SystemPhase.Simulation, 6);
        Assert.Equal(20, Hp(zone, target));

        zone.RunPhase(SystemPhase.Simulation, 7);
        Assert.Equal(8, Hp(zone, target));
        Assert.Single(zone.Events<DamageDealtEvent>().ToArray());

        zone.RunPhase(SystemPhase.Simulation, 8);
        zone.RunPhase(SystemPhase.Simulation, 9);
        Assert.Empty(zone.Events<DamageDealtEvent>().ToArray());
        Assert.Equal(8, Hp(zone, target));

        // Cycle is wind-up 2 + hit 3 + recovery 4 = 9 ticks: tick 13 is refused, tick 14 starts.
        zone.AddCommand(new PlayerCommand<Attack>(attacker, 2, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 13);
        Assert.Equal(
            CommandRejectionReason.OnCooldown,
            Assert.Single(zone.Events<CommandRejectedEvent>().ToArray()).Reason
        );
        zone.AddCommand(new PlayerCommand<Attack>(attacker, 3, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 14);
        Assert.Empty(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(16L, zone.World.Read<AttackState>(attacker).PendingHitTick);
    }

    /// <summary>An NPC attack also waits for its wind-up before the blow lands.</summary>
    [Fact]
    public void An_npc_attack_waits_for_its_wind_up()
    {
        var zone = NpcWeaponZone(
            new WeaponProfile
            {
                Shape = WeaponShape.Arc,
                RangeTiles = 1,
                WindUpTicks = 2,
                HitTicks = 1,
                RecoveryTicks = 3,
            }
        );
        var npc = CoreSystemTestKit.AddNpc(zone, 1, new TilePosition(1, 1));
        var player = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(2, 1));
        using (var write = zone.World.Write<NpcState>(npc))
        {
            write.Value = write.Value with { Target = player };
        }

        zone.RunPhase(SystemPhase.Simulation, 5);
        Assert.Equal(100, Hp(zone, player));
        Assert.Equal(7L, zone.World.Read<AttackState>(npc).PendingHitTick);

        zone.RunPhase(SystemPhase.Simulation, 6);
        Assert.Equal(100, Hp(zone, player));

        zone.RunPhase(SystemPhase.Simulation, 7);
        Assert.True(Hp(zone, player) < 100);
        Assert.Equal(7L, zone.Events<DamageDealtEvent>().ToArray()[0].Tick.Value);
    }

    /// <summary>Without a weapon the game's own wind-up, hit and recovery rules pace the blow.</summary>
    [Fact]
    public void Rules_timing_is_used_without_a_weapon()
    {
        var rules = CoreSystemTestKit.Rules(
            movement: new MovementRules(1024, 1024, 3, 2),
            combat: new CombatRules(10, 1, 0, 1500, 2, 1, 4, 1),
            vitals: new VitalsRules(0, 0, 0)
        );
        var zone = CoreSystemTestKit.NewZone(CoreSystemTestKit.NewContent(rules));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);
        Assert.Equal(20, Hp(zone, target));
        Assert.Equal(7L, zone.World.Read<AttackState>(attacker).PendingHitTick);

        zone.RunPhase(SystemPhase.Simulation, 6);
        Assert.Equal(20, Hp(zone, target));
        zone.RunPhase(SystemPhase.Simulation, 7);
        Assert.Equal(8, Hp(zone, target));

        // The cycle is wind-up 2 + hit 1 + recovery 4 = 7 ticks.
        zone.AddCommand(new PlayerCommand<Attack>(attacker, 2, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 11);
        Assert.Equal(
            CommandRejectionReason.OnCooldown,
            Assert.Single(zone.Events<CommandRejectedEvent>().ToArray()).Reason
        );
        zone.AddCommand(new PlayerCommand<Attack>(attacker, 3, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 12);
        Assert.Empty(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(14L, zone.World.Read<AttackState>(attacker).PendingHitTick);
    }

    /// <summary>Two runs of the same wind-up fight with the same seed land the same blows.</summary>
    [Fact]
    public void Wind_up_fights_repeat_for_the_same_seed_and_ticks()
    {
        static (long Tick, int Amount, bool Critical, HitOutcome Outcome)[] Run()
        {
            var rules = CoreSystemTestKit.Rules(
                movement: new MovementRules(1024, 1024, 3, 2),
                combat: new CombatRules(10, 1, 500, 1500, 3, 1, 4, 1)
                {
                    EnableAccuracy = true,
                    BaseHitChancePerMille = 700,
                    RandomSpreadPerMille = 200,
                },
                vitals: new VitalsRules(0, 0, 0)
            );
            var zone = CoreSystemTestKit.NewZone(CoreSystemTestKit.NewContent(rules));
            var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
            var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1), hp: 200);
            var seen = new List<(long, int, bool, HitOutcome)>();
            for (var tick = 5; tick <= 24; tick++)
            {
                if (tick is 5 or 13 or 21)
                {
                    zone.AddCommand(new PlayerCommand<Attack>(attacker, (uint)tick, new Attack(target)));
                }

                zone.RunPhase(SystemPhase.Simulation, tick);
                foreach (var hit in zone.Events<DamageDealtEvent>().ToArray())
                {
                    seen.Add((hit.Tick.Value, hit.Amount, hit.Critical, hit.Outcome));
                }
            }

            return [.. seen];
        }

        var once = Run();

        Assert.NotEmpty(once);
        Assert.Equal(once, Run());
    }

    private static int Hp(CoreZone zone, EntityHandle entity) => zone.World.Read<VitalPools>(entity).Hp;

    private static void Move(CoreZone zone, EntityHandle entity, TilePosition tile)
    {
        using var write = zone.World.Write<Position>(entity);
        write.Value = write.Value with { World = tile.ToWorldCenter() };
    }

    private static EntityHandle Armed(CoreZone zone, TilePosition tile)
    {
        var player = CoreSystemTestKit.AddPlayer(zone, 1, tile);
        zone.World.Add(player, EquipmentState.Empty.With(EquipmentSlot.Weapon, new ItemStack(Blade, 1)));
        zone.World.Add(player, Shared.Spells.Casting.Empty);
        return player;
    }

    private static CoreZone Zone(WeaponProfile weapon) => Zone(null, weapon);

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
                    Id =
                        index == 0
                            ? Blade
                            : new ContentId<ItemDefinition>(
                                Guid.Parse($"91000000-0000-4000-8000-00000000002{index + 2}")
                            ),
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
            )
        );
    }

    private static CoreZone NpcWeaponZone(WeaponProfile weapon)
    {
        var rules = CoreSystemTestKit.Rules(
            movement: new MovementRules(1024, 1024, 3, 2),
            combat: new CombatRules(10, 0, 0, 1500, 0, 1, 22, 1),
            vitals: new VitalsRules(0, 0, 0)
        );
        var basis = CoreSystemTestKit.NewContent(rules);
        var npc = basis.Definitions.Npcs.Items[0] with { Weapon = weapon };
        var definitions = new DefinitionSet(
            basis.Definitions.Classes,
            basis.Definitions.Items,
            new DefinitionCatalog<NpcDefinition>([npc]),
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
            )
        );
    }

    private static CoreZone StunZone(WeaponProfile weapon)
    {
        var rules = CoreSystemTestKit.Rules(
            movement: new MovementRules(1024, 1024, 3, 2),
            combat: new CombatRules(10, 0, 0, 1500, 0, 1, 22, 1),
            vitals: new VitalsRules(0, 0, 0)
        );
        var basis = CoreSystemTestKit.NewContent(rules);
        var item = new ItemDefinition
        {
            Id = Blade,
            Name = new LocalizationKey("item.blade.name"),
            Icon = CoreSystemTestKit.Asset,
            Kind = ItemKind.Equipment,
            Stackable = false,
            MaxStack = 1,
            EquipSlot = EquipmentSlot.Weapon,
            Price = 1,
            Weapon = weapon,
        };
        var stun = new StatusDefinition
        {
            Id = Stun,
            Name = new LocalizationKey("status.stun.name"),
            Key = "stun",
            DurationTicks = 100,
            Restrictions = StatusRestriction.CannotAttack,
        };
        var definitions = new DefinitionSet(
            basis.Definitions.Classes,
            new DefinitionCatalog<ItemDefinition>([item]),
            basis.Definitions.Npcs,
            basis.Definitions.Shops,
            basis.Definitions.Tilesets
        )
        {
            Statuses = new DefinitionCatalog<StatusDefinition>([stun]),
        };
        return CoreSystemTestKit.NewZone(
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
