using CryBits.Gameplay.Shared.Effects;
using CryBits.Contracts.Common;
using CryBits.Content.Definitions;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Effects;
using CryBits.Simulation.Scheduling;
using CryBits.Gameplay.Server.Tests.Systems.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Gameplay.Server.Requests;

namespace CryBits.Gameplay.Server.Tests.Systems.Effects;

/// <summary>Covers the options every effect shares and the effects that need them.</summary>
public sealed class EffectOptionTests
{
    /// <summary>A vampire potion hurts every nearby creature and heals the user by what it dealt.</summary>
    [Fact]
    public void Drain_over_an_area_damages_enemies_and_heals_the_user()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var user = zone.AddPlayer(1, new TilePosition(5, 5), hp: 40);
        var friend = zone.AddPlayer(2, new TilePosition(5, 6), hp: 50);
        var near = zone.AddNpc(3, new TilePosition(6, 5), InventoryTestKit.PlainNpc, hp: 30);
        var other = zone.AddNpc(4, new TilePosition(4, 4), InventoryTestKit.PlainNpc, hp: 4);
        var far = zone.AddNpc(5, new TilePosition(9, 9), InventoryTestKit.PlainNpc, hp: 30);

        var drain = new DrainEffect(10, 50) { Target = EffectTarget.AreaEnemies, AreaRadiusTiles = 2 };
        zone.AddCommand(new EffectRequest(user, user, drain));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(20, zone.World.Read<VitalPools>(near).Hp);
        Assert.Equal(0, zone.World.Read<VitalPools>(other).Hp);
        Assert.Equal(30, zone.World.Read<VitalPools>(far).Hp);
        Assert.Equal(50, zone.World.Read<VitalPools>(friend).Hp);
        Assert.Equal(47, zone.World.Read<VitalPools>(user).Hp);
        Assert.Equal(2, zone.Events<EffectAppliedEvent>().Length);
    }

    /// <summary>A formula replaces the amount and reads both sides.</summary>
    [Fact]
    public void Amount_formula_reads_the_target()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var user = zone.AddPlayer(1, new TilePosition(1, 1), hp: 90);
        var npc = zone.AddNpc(2, new TilePosition(2, 1), InventoryTestKit.PlainNpc, hp: 30);

        zone.AddCommand(new EffectRequest(user, npc, new DamageEffect(0) { AmountFormula = "target.hp / 3" }));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(20, zone.World.Read<VitalPools>(npc).Hp);
    }

    /// <summary>Chance and conditions are checked for each recipient before the effect runs.</summary>
    [Fact]
    public void Chance_and_conditions_gate_the_effect()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var user = zone.AddPlayer(1, new TilePosition(1, 1), hp: 10);

        zone.AddCommand(new EffectRequest(user, user, new HealEffect(5) { ChancePercent = 0 }));
        zone.AddCommand(new EffectRequest(user, user, new HealEffect(7)
        {
            Conditions = [new LevelCondition(50)],
        }));
        zone.AddCommand(new EffectRequest(user, user, new HealEffect(3) { ChancePercent = 100 }));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(13, zone.World.Read<VitalPools>(user).Hp);
    }

    /// <summary>Restore refills, revive reaches only the dead, and stat points are granted.</summary>
    [Fact]
    public void Restore_revive_and_stat_points()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var user = zone.AddPlayer(1, new TilePosition(1, 1), hp: 10, mp: 1);
        var fallen = zone.AddPlayer(2, new TilePosition(2, 1), hp: 0);
        var points = zone.World.Read<ProgressionState>(user).StatPoints;

        zone.AddCommand(new EffectRequest(user, fallen, new HealEffect(5)));
        zone.AddCommand(new EffectRequest(user, fallen, new ReviveEffect(25)));
        zone.AddCommand(new EffectRequest(user, user, new ReviveEffect(25)));
        zone.AddCommand(new EffectRequest(user, user, new FullRestoreEffect()));
        zone.AddCommand(new EffectRequest(user, user, new GiveStatPointsEffect(3)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(25, zone.World.Read<VitalPools>(fallen).Hp);
        var vitals = zone.World.Read<VitalPools>(user);
        Assert.Equal((vitals.MaxHp, vitals.MaxMp), (vitals.Hp, vitals.Mp));
        Assert.Equal(points + 3, zone.World.Read<ProgressionState>(user).StatPoints);
    }
}
