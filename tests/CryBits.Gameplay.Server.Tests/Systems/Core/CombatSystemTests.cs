using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Contracts.Common;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Contracts.Movement;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Rules;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Scheduling;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Vitals;

namespace CryBits.Gameplay.Server.Tests.Systems.Core;

/// <summary>
/// Fixed-seed scenarios for deterministic combat: damage, critical hits, mitigation, clamping,
/// cooldown, validation, and the boundary between damage and death.
/// </summary>
public sealed class CombatSystemTests
{
    /// <summary>A plain hit applies the integer rule damage after mitigation.</summary>
    [Fact]
    public void Attack_applies_integer_damage()
    {
        var zone = Zone(new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        var vitals = zone.World.Read<VitalPools>(target);
        Assert.Equal(8, vitals.Hp);

        // Base damage 10 plus the class base strength 2 (ADR-045); the NPC's defense scale is neutral.
        var damage = zone.Events<DamageDealtEvent>();
        Assert.Equal(1, damage.Length);
        Assert.Equal(attacker, damage[0].Attacker);
        Assert.Equal(target, damage[0].Victim);
        Assert.Equal(12, damage[0].Amount);
        Assert.False(damage[0].Critical);

        var combat = zone.World.Read<AttackState>(attacker);
        Assert.Equal(target, combat.Target);
        Assert.Equal(5, combat.LastAttackTick);
        Assert.Equal(23, combat.CooldownTicks);
    }

    /// <summary>A game's damage formula replaces the arithmetic and reads both sides.</summary>
    [Fact]
    public void Damage_formula_replaces_the_arithmetic()
    {
        var zone = Zone(new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1) { DamageFormula = "base / 2 + strength * 2" });
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        Assert.Equal(9, zone.Events<DamageDealtEvent>()[0].Amount);
    }

    /// <summary>A damage formula can read character variables, world variables, and party size.</summary>
    [Fact]
    public void Damage_formula_reads_variables_and_party_size()
    {
        var parties = new CryBits.Gameplay.Server.Party.PartyRegistry(CryBits.Gameplay.Server.Party.PartyRules.Default);
        var variables = new CryBits.Gameplay.Server.Variables.VariableStore();
        var rules = CoreSystemTestKit.Rules(
            movement: new MovementRules(1024, 1024, 3, 2),
            combat: new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1)
            {
                DamageFormula = "base + var.bonus + world.event_buff + party.size * 3",
            },
            vitals: new VitalsRules(0, 0, 0));
        var content = CoreSystemTestKit.NewContent(rules);
        var zone = new CoreZone(
            content,
            withSystems: false,
            additional:
            [
                new CryBits.Gameplay.Server.Movement.MovementSystem(),
                new CryBits.Gameplay.Server.Combat.CombatSystem(parties, variables),
            ]);

        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var ally = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(1, 2));
        var target = CoreSystemTestKit.AddNpc(zone, 3, new TilePosition(2, 1));

        var attackerKey = zone.World.Entities.Key(attacker);
        var allyKey = zone.World.Entities.Key(ally);
        Assert.True(parties.TryInvite(new Tick(1), attackerKey, allyKey, out _));
        Assert.True(parties.TryAccept(new Tick(2), attackerKey, allyKey, out _));

        variables.SetNumber(CryBits.Content.Definitions.VariableScope.Character, attackerKey.Value, "bonus", 4);
        variables.SetNumber(CryBits.Content.Definitions.VariableScope.World, Guid.Empty, "event_buff", 7);

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        // base(10) + var.bonus(4) + world.event_buff(7) + party.size(2) * 3 = 27
        Assert.Equal(27, zone.Events<DamageDealtEvent>()[0].Amount);
    }

    /// <summary>Ignoring defence takes the target's endurance out of a swing without a formula.</summary>
    [Fact]
    public void Armour_penetration_applies_to_a_swing()
    {
        var guarded = Swing(new CombatRules(10, 1000, 0, 1500, 0, 1, 22, 1), new TilePosition(1, 1));
        var pierced = Swing(
            new CombatRules(10, 1000, 0, 1500, 0, 1, 22, 1) { ArmorPenetrationPerMille = 1000 },
            new TilePosition(1, 1));

        Assert.Equal(10, guarded.Amount);
        Assert.Equal(12, pierced.Amount);
    }

    /// <summary>A hit from behind the target's facing earns the bonus; a hit from the side does not.</summary>
    [Fact]
    public void Hit_from_behind_earns_the_bonus()
    {
        var rules = new CombatRules(10, 0, 0, 1500, 0, 1, 22, 1) { BackAttackBonusPerMille = 500 };

        Assert.Equal(12, Swing(rules, new TilePosition(1, 1)).Amount);
        Assert.Equal(18, Swing(rules, new TilePosition(2, 0)).Amount);
    }

    /// <summary>A missed swing is reported and takes no hit points; with accuracy off the same swing lands.</summary>
    [Fact]
    public void Missed_swing_is_reported_and_harmless()
    {
        var missed = Swing(
            new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1) { EnableAccuracy = true, BaseHitChancePerMille = 0 },
            new TilePosition(1, 1));
        var landed = Swing(
            new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1) { BaseHitChancePerMille = 0 },
            new TilePosition(1, 1));

        Assert.Equal(HitOutcome.Miss, missed.Outcome);
        Assert.Equal(0, missed.Amount);
        Assert.Equal(HitOutcome.Normal, landed.Outcome);
        Assert.Equal(12, landed.Amount);
    }

    /// <summary>Two players hitting one target with every roll turned on fight the same way every run.</summary>
    [Fact]
    public void Two_players_with_every_roll_give_the_same_fight_again()
    {
        var rules = new CombatRules(10, 500, 500, 1500, 0, 1, 0, 1)
        {
            EnableAccuracy = true,
            BaseHitChancePerMille = 700,
            EnableDodge = true,
            DodgePerAgilityPerMille = 300,
            EnableBlock = true,
            BlockChancePerMille = 300,
            RandomSpreadPerMille = 200,
        };

        (HitOutcome, int)[] Fight()
        {
            var zone = Zone(rules);
            var first = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
            var second = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(3, 1));
            var target = CoreSystemTestKit.AddNpc(zone, 3, new TilePosition(2, 1), hp: 20);
            var seen = new List<(HitOutcome, int)>();
            for (var tick = 1; tick <= 8; tick++)
            {
                zone.World.Write<VitalPools>(target).Value = new VitalPools(20, 0, 20, 0);
                zone.AddCommand(new PlayerCommand<Attack>(first, (uint)tick, new Attack(target)));
                zone.AddCommand(new PlayerCommand<Attack>(second, (uint)tick, new Attack(target)));
                zone.RunPhase(SystemPhase.Simulation, tick * 2);
                foreach (var hit in zone.Events<DamageDealtEvent>().ToArray())
                {
                    seen.Add((hit.Outcome, hit.Amount));
                }

                zone.Boundary.Commands.Clear();
            }

            return [.. seen];
        }

        var once = Fight();

        Assert.NotEmpty(once);
        Assert.Equal(once, Fight());
    }

    private static DamageDealtEvent Swing(CombatRules rules, TilePosition from)
    {
        var zone = Zone(rules);
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, from);
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        return zone.Events<DamageDealtEvent>()[0];
    }

    /// <summary>A certain critical roll applies the critical multiplier exactly.</summary>
    [Fact]
    public void Critical_hit_multiplies_damage()
    {
        var zone = Zone(new CombatRules(10, 1, 1000, 1500, 0, 1, 22, 1));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        Assert.Equal(2, zone.World.Read<VitalPools>(target).Hp);
        var damage = zone.Events<DamageDealtEvent>();
        Assert.Equal(1, damage.Length);
        Assert.Equal(18, damage[0].Amount);
        Assert.True(damage[0].Critical);
    }

    /// <summary>A zero critical chance never produces a critical hit.</summary>
    [Fact]
    public void Zero_critical_chance_is_never_critical()
    {
        var zone = Zone(new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        var damage = zone.Events<DamageDealtEvent>();
        Assert.Equal(1, damage.Length);
        Assert.False(damage[0].Critical);
    }

    /// <summary>Mitigation can never reduce an attack below one point.</summary>
    [Fact]
    public void Damage_never_drops_below_one()
    {
        var zone = Zone(new CombatRules(0, 1000, 0, 1500, 0, 1, 22, 1));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.World.Add(target, new ProgressionState(0, 1, 0, 0, 5, 0, 0, 0));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        Assert.Equal(19, zone.World.Read<VitalPools>(target).Hp);
        Assert.Equal(1, zone.Events<DamageDealtEvent>()[0].Amount);
    }

    /// <summary>Damage clamps the victim at zero hit points instead of going negative.</summary>
    [Fact]
    public void Damage_clamps_at_zero_hit_points()
    {
        var zone = Zone(new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1), hp: 5);

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        Assert.Equal(0, zone.World.Read<VitalPools>(target).Hp);
    }

    /// <summary>A second attack inside the cooldown window is rejected and leaves the cooldown intact.</summary>
    [Fact]
    public void Cooldown_rejects_the_second_attack()
    {
        var zone = Zone(new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);
        var afterFirst = zone.World.Read<AttackState>(attacker);

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 2, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 6);

        Assert.Equal(8, zone.World.Read<VitalPools>(target).Hp);
        var rejected = zone.Events<CommandRejectedEvent>();
        Assert.Equal(1, rejected.Length);
        Assert.Equal(CommandRejectionReason.OnCooldown, rejected[0].Reason);
        Assert.Equal(afterFirst, zone.World.Read<AttackState>(attacker));
    }

    /// <summary>A dead target is rejected without a damage fact.</summary>
    [Fact]
    public void Dead_target_is_rejected()
    {
        var zone = Zone(new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1), hp: 0);

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        var rejected = zone.Events<CommandRejectedEvent>();
        Assert.Equal(1, rejected.Length);
        Assert.Equal(CommandRejectionReason.InvalidState, rejected[0].Reason);
        Assert.Equal(0, zone.Events<DamageDealtEvent>().Length);
    }

    /// <summary>A target outside the rule range is rejected.</summary>
    [Fact]
    public void Out_of_range_target_is_rejected()
    {
        var zone = Zone(new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(5, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        var rejected = zone.Events<CommandRejectedEvent>();
        Assert.Equal(1, rejected.Length);
        Assert.Equal(CommandRejectionReason.OutOfRangeTarget, rejected[0].Reason);
        Assert.Equal(20, zone.World.Read<VitalPools>(target).Hp);
    }

    /// <summary>An actor cannot attack itself.</summary>
    [Fact]
    public void Self_target_is_rejected()
    {
        var zone = Zone(new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(attacker)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        var rejected = zone.Events<CommandRejectedEvent>();
        Assert.Equal(1, rejected.Length);
        Assert.Equal(CommandRejectionReason.InvalidState, rejected[0].Reason);
        Assert.Equal(100, zone.World.Read<VitalPools>(attacker).Hp);
    }

    /// <summary>Lethal damage only reduces hit points; no death fact is emitted in Simulation.</summary>
    [Fact]
    public void Lethal_damage_does_not_resolve_death()
    {
        var zone = Zone(new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1), hp: 5);

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        Assert.Equal(0, zone.World.Read<VitalPools>(target).Hp);
        Assert.True(zone.World.Entities.IsAlive(target));
        Assert.Equal(0, zone.Events<EntityDiedEvent>().Length);
    }

    /// <summary>A rejected attack does not consume or reset the attacker's cooldown state.</summary>
    [Fact]
    public void Rejected_attack_does_not_reset_cooldown()
    {
        var zone = Zone(new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(5, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        var combat = zone.World.Read<AttackState>(attacker);
        Assert.Equal(0, combat.LastAttackTick);
        Assert.Equal(23, combat.CooldownTicks);
        Assert.False(combat.HasTarget);

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 2, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 30);

        Assert.Equal(combat, zone.World.Read<AttackState>(attacker));
    }

    /// <summary>A dead actor cannot attack.</summary>
    [Fact]
    public void Dead_actor_is_rejected()
    {
        var zone = Zone(new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1), hp: 0);
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        var rejected = zone.Events<CommandRejectedEvent>();
        Assert.Equal(1, rejected.Length);
        Assert.Equal(CommandRejectionReason.InvalidState, rejected[0].Reason);
        Assert.Equal(20, zone.World.Read<VitalPools>(target).Hp);
    }

    /// <summary>Two attackers in one tick consume consecutive AttackState-stream draws.</summary>
    [Fact]
    public void Multiple_attackers_share_one_tick_generator()
    {
        var zone = Zone(new CombatRules(10, 1, 500, 1500, 0, 1, 22, 1));
        var first = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var second = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(1, 2));
        var target = CoreSystemTestKit.AddNpc(zone, 3, new TilePosition(2, 1));

        var expected = zone.Random.For(new Tick(5), RandomStream.Combat);
        var firstCritical = expected.NextBool(500, 1000);
        var secondCritical = expected.NextBool(500, 1000);

        zone.AddCommand(new PlayerCommand<Attack>(first, 1, new Attack(target)));
        zone.AddCommand(new PlayerCommand<Attack>(second, 2, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        var damage = zone.Events<DamageDealtEvent>();
        Assert.Equal(2, damage.Length);
        Assert.Equal(firstCritical, damage[0].Critical);
        Assert.Equal(secondCritical, damage[1].Critical);
        Assert.NotEqual(firstCritical, secondCritical);
    }

    /// <summary>An NPC's authored endurance mitigates damage through its definition.</summary>
    [Fact]
    public void Npc_definition_endurance_mitigates_damage()
    {
        var zone = Zone(new CombatRules(10, 1000, 0, 1500, 0, 1, 22, 1));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        // Base damage 10 + class base strength 2 - NPC endurance 2 = 10.
        Assert.Equal(10, zone.World.Read<VitalPools>(target).Hp);
        Assert.Equal(10, zone.Events<DamageDealtEvent>()[0].Amount);
    }

    /// <summary>An NPC attacker's authored strength adds to its raw damage.</summary>
    [Fact]
    public void Npc_definition_strength_adds_damage()
    {
        var zone = Zone(new CombatRules(10, 0, 0, 1500, 0, 1, 22, 1));
        var attacker = CoreSystemTestKit.AddNpc(zone, 1, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        Assert.Equal(11, zone.Events<DamageDealtEvent>()[0].Amount);
    }

    /// <summary>Builds a zone with combat rules and regeneration disabled.</summary>
    /// <summary>A swing with no aimed target hits what stands in front, not what stands behind.</summary>
    [Fact]
    public void Swing_hits_only_the_arc_in_front()
    {
        var zone = Zone(new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2));
        var ahead = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 3));
        var behind = CoreSystemTestKit.AddNpc(zone, 3, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(EntityHandle.None)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        Assert.True(zone.World.Read<VitalPools>(ahead).Hp < 20);
        Assert.Equal(20, zone.World.Read<VitalPools>(behind).Hp);
    }

    /// <summary>A sword swing hits two enemies in front and none behind or to the side behind.</summary>
    [Fact]
    public void Sword_swing_hits_two_in_front_and_none_behind()
    {
        var zone = Zone(new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2));
        var front = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 3));
        var frontSide = CoreSystemTestKit.AddNpc(zone, 3, new TilePosition(3, 3));
        var behind = CoreSystemTestKit.AddNpc(zone, 4, new TilePosition(2, 1));
        var behindSide = CoreSystemTestKit.AddNpc(zone, 5, new TilePosition(3, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(EntityHandle.None)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        Assert.True(zone.World.Read<VitalPools>(front).Hp < 20);
        Assert.True(zone.World.Read<VitalPools>(frontSide).Hp < 20);
        Assert.Equal(20, zone.World.Read<VitalPools>(behind).Hp);
        Assert.Equal(20, zone.World.Read<VitalPools>(behindSide).Hp);

        var damage = zone.Events<DamageDealtEvent>().ToArray();
        Assert.Equal(2, damage.Length);
        Assert.Contains(damage, hit => hit.Victim == front);
        Assert.Contains(damage, hit => hit.Victim == frontSide);
    }

    /// <summary>A wall between attacker and target stops both an aimed hit and a swing.</summary>
    [Fact]
    public void A_wall_blocks_the_attack()
    {
        var zone = CoreSystemTestKit.NewZone(CoreSystemTestKit.NewContent(
            CoreSystemTestKit.Rules(combat: new CombatRules(10, 1, 0, 1500, 0, 1, 22, 2)),
            blocked: tile => tile == new TilePosition(2, 3)));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 4));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.AddCommand(new PlayerCommand<Attack>(attacker, 2, new Attack(EntityHandle.None)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        Assert.Equal(20, zone.World.Read<VitalPools>(target).Hp);
        var rejection = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(CommandRejectionReason.NotVisible, rejection.Reason);
    }

    /// <summary>A target on another map cannot be hit, even at the same coordinates.</summary>
    [Fact]
    public void A_target_on_another_map_is_rejected()
    {
        var zone = Zone(new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));
        using (var write = zone.World.Write<Position>(target))
        {
            write.Value = write.Value with { Map = CoreSystemTestKit.WarpMap };
        }

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        Assert.Equal(20, zone.World.Read<VitalPools>(target).Hp);
        var rejection = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(CommandRejectionReason.NotVisible, rejection.Reason);
    }

    /// <summary>A fire weapon doubles its damage on an NPC weak to fire, and immunity stops it.</summary>
    [Fact]
    public void Damage_types_apply_resistance_and_weakness()
    {
        var baseContent = CoreSystemTestKit.NewContent();
        var fire = new ContentId<DamageTypeDefinition>(Guid.Parse("90000000-0000-4000-8000-000000000011"));
        var weapon = new ContentId<ItemDefinition>(Guid.Parse("90000000-0000-4000-8000-000000000012"));
        var item = new ItemDefinition
        {
            Id = weapon,
            Name = new CryBits.Content.Localization.LocalizationKey("item.fire.name"),
            Icon = CoreSystemTestKit.Asset,
            Kind = ItemKind.Equipment,
            Stackable = false,
            MaxStack = 1,
            EquipSlot = EquipmentSlot.Weapon,
            Price = 1,
            DamageType = fire,
        };
        var npc = baseContent.Definitions.Npcs.Items[0] with
        {
            Resistances = [new DamageResistance(fire, -1000)],
        };
        var definitions = new DefinitionSet(
            baseContent.Definitions.Classes,
            new DefinitionCatalog<ItemDefinition>([item]),
            new DefinitionCatalog<NpcDefinition>([npc]),
            baseContent.Definitions.Shops,
            baseContent.Definitions.Tilesets)
            with
            {
                DamageTypes = new DefinitionCatalog<DamageTypeDefinition>(
                [
                    new DamageTypeDefinition
                    {
                        Id = fire,
                        Key = "fire",
                        Name = new CryBits.Content.Localization.LocalizationKey("damage.fire.name"),
                    },
                ]),
            };
        var content = new CryBits.Content.Catalogs.ContentSnapshot(
            baseContent.Revision,
            baseContent.SchemaVersion,
            definitions,
            baseContent.Maps,
            baseContent.Assets,
            baseContent.Rules,
            baseContent.Localization);
        var rules = CoreSystemTestKit.Rules(
            movement: new MovementRules(1024, 1024, 3, 2),
            combat: new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1),
            vitals: new VitalsRules(0, 0, 0));
        content = new CryBits.Content.Catalogs.ContentSnapshot(
            content.Revision,
            content.SchemaVersion,
            content.Definitions,
            content.Maps,
            content.Assets,
            rules,
            content.Localization);
        var zone = CoreSystemTestKit.NewZone(content);
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        zone.World.Add(attacker, EquipmentState.Empty.With(EquipmentSlot.Weapon, new ItemStack(weapon, 1)));
        var target = CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(2, 1));

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(target)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        Assert.Equal(0, zone.World.Read<VitalPools>(target).Hp);
        Assert.Equal(24, zone.Events<DamageDealtEvent>()[0].Amount);
        DamageMath.Apply(10, DamageMath.ImmunePerMille, out var immune, out _);
        Assert.Equal(0, immune);
        DamageMath.Apply(10, -2000, out var absorbedDamage, out var absorbedHeal);
        Assert.Equal(0, absorbedDamage);
        Assert.Equal(10, absorbedHeal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_swing_with_nobody_to_hit_is_shown_and_waits_like_any_other(bool bystanderIsUnattackable)
    {
        var rules = CoreSystemTestKit.Rules(
            movement: new MovementRules(1024, 1024, 3, 2),
            combat: new CombatRules(10, 1, 0, 1500, 0, 1, 22, 1),
            vitals: new VitalsRules(0, 0, 0));
        var zone = CoreSystemTestKit.NewZone(
            CoreSystemTestKit.NewContent(rules, unattackableNpc: bystanderIsUnattackable));
        var attacker = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        if (bystanderIsUnattackable)
        {
            // Right beside the attacker, on every side a swing could reach.
            CoreSystemTestKit.AddNpc(zone, 2, new TilePosition(1, 2));
        }

        zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(EntityHandle.None)));
        zone.RunPhase(SystemPhase.Simulation, 5);

        Assert.Equal(attacker, zone.Events<SwungEvent>().ToArray().Single().Attacker);
        Assert.Equal(0, zone.Events<DamageDealtEvent>().Length);
        var combat = zone.World.Read<AttackState>(attacker);
        Assert.Equal(5, combat.LastSwingTick);
        Assert.Equal(0, combat.LastAttackTick);
        Assert.Equal(0, combat.FightUntilTick);

        zone.Boundary.Commands.Clear();
        zone.AddCommand(new PlayerCommand<Attack>(attacker, 2, new Attack(EntityHandle.None)));
        zone.RunPhase(SystemPhase.Simulation, 6);

        Assert.Equal(5, zone.World.Read<AttackState>(attacker).LastSwingTick);
    }

    private static CoreZone Zone(CombatRules combat)
    {
        var rules = CoreSystemTestKit.Rules(
            movement: new MovementRules(1024, 1024, 3, 2),
            combat: combat,
            vitals: new VitalsRules(0, 0, 0));
        return CoreSystemTestKit.NewZone(CoreSystemTestKit.NewContent(rules));
    }
}
