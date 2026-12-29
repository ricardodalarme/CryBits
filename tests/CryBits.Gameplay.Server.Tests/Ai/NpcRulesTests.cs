using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Ai;
using CryBits.Gameplay.Server.Combat;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Server.Spawning;
using CryBits.Gameplay.Server.Spells;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Tests.Ai;

/// <summary>Behaviour rules, retaliation, giving up and rare versions.</summary>
public sealed class NpcRulesTests
{
    private static readonly SpellDefinition Mend = new()
    {
        Id = new ContentId<SpellDefinition>(Guid.Parse("22222222-2222-4222-8222-000000000077")),
        Name = new LocalizationKey("spell.mend"),
        Key = "mend",
        RangeTiles = 6,
        Target = SpellTarget.Ally,
        Effects = [new HealEffect(10)],
    };

    private static readonly ContentId<NpcDefinition> Rare = new(Guid.Parse("33333333-4444-4555-8666-777777777799"));

    private static readonly SpellDefinition Bolt = new()
    {
        Id = new ContentId<SpellDefinition>(Guid.Parse("22222222-2222-4222-8222-000000000078")),
        Name = new LocalizationKey("spell.bolt"),
        Key = "bolt",
        RangeTiles = 6,
        Target = SpellTarget.Enemy,
        Effects = [new HealEffect(1)],
    };

    private static readonly SpellDefinition Slam = new()
    {
        Id = new ContentId<SpellDefinition>(Guid.Parse("22222222-2222-4222-8222-00000000007a")),
        Name = new LocalizationKey("spell.slam"),
        Key = "slam",
        RadiusTiles = 2,
        Target = SpellTarget.Enemy,
        CastTicks = 10,
        Effects = [new DamageEffect(5)],
    };

    private static readonly StatusDefinition Mute = new()
    {
        Id = new ContentId<StatusDefinition>(Guid.Parse("22222222-2222-4222-8222-000000000079")),
        Name = new LocalizationKey("status.mute"),
        Key = "mute",
        Restrictions = StatusRestriction.CannotCast,
    };

    private static AiZone NewZone(Func<NpcDefinition, NpcDefinition> idle, params NpcPlacement[] placements) =>
        NewZone(idle, blocked: null, placements);

    private static AiZone NewZone(
        Func<NpcDefinition, NpcDefinition> idle,
        Func<TilePosition, bool>? blocked,
        params NpcPlacement[] placements
    )
    {
        var content = AiTestKit.NewContent(
            blocked,
            bounds: new TileRect(0, 0, 16, 16),
            placements: placements.Length == 0 ? null : [.. placements]
        );
        var original = content.Definitions.Npcs.Get(AiTestKit.IdleNpc);
        content = content.WithDefinitions(
            new DefinitionSet(
                content.Definitions.Classes,
                content.Definitions.Items,
                new DefinitionCatalog<NpcDefinition>([
                    idle(original),
                    original with
                    {
                        Id = Rare,
                        Faction = "beasts",
                        Vitals = new Content.Definitions.Stats.Vitals(90, 0, 90, 0),
                    },
                ]),
                content.Definitions.Shops,
                content.Definitions.Tilesets
            )
            {
                Spells = new DefinitionCatalog<SpellDefinition>([Mend, Bolt, Slam]),
                Statuses = new DefinitionCatalog<StatusDefinition>([Mute]),
            }
        );
        return new AiZone(content);
    }

    private static void Run(AiZone zone, int ticks, long start = 1)
    {
        for (var tick = start; tick < start + ticks; tick++)
        {
            zone.RunGameplay(tick);
        }
    }

    private static void Hurt(AiZone zone, EntityHandle attacker, EntityHandle victim)
    {
        zone.Boundary.Events.Emit(new DamageDealtEvent(attacker, victim, 1, false, new Tick(1)));
        zone.Boundary.Events.EndPhase();
        var context = zone.Context(1);
        new ThreatSystem().Execute(context);
        zone.Boundary.Events.EndPhase();
    }

    private static TilePosition Tile(AiZone zone, EntityHandle entity) => zone.World.Read<Position>(entity).Tile;

    private static long Apart(AiZone zone, EntityHandle left, EntityHandle right) =>
        Math.Max(
            Math.Abs(Tile(zone, left).X - Tile(zone, right).X),
            Math.Abs(Tile(zone, left).Y - Tile(zone, right).Y)
        );

    private static EntityHandle Npc(AiZone zone, int key, int x, int y, int hp = 20)
    {
        var npc = AiTestKit.AddNpc(zone, key, new TilePosition(x, y), AiTestKit.IdleNpc, hp);
        zone.World.Add(npc, NpcMind.Empty);
        return npc;
    }

    [Fact]
    public void Someone_who_does_nothing_is_ignored_and_someone_who_hurts_is_attacked_from_afar()
    {
        var zone = NewZone(npc => npc with { Rules = BehaviorRules.Preset(BehaviorPreset.Brawler) });
        var guard = Npc(zone, 1, 2, 2);
        var player = AiTestKit.AddPlayer(zone, 2, new TilePosition(9, 2));

        Run(zone, 5);
        Assert.False(zone.World.Read<NpcState>(guard).HasTarget);

        Hurt(zone, player, guard);
        Run(zone, 150, start: 6);

        Assert.Equal(player, zone.World.Read<NpcState>(guard).Target);
        Assert.InRange(Apart(zone, guard, player), 0, 1);
    }

    [Fact]
    public void An_npc_in_a_fight_lets_go_of_a_player_who_hides_its_kind()
    {
        var zone = NewZone(npc => npc with { Rules = BehaviorRules.Preset(BehaviorPreset.Brawler) });
        var guard = Npc(zone, 1, 2, 2);
        var player = AiTestKit.AddPlayer(zone, 2, new TilePosition(6, 2));
        Hurt(zone, player, guard);
        Run(zone, 5);
        Assert.Equal(player, zone.World.Read<Aggro>(guard).Target);

        var hidden = default(HiddenNpcs);
        hidden.TryHide(zone.World.Read<NpcState>(guard).Definition);
        zone.World.Add(player, hidden);
        Run(zone, 5, start: 6);

        Assert.False(zone.World.Read<NpcState>(guard).HasTarget);
        Assert.False(zone.World.Has<Aggro>(guard) && zone.World.Read<Aggro>(guard).HasTarget);
    }

    [Fact]
    public void A_coward_runs_and_an_archer_keeps_its_distance()
    {
        var coward = NewZone(npc => npc with { Rules = BehaviorRules.Preset(BehaviorPreset.Coward) });
        var hurt = Npc(coward, 1, 6, 6, hp: 5);
        var chaser = AiTestKit.AddPlayer(coward, 2, new TilePosition(5, 6));
        Hurt(coward, chaser, hurt);
        Run(coward, 60);
        Assert.InRange(Apart(coward, hurt, chaser), 3, 16);
        Assert.False(coward.World.Read<NpcState>(hurt).HasTarget);

        var archery = NewZone(npc => npc with { Rules = BehaviorRules.Preset(BehaviorPreset.Archer) });
        var archer = Npc(archery, 1, 6, 6);
        var foe = AiTestKit.AddPlayer(archery, 2, new TilePosition(5, 6));
        Hurt(archery, foe, archer);
        Run(archery, 90);
        Assert.InRange(Apart(archery, archer, foe), 4, 5);
        Assert.True(archery.World.Read<NpcState>(archer).HasTarget);
    }

    [Fact]
    public void A_healer_mends_a_hurt_companion_and_then_waits()
    {
        var zone = NewZone(npc =>
            npc with
            {
                Rules =
                [
                    new BehaviorRule
                    {
                        When = BehaviorWhen.AllyHurt,
                        Value = 70,
                        Do = BehaviorDo.HealAlly,
                        Spell = Mend.Id,
                        CooldownSeconds = 60,
                    },
                ],
            }
        );
        var healer = Npc(zone, 1, 2, 2);
        var friend = Npc(zone, 2, 4, 2, hp: 2);
        _ = Spellbook.Empty.TryLearn(Mend.Id, out var book);
        zone.World.Add(healer, book);
        zone.World.Add(healer, Casting.Empty);
        var spells = new SpellSystem();
        var effects = new EffectSystem();

        for (var tick = 1; tick <= 100; tick++)
        {
            zone.RunGameplay(tick);
            var context = zone.Context(tick);
            spells.Execute(context);
            effects.Execute(context);
            zone.Boundary.Commands.Clear();
        }

        Assert.Equal(12, zone.World.Read<VitalPools>(friend).Hp);
    }

    [Fact]
    public void A_pack_hunter_calls_its_kind()
    {
        var zone = NewZone(npc => npc with { Rules = BehaviorRules.Preset(BehaviorPreset.PackHunter) });
        var first = Npc(zone, 1, 2, 2);
        var second = Npc(zone, 2, 8, 2);
        var player = AiTestKit.AddPlayer(zone, 3, new TilePosition(2, 3));

        Hurt(zone, player, first);
        Run(zone, 3);

        Assert.Equal(player, zone.World.Read<NpcState>(second).Target);
    }

    [Fact]
    public void Led_too_far_it_walks_back_healed_and_cannot_be_harmed()
    {
        var zone = NewZone(npc => npc with { LeashTiles = 3, Rules = BehaviorRules.Preset(BehaviorPreset.Guard) });
        var guard = Npc(zone, 1, 2, 2, hp: 10);
        var player = AiTestKit.AddPlayer(zone, 2, new TilePosition(12, 2));
        Hurt(zone, player, guard);

        var tick = 1;
        while (!zone.World.Read<NpcMind>(guard).Returning && tick < 200)
        {
            zone.RunGameplay(tick++);
        }

        Assert.True(zone.World.Read<NpcMind>(guard).Returning);
        Assert.Equal(20, zone.World.Read<VitalPools>(guard).Hp);
        Assert.False(
            FightRules.MayHurt(zone.Content, zone.World, zone.Context(tick).Tick, player, guard, null, out var reason)
        );
        Assert.Equal(CommandRejectionReason.TargetProtected, reason);

        Run(zone, 90, start: tick);
        Assert.False(zone.World.Read<NpcMind>(guard).Returning);
        Assert.Equal(new TilePosition(2, 2), Tile(zone, guard));
    }

    [Fact]
    public void A_rare_version_appears_in_place_of_its_kind()
    {
        var zone = NewZone(
            npc => npc with { RareVersion = Rare, RareChancePerMille = 1000 },
            new NpcPlacement(AiTestKit.IdleNpc, new TilePosition(3, 3))
        );
        var spawn = new NpcSpawnSystem();
        var context = zone.Context(1);

        spawn.Execute(context);
        spawn.Execute(context);

        var npc = Assert.Single(Spawned(zone.World));
        Assert.Equal(Rare, zone.World.Read<NpcState>(npc).Definition);
        Assert.Equal(AiTestKit.IdleNpc, zone.World.Read<Spawn>(npc).Definition);
        Assert.Equal(90, zone.World.Read<VitalPools>(npc).Hp);
    }

    [Fact]
    public void An_archer_shoots_its_foe()
    {
        var zone = NewZone(npc =>
            npc with
            {
                Rules = BehaviorRules.Preset(BehaviorPreset.Archer),
                Weapon = new WeaponProfile
                {
                    Shape = WeaponShape.Projectile,
                    RangeTiles = 5,
                    ProjectileSpeed = 192,
                    RecoveryTicks = 29,
                },
            }
        );
        var archer = Npc(zone, 1, 2, 2);
        zone.World.Add(archer, Casting.Empty);
        var player = AiTestKit.AddPlayer(zone, 2, new TilePosition(6, 2));
        var projectiles = new ProjectileSystem();
        var combat = new CombatSystem();
        var spells = new SpellSystem();
        Hurt(zone, player, archer);

        for (var tick = 1; tick <= 120; tick++)
        {
            zone.RunGameplay(tick);
            projectiles.Execute(zone.Context(tick));
            combat.Execute(zone.Context(tick));
            spells.Execute(zone.Context(tick));
            zone.Boundary.Commands.Clear();
        }

        Assert.True(zone.World.Read<VitalPools>(player).Hp < 100);
    }

    [Fact]
    public void A_rule_that_casts_says_its_warning_as_the_cast_starts()
    {
        var zone = NewZone(npc =>
            npc with
            {
                Rules =
                [
                    new BehaviorRule
                    {
                        When = BehaviorWhen.Fighting,
                        Do = BehaviorDo.CastSpell,
                        Spell = Bolt.Id,
                        Text = new LocalizationKey("boss.beware"),
                    },
                ],
            }
        );
        var caster = Npc(zone, 1, 2, 2);
        _ = Spellbook.Empty.TryLearn(Bolt.Id, out var book);
        zone.World.Add(caster, book);
        zone.World.Add(caster, Casting.Empty);
        var player = AiTestKit.AddPlayer(zone, 2, new TilePosition(4, 2));
        Hurt(zone, player, caster);

        zone.RunGameplay(1);
        new SpellSystem().Execute(zone.Context(1));
        zone.Boundary.Events.EndPhase();

        var said = zone.Boundary.Events.Read<ChatMessageEvent>();
        Assert.Equal(1, said.Length);
        Assert.Equal(caster, said[0].Sender);
        Assert.Equal("boss.beware", said[0].Message.ToString());
    }

    /// <summary>A slow spell with no range lands around the boss, so walking away from it works.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void A_warned_slam_misses_whoever_walks_away(bool walksAway, bool hit)
    {
        var zone = NewZone(npc =>
            npc with
            {
                MovementSpeed = 0,
                Rules =
                [
                    new BehaviorRule
                    {
                        When = BehaviorWhen.Fighting,
                        Do = BehaviorDo.CastSpell,
                        Spell = Slam.Id,
                    },
                ],
            }
        );
        var caster = Npc(zone, 1, 2, 2);
        _ = Spellbook.Empty.TryLearn(Slam.Id, out var book);
        zone.World.Add(caster, book);
        zone.World.Add(caster, Casting.Empty);
        var player = AiTestKit.AddPlayer(zone, 2, new TilePosition(3, 2));
        Hurt(zone, player, caster);
        var full = zone.World.Read<VitalPools>(player).Hp;
        var spells = new SpellSystem();
        var effects = new EffectSystem();

        for (var tick = 1L; tick <= 15; tick++)
        {
            zone.RunGameplay(tick);
            spells.Execute(zone.Context(tick));
            zone.Boundary.Events.EndPhase();
            effects.Execute(zone.Context(tick));
            zone.Boundary.Events.EndPhase();

            if (tick == 2 && walksAway)
            {
                using var write = zone.World.Write<Position>(player);
                write.Value = write.Value with { World = WorldPosition.FromTile(new TilePosition(8, 2)) };
            }
        }

        Assert.Equal(hit, zone.World.Read<VitalPools>(player).Hp < full);
    }

    [Theory]
    [InlineData(BehaviorDo.HealAlly, false)]
    [InlineData(BehaviorDo.HealAlly, true)]
    [InlineData(BehaviorDo.CastSpell, false)]
    [InlineData(BehaviorDo.CastSpell, true)]
    public void A_spell_that_cannot_reach_never_freezes_the_npc(BehaviorDo action, bool wall)
    {
        var heals = action == BehaviorDo.HealAlly;
        var spell = heals ? Mend : Bolt;
        // A wall with a gap at the bottom, or a corner that is inside the square but outside the circle.
        var zone = NewZone(
            npc =>
                npc with
                {
                    Rules =
                    [
                        new BehaviorRule
                        {
                            When = heals ? BehaviorWhen.AllyHurt : BehaviorWhen.Fighting,
                            Value = 70,
                            Do = action,
                            Spell = spell.Id,
                        },
                        new BehaviorRule { When = BehaviorWhen.Fighting, Do = BehaviorDo.Attack },
                    ],
                },
            blocked: wall ? tile => tile.X == 5 && tile.Y < 12 : null
        );
        var caster = Npc(zone, 1, 2, 2);
        _ = Spellbook.Empty.TryLearn(spell.Id, out var book);
        zone.World.Add(caster, book);
        zone.World.Add(caster, Casting.Empty);
        var far = wall ? new TilePosition(7, 2) : new TilePosition(8, 8);
        var player = AiTestKit.AddPlayer(zone, 2, heals ? new TilePosition(2, 9) : far);
        if (heals)
        {
            _ = Npc(zone, 3, far.X, far.Y, hp: 2);
        }

        Hurt(zone, player, caster);
        Run(zone, 30);

        Assert.NotEqual(new TilePosition(2, 2), Tile(zone, caster));
        Assert.Equal(player, zone.World.Read<NpcState>(caster).Target);
    }

    [Fact]
    public void A_silenced_caster_goes_on_to_its_next_rule()
    {
        var zone = NewZone(npc =>
            npc with
            {
                Rules =
                [
                    new BehaviorRule
                    {
                        When = BehaviorWhen.Fighting,
                        Do = BehaviorDo.CastSpell,
                        Spell = Bolt.Id,
                    },
                    new BehaviorRule { When = BehaviorWhen.Fighting, Do = BehaviorDo.Attack },
                ],
            }
        );
        // Silence it before it first thinks, then check it walks to its foe.
        var caster = Npc(zone, 1, 2, 2);
        _ = Spellbook.Empty.TryLearn(Bolt.Id, out var book);
        zone.World.Add(caster, book);
        zone.World.Add(caster, Casting.Empty);
        zone.World.Add(caster, ActiveStatuses.Empty.WithSlot(0, new StatusInstance(Mute.Id, default, 0, 0, 0, 1)));
        var player = AiTestKit.AddPlayer(zone, 2, new TilePosition(7, 2));

        Hurt(zone, player, caster);
        Run(zone, 60);

        Assert.InRange(Apart(zone, caster, player), 0, 1);
    }

    [Fact]
    public void A_walk_home_that_cannot_end_does_not_leave_it_untouchable()
    {
        var zone = NewZone(
            npc => npc with { Rules = BehaviorRules.Preset(BehaviorPreset.Brawler), LeashTiles = 3 },
            blocked: static tile => tile.X == 5
        );
        var guard = Npc(zone, 1, 8, 2);
        using (var home = zone.World.Write<Spawn>(guard))
        {
            home.Value = home.Value with { SpawnTile = new TilePosition(2, 2), SpawnMap = AiTestKit.Map };
        }

        var player = AiTestKit.AddPlayer(zone, 2, new TilePosition(9, 2));

        Hurt(zone, player, guard);
        Run(zone, 5);
        Assert.True(zone.World.Read<NpcMind>(guard).Returning);

        Run(zone, 900, start: 6);
        Assert.False(zone.World.Read<NpcMind>(guard).Returning);
    }

    [Fact]
    public void A_guard_hunts_the_enemy_faction_and_leaves_players_alone()
    {
        var zone = NewZone(npc =>
            npc with
            {
                Rules = BehaviorRules.Preset(BehaviorPreset.Brawler),
                Faction = "town",
                Enemies = ["beasts"],
            }
        );
        var guard = Npc(zone, 1, 2, 2);
        var wolf = AiTestKit.AddNpc(zone, 2, new TilePosition(5, 2), Rare, 90);
        zone.World.Add(wolf, NpcMind.Empty);
        _ = AiTestKit.AddPlayer(zone, 3, new TilePosition(3, 3));

        Run(zone, 60);

        Assert.Equal(wolf, zone.World.Read<NpcState>(guard).Target);
        Assert.InRange(Apart(zone, guard, wolf), 0, 1);
    }

    [Theory]
    [InlineData(6, 2, false)]
    [InlineData(12, 4, false)]
    [InlineData(6, 9, true)]
    public void Struck_on_the_way_to_its_night_tile_it_gives_up_only_when_far_from_the_route(int x, int y, bool givesUp)
    {
        var zone = NewZone(
            npc => npc with { Rules = BehaviorRules.Preset(BehaviorPreset.Brawler), LeashTiles = 3 },
            new NpcPlacement(AiTestKit.IdleNpc, new TilePosition(2, 2)) { NightPosition = new TilePosition(12, 2) }
        );
        var npc = Npc(zone, 1, x, y);
        using (var home = zone.World.Write<Spawn>(npc))
        {
            home.Value = home.Value with { SpawnTile = new TilePosition(2, 2), SpawnMap = AiTestKit.Map };
        }

        var player = AiTestKit.AddPlayer(zone, 2, new TilePosition(x + 1, y));

        Hurt(zone, player, npc);
        Run(zone, 3);

        Assert.Equal(givesUp, zone.World.Read<NpcMind>(npc).Returning);
    }

    [Fact]
    public void Two_summon_rules_used_on_one_tick_make_two_different_helpers()
    {
        var call = new BehaviorRule
        {
            When = BehaviorWhen.HealthBelow,
            Value = 50,
            Do = BehaviorDo.Summon,
            Npc = Rare,
            Amount = 1,
            CooldownSeconds = 60,
        };
        var zone = NewZone(
            npc => npc with { Rules = [call, call with { Npc = AiTestKit.IdleNpc }] },
            new NpcPlacement(AiTestKit.IdleNpc, AiTestKit.Center)
        );
        var hero = AiTestKit.AddPlayer(zone, 1, new TilePosition(4, 12), hp: 10_000);
        var spawn = new NpcSpawnSystem();
        zone.RunGameplay(1);
        spawn.Execute(zone.Context(1));
        var boss = Assert.Single(Monsters(zone, AiTestKit.IdleNpc));
        {
            using var write = zone.World.Write<NpcMind>(boss);
            write.Value = write.Value.Angered(hero, 5);
        }

        SetHealth(zone, boss, 1);
        for (var tick = 2; tick <= 30; tick++)
        {
            zone.RunGameplay(tick);
            spawn.Execute(zone.Context(tick));
        }

        var all = Spawned(zone.World);
        Assert.Equal(3, all.Count);
        Assert.Equal(3, all.Select(zone.World.Entities.Key).Distinct().Count());
    }

    [Fact]
    public void A_boss_remembers_who_hurt_it_after_they_die_until_it_resets()
    {
        var zone = NewZone(npc => Boss(npc) with { Boss = true });
        var boss = Npc(zone, 1, 2, 2);
        var fallen = AiTestKit.AddPlayer(zone, 2, new TilePosition(3, 2));
        var fighting = AiTestKit.AddPlayer(zone, 3, new TilePosition(4, 2));
        Hurt(zone, fallen, boss);
        Hurt(zone, fighting, boss);
        {
            using var write = zone.World.Write<VitalPools>(fallen);
            write.Value = write.Value with { Hp = 0 };
        }

        Run(zone, 5);

        var mind = zone.World.Read<NpcMind>(boss);
        Assert.DoesNotContain(mind.Threat.ToArray(), entry => entry.Foe == fallen);
        Assert.Contains(zone.World.Entities.Key(fallen), mind.Harmers.ToArray());

        // Nobody left to fight: it recovers and the list starts over.
        {
            using var write = zone.World.Write<VitalPools>(fighting);
            write.Value = write.Value with { Hp = 0 };
        }

        Run(zone, 40, start: 6);

        Assert.Empty(zone.World.Read<NpcMind>(boss).Harmers.ToArray());
    }

    private static List<EntityHandle> Spawned(World world)
    {
        var found = new List<EntityHandle>();
        foreach (var handle in world.Query<NpcState>())
        {
            found.Add(handle);
        }

        return found;
    }

    private static NpcDefinition Boss(NpcDefinition npc) =>
        npc with
        {
            Rules =
            [
                new BehaviorRule { When = BehaviorWhen.Calm, Do = BehaviorDo.Recover },
                new BehaviorRule
                {
                    When = BehaviorWhen.HealthBelow,
                    Value = 50,
                    Do = BehaviorDo.Summon,
                    Npc = Rare,
                    Amount = 2,
                    CooldownSeconds = 600,
                },
                new BehaviorRule
                {
                    When = BehaviorWhen.HealthBelow,
                    Value = 50,
                    Do = BehaviorDo.Say,
                    Text = new LocalizationKey("boss.enough"),
                    CooldownSeconds = 600,
                },
                new BehaviorRule { When = BehaviorWhen.Fighting, Do = BehaviorDo.Attack },
            ],
        };

    private static List<EntityHandle> Monsters(AiZone zone, ContentId<NpcDefinition> kind)
    {
        var found = new List<EntityHandle>();
        foreach (var handle in zone.World.Query<NpcState>())
        {
            if (zone.World.Read<NpcState>(handle).Definition == kind)
            {
                found.Add(handle);
            }
        }

        return found;
    }

    private static void SetHealth(AiZone zone, EntityHandle handle, int hp)
    {
        var vitals = zone.World.Read<VitalPools>(handle);
        using var write = zone.World.Write<VitalPools>(handle);
        write.Value = vitals with { Hp = hp };
    }

    [Fact]
    public void A_hurt_boss_calls_helpers_once_and_resets_when_the_fight_is_over()
    {
        var zone = NewZone(Boss, new NpcPlacement(AiTestKit.IdleNpc, AiTestKit.Center));
        var hero = AiTestKit.AddPlayer(zone, 1, new TilePosition(4, 12), hp: 10_000);
        var spawn = new NpcSpawnSystem();
        void Play(int ticks, long start)
        {
            for (var tick = start; tick < start + ticks; tick++)
            {
                zone.RunGameplay(tick);
                spawn.Execute(zone.Context(tick));
            }
        }

        Play(5, 1);
        var boss = Assert.Single(Monsters(zone, AiTestKit.IdleNpc));
        var full = zone.World.Read<VitalPools>(boss).Hp;
        {
            using var write = zone.World.Write<NpcMind>(boss);
            write.Value = write.Value.Angered(hero, 5);
        }

        Play(5, 6);
        Assert.Empty(Monsters(zone, Rare));

        SetHealth(zone, boss, full / 4);
        Play(30, 11);
        Assert.Equal(2, Monsters(zone, Rare).Count);

        // The boss gives up: the helpers leave and it is whole again.
        {
            using var write = zone.World.Write<NpcMind>(boss);
            write.Value = write.Value.Forgetting(hero);
        }

        Play(5, 41);
        Assert.Empty(Monsters(zone, Rare));
        Assert.Equal(full, zone.World.Read<VitalPools>(boss).Hp);
        Assert.Equal(0, zone.World.Read<NpcMind>(boss).ReadyAt(1));
    }
}
