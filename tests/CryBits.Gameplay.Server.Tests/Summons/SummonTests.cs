using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Localization;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Rules;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Ai;
using CryBits.Gameplay.Server.Combat;
using CryBits.Gameplay.Server.Death;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Server.GroundItems;
using CryBits.Gameplay.Server.Maps;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Progression;
using CryBits.Gameplay.Server.Quests;
using CryBits.Gameplay.Server.Spawning;
using CryBits.Gameplay.Server.Spells;
using CryBits.Gameplay.Server.Summons;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Game;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Summons;

/// <summary>Covers summon lifecycle, ownership credit, limits, duration, orders and rules.</summary>
public sealed class SummonTests
{
    private static readonly ContentId<SummonDefinition> SummonId = new(
        Guid.Parse("e2205000-0000-4000-8000-000000000101")
    );

    private static readonly ContentId<NpcDefinition> TemplateId = new(
        Guid.Parse("e2206000-0000-4000-8000-000000000101")
    );

    private static readonly ContentId<NpcDefinition> EnemyId = new(Guid.Parse("e2206000-0000-4000-8000-000000000102"));

    private static readonly ContentId<SpellDefinition> SummonSpellId = new(
        Guid.Parse("e2201000-0000-4000-8000-000000000101")
    );

    private static readonly ContentId<QuestDefinition> KillQuestId = new(
        Guid.Parse("e2207000-0000-4000-8000-000000000101")
    );

    private static readonly ContentId<QuestDefinition> SummonKillQuestId = new(
        Guid.Parse("e2207000-0000-4000-8000-000000000102")
    );

    private static readonly ContentId<ItemDefinition> DropId = new(Guid.Parse("e2203000-0000-4000-8000-000000000101"));

    /// <summary>A cast creates a summon owned by the caster, runs its duration and allows a recast after expiry.</summary>
    [Fact]
    public void Cast_creates_a_summon_that_expires_at_the_exact_tick_and_can_be_called_again()
    {
        var field = new CastField(duration: 5, maxPerOwner: 1, manaCost: 10, cooldown: 30);
        var owner = field.AddCaster(1, new TilePosition(2, 2), mp: 50);

        field.Cast(owner, 100, SummonSpellId);
        Assert.Equal(1, field.SummonCount);
        var summon = field.FirstSummon();
        var state = field.World.Read<SummonState>(summon);
        Assert.Equal(owner, state.Owner);
        Assert.Equal(105, state.ExpiresAtTick);
        Assert.Equal(40, field.Mp(owner));
        Assert.Single(field.Spawned);

        field.Run(104);
        Assert.Equal(1, field.SummonCount);
        Assert.Empty(field.Ended);

        field.Run(105);
        Assert.Equal(0, field.SummonCount);
        var ended = Assert.Single(field.Ended);
        Assert.Equal(SummonEndReason.Expired, ended.Reason);

        field.Cast(owner, 130, SummonSpellId);
        Assert.Equal(1, field.SummonCount);
        Assert.Equal(30, field.Mp(owner));
    }

    /// <summary>A cast at the per-owner limit is refused before paying, starting cooldown or emitting a cast.</summary>
    [Fact]
    public void Cast_at_limit_is_refused_before_paying_and_starts_no_cooldown()
    {
        var field = new CastField(duration: 100, maxPerOwner: 1, manaCost: 10, cooldown: 30);
        var owner = field.AddCaster(1, new TilePosition(2, 2), mp: 50);

        field.Cast(owner, 100, SummonSpellId);
        Assert.Equal(40, field.Mp(owner));
        Assert.Equal(1, field.SummonCount);
        Assert.Equal(130, Assert.Single(field.World.Read<Spellbook>(owner).Known).ReadyAtTick.Value);

        field.Cast(owner, 130, SummonSpellId);
        var rejected = Assert.Single(field.Rejections);
        Assert.Equal(CommandRejectionReason.SummonLimit, rejected.Reason);
        Assert.Empty(field.SpellEvents);
        Assert.Equal(40, field.Mp(owner));
        Assert.Equal(1, field.SummonCount);
        Assert.Equal(130, Assert.Single(field.World.Read<Spellbook>(owner).Known).ReadyAtTick.Value);
    }

    /// <summary>Two owners may each call their own summon at the same tick, while one owner's second cast is refused.</summary>
    [Fact]
    public void Limits_are_per_owner_and_same_tick_casts_are_serialized()
    {
        var field = new CastField(duration: 100, maxPerOwner: 1, manaCost: 10);
        var first = field.AddCaster(1, new TilePosition(2, 2), mp: 50);
        var second = field.AddCaster(2, new TilePosition(3, 2), mp: 50);

        field.Cast(first, 100, SummonSpellId);
        field.Cast(second, 100, SummonSpellId);
        Assert.Equal(2, field.SummonCount);
        Assert.Equal(40, field.Mp(first));
        Assert.Equal(40, field.Mp(second));

        var same = new CastField(duration: 100, maxPerOwner: 1, manaCost: 10);
        var owner = same.AddCaster(3, new TilePosition(2, 2), mp: 50);
        same.Zone.AddCommand(new PlayerCommand<CastSpell>(owner, 1, new CastSpell(SummonSpellId, EntityHandle.None)));
        same.Zone.AddCommand(new PlayerCommand<CastSpell>(owner, 2, new CastSpell(SummonSpellId, EntityHandle.None)));
        same.Run(100);
        Assert.Equal(1, same.SummonCount);
        Assert.Single(same.Rejections);
        Assert.Equal(CommandRejectionReason.SummonLimit, same.Rejections[0].Reason);
        Assert.Equal(40, same.Mp(owner));
    }

    /// <summary>A direct request beyond the limit is ignored by the summon system too.</summary>
    [Fact]
    public void Direct_request_beyond_the_limit_is_ignored()
    {
        var field = new CastField(duration: 100, maxPerOwner: 1);
        var owner = field.AddCaster(1, new TilePosition(2, 2), mp: 50);
        field.Cast(owner, 100, SummonSpellId);
        Assert.Equal(1, field.SummonCount);

        field.Zone.AddCommand(
            new SummonRequest(
                SummonId,
                owner,
                CoreSystemTestKit.Map,
                new TilePosition(2, 3).ToWorldCenter(),
                Direction.Down,
                0
            )
        );
        field.Run(101);
        Assert.Equal(1, field.SummonCount);
    }

    /// <summary>A summon follows its owner when it follows and stays put when it is a turret.</summary>
    [Fact]
    public void Follow_and_stay_orders_use_their_place()
    {
        var follow = new Field(SummonOrder.Follow);
        var followOwner = follow.AddPlayer(1, new TilePosition(1, 1));
        follow.CreateSummon(followOwner, 100, 1, 1);
        follow.Move(followOwner, new TilePosition(5, 1));
        var follower = follow.FirstSummon();
        var start = follow.World.Read<Position>(follower).Tile;
        for (var tick = 101; tick <= 140; tick++)
        {
            follow.RunSimulation(tick);
            follow.RunPost(tick);
        }

        Assert.True(follow.World.Read<Position>(follower).Tile.X > start.X);

        var stay = new Field(SummonOrder.Stay);
        var stayOwner = stay.AddPlayer(1, new TilePosition(1, 1));
        stay.CreateSummon(stayOwner, 100, 1, 1);
        stay.Move(stayOwner, new TilePosition(5, 1));
        var turret = stay.FirstSummon();
        var turretStart = stay.World.Read<Position>(turret).Tile;
        for (var tick = 101; tick <= 140; tick++)
        {
            stay.RunSimulation(tick);
            stay.RunPost(tick);
        }

        Assert.Equal(turretStart, stay.World.Read<Position>(turret).Tile);
    }

    /// <summary>A summon attacks the owner's target and its owner receives the damage and kill credit.</summary>
    [Fact]
    public void Summon_attacks_owner_target_and_owner_receives_damage_kill_and_experience()
    {
        var field = new Field(SummonOrder.Follow);
        var owner = field.AddPlayer(1, new TilePosition(2, 2), strength: 6);
        var enemy = field.AddEnemy(2, new TilePosition(3, 2), hp: 30);
        field.CreateSummon(owner, 100, 2, 2);
        var summon = field.FirstSummon();
        using (var write = field.World.Write<AttackState>(owner))
        {
            write.Value = write.Value with { Target = enemy };
        }

        var hits = new List<DamageDealtEvent>();
        EntityDiedEvent? died = null;
        for (var tick = 101; tick <= 140 && died is null; tick++)
        {
            field.RunSimulation(tick);
            hits.AddRange(field.Zone.Events<DamageDealtEvent>().ToArray());
            field.RunPost(tick);
            died = field
                .Zone.Events<EntityDiedEvent>()
                .ToArray()
                .Where(value => value.Entity == enemy)
                .Select(static value => (EntityDiedEvent?)value)
                .FirstOrDefault();
        }

        Assert.NotNull(died);
        Assert.Equal(owner, died.Value.Killer);
        Assert.Contains(hits, hit => hit.Attacker == summon && hit.Victim == enemy && hit.Credit == owner);
        Assert.True(field.World.Read<ProgressionState>(owner).Experience > 0);
    }

    /// <summary>The owner's attributes, not the template's, decide summon damage.</summary>
    [Fact]
    public void Summon_damage_comes_from_the_owner_attributes()
    {
        static int HitDamage(int strength)
        {
            var field = new Field(SummonOrder.Follow);
            var owner = field.AddPlayer(1, new TilePosition(2, 2), strength: strength);
            var enemy = field.AddEnemy(2, new TilePosition(3, 2), hp: 100);
            field.CreateSummon(owner, 100, 2, 2);
            using (var write = field.World.Write<AttackState>(owner))
            {
                write.Value = write.Value with { Target = enemy };
            }

            for (var tick = 101; tick <= 110; tick++)
            {
                field.RunSimulation(tick);
                foreach (var hit in field.Zone.Events<DamageDealtEvent>())
                {
                    if (hit.Attacker == field.FirstSummon() && hit.Victim == enemy)
                    {
                        return hit.Amount;
                    }
                }

                field.RunPost(tick);
            }

            Assert.Fail("The summon never hit the enemy.");
            return 0;
        }

        Assert.True(HitDamage(8) > HitDamage(0));
    }

    /// <summary>Safe areas stop a summoned creature exactly as they stop its owner, while a fighting map allows it.</summary>
    [Fact]
    public void Summon_follows_safe_area_and_pvp_rules_and_marks_the_owner_as_aggressor()
    {
        var safe = new Field(SummonOrder.Follow, MapFightRule.Safe, fight: true);
        var safeOwner = safe.AddPlayer(1, new TilePosition(2, 2));
        var safeEnemy = safe.AddPlayer(2, new TilePosition(3, 2));
        safe.CreateSummon(safeOwner, 100, 2, 2);
        using (var write = safe.World.Write<AttackState>(safeOwner))
        {
            write.Value = write.Value with { Target = safeEnemy };
        }

        for (var tick = 101; tick <= 120; tick++)
        {
            safe.RunSimulation(tick);
            safe.RunPost(tick);
        }

        Assert.Equal(100, safe.World.Read<VitalPools>(safeEnemy).Hp);

        var pvp = new Field(SummonOrder.Follow, MapFightRule.Game, fight: true);
        var owner = pvp.AddPlayer(1, new TilePosition(2, 2));
        var enemy = pvp.AddPlayer(2, new TilePosition(3, 2));
        pvp.CreateSummon(owner, 100, 2, 2);
        using (var write = pvp.World.Write<AttackState>(owner))
        {
            write.Value = write.Value with { Target = enemy };
        }

        var hit = false;
        for (var tick = 101; tick <= 140 && !hit; tick++)
        {
            pvp.RunSimulation(tick);
            foreach (var damage in pvp.Zone.Events<DamageDealtEvent>())
            {
                if (damage.Victim == enemy && damage.Attacker == pvp.FirstSummon())
                {
                    hit = true;
                    Assert.Equal(owner, damage.Credit);
                }
            }

            pvp.RunPost(tick);
        }

        Assert.True(hit);
        Assert.True(pvp.World.Read<VitalPools>(enemy).Hp < 100);
        Assert.NotEqual(0, pvp.World.Read<AttackState>(owner).AggressionTick);
    }

    /// <summary>A summon disappears when its owner dies, changes map, transfers, disconnects or the zone restarts.</summary>
    [Theory]
    [InlineData("death")]
    [InlineData("map")]
    [InlineData("transfer")]
    [InlineData("disconnect")]
    public void Summon_cleans_up_when_its_owner_goes_away(string cause)
    {
        var field = new Field(SummonOrder.Follow, includeWarpMap: true);
        var owner = field.AddPlayer(1, new TilePosition(2, 2));
        field.CreateSummon(owner, 100, 2, 2);
        Assert.Equal(1, field.SummonCount);

        if (cause == "death")
        {
            using var write = field.World.Write<VitalPools>(owner);
            write.Value = new VitalPools(0, 0, 100, 50);
        }
        else if (cause == "map")
        {
            using var write = field.World.Write<Position>(owner);
            write.Value = write.Value with { Map = CoreSystemTestKit.WarpMap };
        }
        else if (cause == "transfer")
        {
            field.World.Add(
                owner,
                new ZoneTransfer(
                    new ZoneId(Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa")),
                    CoreSystemTestKit.WarpMap,
                    new TilePosition(1, 1),
                    TransferState.Requested
                )
            );
        }
        else
        {
            field.Zone.Spatial.Remove(owner);
            _ = field.World.Destroy(owner);
        }

        field.RunPost(101);
        Assert.Equal(0, field.SummonCount);
        Assert.Contains(field.Zone.Events<SummonEndedEvent>().ToArray(), ended =>
            ended.Reason == SummonEndReason.OwnerGone
        );

        // A fresh zone never has a saved copy of a summon.
        var restarted = new Field(SummonOrder.Follow);
        Assert.Equal(0, restarted.SummonCount);
    }

    /// <summary>A player who defeats a summon gets no reward, loot or quest kill, but takes the guilt.</summary>
    [Fact]
    public void A_defeated_summon_is_removed_without_a_reward_and_marks_its_attacker()
    {
        var field = new Field(SummonOrder.Follow, fight: true);
        var owner = field.AddPlayer(1, new TilePosition(1, 1));
        var attacker = field.AddPlayer(2, new TilePosition(3, 2));
        var questLog = default(QuestLog).With(0, new QuestEntry(SummonKillQuestId, 0, 0, 0, 0, false));
        field.World.Add(attacker, questLog);
        field.CreateSummon(owner, 100, 2, 2);
        var summon = field.FirstSummon();
        using (var write = field.World.Write<VitalPools>(summon))
        {
            write.Value = write.Value with { Hp = 1 };
        }

        field.Zone.AddCommand(new PlayerCommand<Attack>(attacker, 1, new Attack(summon)));
        field.RunSimulation(101);
        field.RunPost(101);
        var ended = Assert.Single(field.Zone.Events<SummonEndedEvent>().ToArray());
        field.RunGlobal(101);

        Assert.Equal(0, field.SummonCount);
        Assert.Equal(SummonEndReason.Defeated, ended.Reason);
        Assert.Equal(0, field.World.Read<ProgressionState>(owner).Experience);
        Assert.Equal(0, field.World.Read<ProgressionState>(attacker).Experience);
        Assert.Equal(0, field.World.Read<QuestLog>(attacker)[0].Kills(0));
        var dropped = false;
        foreach (var _ in field.World.Query<GroundItem>())
        {
            dropped = true;
            break;
        }

        Assert.False(dropped);
        Assert.NotEqual(0, field.World.Read<AttackState>(attacker).AggressionTick);
    }

    /// <summary>A damage formula reads the owner's attributes and level when the attacker is a summon.</summary>
    [Fact]
    public void Summon_damage_formula_uses_owner_stats_and_level()
    {
        var field = new Field(SummonOrder.Follow, damageFormula: "base + strength * 2 + level");
        var owner = field.AddPlayer(1, new TilePosition(2, 2), strength: 5, level: 4);
        var enemy = field.AddEnemy(2, new TilePosition(3, 2), hp: 100);
        field.CreateSummon(owner, 100, 2, 2);
        var summon = field.FirstSummon();
        using (var write = field.World.Write<AttackState>(owner))
        {
            write.Value = write.Value with { Target = enemy };
        }

        field.RunSimulation(101);
        var hit = Assert.Single(field.Zone.Events<DamageDealtEvent>().ToArray(), value =>
            value.Attacker == summon && value.Victim == enemy
        );
        Assert.Equal(owner, hit.Credit);
        Assert.Equal(28, hit.Amount);
    }

    /// <summary>A killed enemy still credits its owner when the owner is dead or already outside the map at death.</summary>
    [Fact]
    public void Killing_blow_credits_a_dead_or_warped_owner_without_duplicate_deaths()
    {
        foreach (var cause in new[] { "dead", "warped" })
        {
            var field = new Field(SummonOrder.Follow, includeWarpMap: true);
            var owner = field.AddPlayer(1, new TilePosition(2, 2), strength: 8);
            var enemy = field.AddEnemy(2, new TilePosition(3, 2), hp: 5);
            field.CreateSummon(owner, 100, 2, 2);
            using (var write = field.World.Write<AttackState>(owner))
            {
                write.Value = write.Value with { Target = enemy };
            }

            field.RunSimulation(101);
            if (cause == "dead")
            {
                using var write = field.World.Write<VitalPools>(owner);
                write.Value = new VitalPools(0, 0, 100, 50);
            }
            else
            {
                using var write = field.World.Write<Position>(owner);
                write.Value = write.Value with { Map = CoreSystemTestKit.WarpMap };
            }

            field.RunPost(101);
            var deaths = field.Zone.Events<EntityDiedEvent>().ToArray().Where(value => value.Entity == enemy).ToArray();
            var death = Assert.Single(deaths);
            Assert.Equal(owner, death.Killer);
            Assert.True(field.World.Read<ProgressionState>(owner).Experience > 0);
            Assert.Equal(0, field.SummonCount);
        }
    }

    /// <summary>A summoned creature and an enemy-faction NPC fight each other by their factions.</summary>
    [Fact]
    public void Summon_and_npc_factions_treat_each_other_as_hostile()
    {
        var field = new Field(SummonOrder.Follow, hostileFactions: true);
        var owner = field.AddPlayer(1, new TilePosition(1, 1));
        var enemy = field.AddEnemy(2, new TilePosition(4, 2), hp: 80);
        field.CreateSummon(owner, 100, 2, 2);
        var summon = field.FirstSummon();

        var summonHp = field.World.Read<VitalPools>(summon).Hp;
        var enemyHp = field.World.Read<VitalPools>(enemy).Hp;
        for (var tick = 101; tick <= 130; tick++)
        {
            field.RunSimulation(tick);
            field.RunPost(tick);
        }

        Assert.True(field.World.Read<VitalPools>(enemy).Hp < enemyHp);
        Assert.True(field.World.Read<VitalPools>(summon).Hp < summonHp);
    }

    /// <summary>Killing with a summon counts the owner's quest objective and drops the enemy's loot.</summary>
    [Fact]
    public void Summon_kill_counts_for_the_owner_quest_and_drops_loot()
    {
        var field = new Field(SummonOrder.Follow);
        var owner = field.AddPlayer(1, new TilePosition(2, 2), strength: 8);
        var questLog = default(QuestLog).With(0, new QuestEntry(KillQuestId, 0, 0, 0, 0, false));
        field.World.Add(owner, questLog);
        var enemy = field.AddEnemy(2, new TilePosition(3, 2), hp: 5);
        field.CreateSummon(owner, 100, 2, 2);
        using (var write = field.World.Write<AttackState>(owner))
        {
            write.Value = write.Value with { Target = enemy };
        }

        var deaths = 0;
        for (var tick = 101; tick <= 120; tick++)
        {
            field.RunSimulation(tick);
            field.RunPost(tick);
            var died = field.Zone.Events<EntityDiedEvent>().ToArray().Count(value => value.Entity == enemy);
            field.RunGlobal(tick);
            if (died > 0)
            {
                deaths += died;
                break;
            }
        }

        Assert.Equal(1, deaths);
        Assert.Equal(1, field.World.Read<QuestLog>(owner)[0].Kills(0));
        var dropped = false;
        foreach (var _ in field.World.Query<GroundItem>())
        {
            dropped = true;
            break;
        }

        Assert.True(dropped);
    }

    /// <summary>Summons are transient; their binding is never saved into a character.</summary>
    [Fact]
    public void Summon_binding_is_not_a_saved_component()
    {
        var number = RpgShared.Model.Components.NumberOf<SummonState>();
        Assert.DoesNotContain(number, RpgShared.Model.SavedComponents);
    }

    /// <summary>The same seed and commands produce the same summon state hash.</summary>
    [Fact]
    public void Summon_state_repeats_for_the_same_seed()
    {
        static ulong Run()
        {
            var field = new Field(SummonOrder.Follow);
            var owner = field.AddPlayer(1, new TilePosition(2, 2));
            var enemy = field.AddEnemy(2, new TilePosition(3, 2), hp: 100);
            field.CreateSummon(owner, 100, 2, 2);
            using (var write = field.World.Write<AttackState>(owner))
            {
                write.Value = write.Value with { Target = enemy };
            }

            for (var tick = 101; tick <= 120; tick++)
            {
                field.RunSimulation(tick);
                field.RunPost(tick);
            }

            return ZoneStateHash.Compute(field.World);
        }

        Assert.Equal(Run(), Run());
    }

    private static ContentSnapshot Content(
        SummonDefinition summon,
        int manaCost = 10,
        int cooldown = 30,
        MapFightRule fightRule = MapFightRule.Game,
        bool fight = false,
        bool includeWarpMap = false,
        bool hostileFactions = false,
        string? damageFormula = null
    )
    {
        var rules = CoreSystemTestKit.NewContent(
            rules: CoreSystemTestKit.Rules(
                movement: new MovementRules(1024, 1024, 3, 2),
                combat: new CombatRules(10, 0, 0, 1000, 0, 1, 2, 1) { DamageFormula = damageFormula },
                vitals: new VitalsRules(0, 0, 0)
            ),
            includeWarpMap: includeWarpMap,
            fightRule: fightRule
        );
        var definitions = rules.Definitions with
        {
            Npcs = new DefinitionCatalog<NpcDefinition>([
                Template(summon.Npc, summon.Order, hostileFactions),
                new NpcDefinition
                {
                    Id = EnemyId,
                    Name = new LocalizationKey("npc.summon_enemy.name"),
                    Sprite = CoreSystemTestKit.Asset,
                    Behavior = hostileFactions ? NpcBehavior.Aggressive : NpcBehavior.Idle,
                    Faction = hostileFactions ? "beasts" : string.Empty,
                    Enemies = hostileFactions ? ["spirits"] : [],
                    Stats = new StatBlock(0, 0, 0, 0, 0),
                    Vitals = new Content.Definitions.Stats.Vitals(100, 0, 100, 0),
                    AggroRangeTiles = hostileFactions ? 6 : 0,
                    MovementSpeed = 0,
                    ExperienceReward = 40,
                    RespawnSeconds = 0,
                    Drops = [new LootEntry(DropId, 1000, 1, 1)],
                },
            ]),
            Items = new DefinitionCatalog<ItemDefinition>([
                new ItemDefinition
                {
                    Id = DropId,
                    Name = new LocalizationKey("item.summon_drop.name"),
                    Icon = CoreSystemTestKit.Asset,
                    Kind = ItemKind.Material,
                    Stackable = true,
                    MaxStack = 10,
                    Price = 1,
                },
            ]),
            Quests = new DefinitionCatalog<QuestDefinition>([
                new QuestDefinition
                {
                    Id = KillQuestId,
                    Name = new LocalizationKey("quest.summon_kill.name"),
                    Description = new LocalizationKey("quest.summon_kill.description"),
                    Objectives = [new QuestObjective(EnemyId, null, 1)],
                },
                new QuestDefinition
                {
                    Id = SummonKillQuestId,
                    Name = new LocalizationKey("quest.summon_kill.name"),
                    Description = new LocalizationKey("quest.summon_kill.description"),
                    Objectives = [new QuestObjective(TemplateId, null, 1)],
                },
            ]),
            Summons = new DefinitionCatalog<SummonDefinition>([summon]),
            Spells = new DefinitionCatalog<SpellDefinition>([
                new SpellDefinition
                {
                    Id = SummonSpellId,
                    Name = new LocalizationKey("spell.summon_test.name"),
                    Key = "summon_test",
                    Target = SpellTarget.Self,
                    RangeTiles = 0,
                    ManaCost = manaCost,
                    CooldownTicks = cooldown,
                    Effects = [new SummonEffect(summon.Id)],
                },
            ]),
        };
        var gameRules = fight
            ? rules.Rules with
            {
                FairPlay = rules.Rules.FairPlay with { PlayersCanFight = true, ProtectionSeconds = 0 },
            }
            : rules.Rules;
        return new ContentSnapshot(
            rules.Revision,
            rules.SchemaVersion,
            definitions,
            rules.Maps,
            rules.Assets,
            gameRules,
            rules.Localization
        );
    }

    private static int CountSummons(World world)
    {
        var count = 0;
        foreach (var _ in world.Query<SummonState>())
        {
            count++;
        }

        return count;
    }

    private static NpcDefinition Template(
        ContentId<NpcDefinition> id,
        SummonOrder order,
        bool hostileFactions = false
    ) =>
        new()
        {
            Id = id,
            Name = new LocalizationKey("npc.summon_template.name"),
            Sprite = CoreSystemTestKit.Asset,
            Behavior = NpcBehavior.Idle,
            Faction = hostileFactions ? "spirits" : string.Empty,
            Enemies = hostileFactions ? ["beasts"] : [],
            Stats = new StatBlock(1, 1, 1, 1, 1),
            Vitals = new Content.Definitions.Stats.Vitals(80, 0, 80, 0),
            AggroRangeTiles = hostileFactions ? 5 : 0,
            MovementSpeed = order == SummonOrder.Stay ? 0 : 128,
            ExperienceReward = 40,
            Drops = [new LootEntry(DropId, 1000, 1, 1)],
            RespawnSeconds = 0,
        };

    private static SummonDefinition Summon(SummonOrder order, int duration, int maxPerOwner) =>
        new()
        {
            Id = SummonId,
            Name = new LocalizationKey("summon.test.name"),
            Description = new LocalizationKey("summon.test.description"),
            Npc = TemplateId,
            DurationTicks = duration,
            MaxPerOwner = maxPerOwner,
            Order = order,
            AttacksOwnerTarget = true,
        };

    private sealed class CastField
    {
        private readonly ContentSnapshot _content;
        private uint _sequence;

        internal CastField(int duration, int maxPerOwner, int manaCost = 0, int cooldown = 0)
        {
            var summon = Summon(SummonOrder.Follow, duration, maxPerOwner);
            _content = Content(summon, manaCost, cooldown);
            Zone = CoreSystemTestKit.NewZone(_content, withSystems: false);
            Parties = new PartyRegistry(PartyRules.Default);
            Spells = new SpellSystem(Parties);
            Effects = new EffectSystem(parties: Parties);
            Summons = new SummonSystem();
        }

        internal CoreZone Zone { get; }

        internal World World => Zone.World;

        internal PartyRegistry Parties { get; }

        internal SpellSystem Spells { get; }

        internal EffectSystem Effects { get; }

        internal SummonSystem Summons { get; }

        internal CommandRejectedEvent[] Rejections { get; private set; } = [];

        internal SpellEvent[] SpellEvents { get; private set; } = [];

        internal SummonSpawnedEvent[] Spawned { get; private set; } = [];

        internal SummonEndedEvent[] Ended { get; private set; } = [];

        internal int SummonCount => CountSummons(World);

        internal EntityHandle FirstSummon()
        {
            foreach (var handle in World.Query<SummonState>())
            {
                return handle;
            }

            return EntityHandle.None;
        }

        internal EntityHandle AddCaster(int key, TilePosition tile, int mp)
        {
            var player = CoreSystemTestKit.AddPlayer(Zone, key, tile, hp: 100, mp: mp);
            var book = Spellbook.Empty;
            Assert.True(book.TryLearn(SummonSpellId, out book));
            World.Add(player, book);
            World.Add(player, Casting.Empty);
            return player;
        }

        internal int Mp(EntityHandle entity) => World.Read<VitalPools>(entity).Mp;

        internal void Cast(EntityHandle caster, long tick, ContentId<SpellDefinition> spell)
        {
            Zone.AddCommand(new PlayerCommand<CastSpell>(caster, ++_sequence, new CastSpell(spell, EntityHandle.None)));
            Run(tick);
        }

        internal void Run(long tick)
        {
            Zone.Boundary.OnPhaseEntering(SystemPhase.Simulation);
            var context = Zone.Context(tick);
            Spells.Execute(context);
            Effects.Execute(context);
            Zone.Boundary.OnPhaseCompleted(SystemPhase.Simulation, in context);
            Rejections = Zone.Boundary.Events.Read<CommandRejectedEvent>().ToArray();
            SpellEvents = Zone.Boundary.Events.Read<SpellEvent>().ToArray();
            Zone.Boundary.OnPhaseEntering(SystemPhase.PostSimulation);
            var post = Zone.Context(tick);
            Summons.Execute(post);
            Zone.Boundary.OnPhaseCompleted(SystemPhase.PostSimulation, in post);
            Spawned = Zone.Boundary.Events.Read<SummonSpawnedEvent>().ToArray();
            Ended = Zone.Boundary.Events.Read<SummonEndedEvent>().ToArray();
            Zone.Boundary.Commands.Clear();
        }
    }

    private sealed class Field
    {
        internal Field(
            SummonOrder order,
            MapFightRule fightRule = MapFightRule.Game,
            bool fight = false,
            bool includeWarpMap = false,
            bool hostileFactions = false,
            string? damageFormula = null
        )
        {
            var summon = Summon(order, duration: 100, maxPerOwner: 1);
            Content = Content(
                summon,
                fightRule: fightRule,
                fight: fight,
                includeWarpMap: includeWarpMap,
                hostileFactions: hostileFactions,
                damageFormula: damageFormula
            );
            Parties = new PartyRegistry(PartyRules.Default);
            Zone = CoreSystemTestKit.NewZone(
                Content,
                withSystems: false,
                additional:
                [
                    new AggroSystem(),
                    new NpcBrainSystem(Parties),
                    new MovementSystem(parties: Parties),
                    new MapAreaSystem(),
                    new ProjectileSystem(Parties),
                    new CombatSystem(Parties),
                    new LevelingSystem(),
                    new DeathSystem(Parties),
                    new NpcRespawnSystem(),
                    new ThreatSystem(),
                    new SummonSystem(),
                    new GroundItemSystem(),
                    new NpcSpawnSystem(),
                    new QuestSystem(Parties),
                ]
            );
        }

        internal ContentSnapshot Content { get; }

        internal CoreZone Zone { get; }

        internal World World => Zone.World;

        internal PartyRegistry Parties { get; }

        internal int SummonCount => CountSummons(World);

        internal EntityHandle FirstSummon()
        {
            foreach (var handle in World.Query<SummonState>())
            {
                return handle;
            }

            return EntityHandle.None;
        }

        internal EntityHandle AddPlayer(int key, TilePosition tile, int strength = 0, int level = 1)
        {
            var player = CoreSystemTestKit.AddPlayer(
                Zone,
                key,
                tile,
                hp: 100,
                mp: 50,
                level: level,
                strength: strength
            );
            World.Add(player, Spellbook.Empty);
            return player;
        }

        internal EntityHandle AddEnemy(int key, TilePosition tile, int hp)
        {
            var world = Zone.World;
            var handle = world.Create(CoreSystemTestKit.Key(key));
            world.Add(handle, new Position(CoreSystemTestKit.Map, tile.ToWorldCenter(), Direction.Down));
            world.Add(handle, new MovementState(0, MovementMode.Walk, 0, Moving: false));
            world.Add(handle, new VitalPools(hp, 0, 100, 0));
            world.Add(handle, new NpcState(EnemyId, EntityHandle.None, -1, 0));
            world.Add(handle, new Aggro(EntityHandle.None, 0, 0));
            world.Add(handle, new AttackState(EntityHandle.None, 0, Content.Rules.Combat.AttackCycleTicks));
            world.Add(handle, PathFollow.Empty);
            world.Add(handle, NpcMind.Empty);
            world.Add(handle, new Spawn(EnemyId, tile, 3600, 0));
            Zone.Spatial.Add(handle, world.Read<Position>(handle), collidable: false);
            return handle;
        }

        internal void CreateSummon(EntityHandle owner, long tick, int x, int y)
        {
            Zone.AddCommand(
                new SummonRequest(
                    SummonId,
                    owner,
                    CoreSystemTestKit.Map,
                    new TilePosition(x, y).ToWorldCenter(),
                    Direction.Down,
                    0
                )
            );
            Zone.RunPhase(SystemPhase.PostSimulation, tick);
        }

        internal void Move(EntityHandle entity, TilePosition tile)
        {
            var previous = World.Read<Position>(entity);
            using (var write = World.Write<Position>(entity))
            {
                write.Value = previous with { World = tile.ToWorldCenter() };
            }

            Zone.Spatial.Move(entity, previous, World.Read<Position>(entity), collidable: false);
        }

        internal void RunSimulation(long tick) => Zone.RunPhase(SystemPhase.Simulation, tick);

        internal void RunPost(long tick) => Zone.RunPhase(SystemPhase.PostSimulation, tick);

        internal void RunGlobal(long tick) => Zone.RunPhase(SystemPhase.GlobalDomain, tick);
    }
}
