using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Effects;
using CryBits.Simulation.Systems.Ai;
using CryBits.Simulation.Systems.Combat;
using CryBits.Simulation.Systems.Common;
using CryBits.Simulation.Systems.Spawning;
using CryBits.Simulation.Systems.Spells;
using SpawnComponent = CryBits.Contracts.Components.Spawn;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Tests.Systems.Ai;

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

    private static readonly ContentId<NpcDefinition> Rare =
        new(Guid.Parse("33333333-4444-4555-8666-777777777799"));

    private static AiZone NewZone(Func<NpcDefinition, NpcDefinition> idle, params NpcPlacement[] placements)
    {
        var content = AiTestKit.NewContent(
            bounds: new TileRect(0, 0, 16, 16),
            placements: placements.Length == 0 ? null : [.. placements]);
        var original = content.Definitions.Npcs.Get(AiTestKit.IdleNpc);
        content = content.WithDefinitions(new DefinitionSet(
            content.Definitions.Classes,
            content.Definitions.Items,
            new DefinitionCatalog<NpcDefinition>(
                [idle(original), original with { Id = Rare, Vitals = new CryBits.Content.Definitions.Vitals(90, 0, 90, 0) }]),
            content.Definitions.Shops,
            content.Definitions.Tilesets)
        {
            Spells = new DefinitionCatalog<SpellDefinition>([Mend]),
        });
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

    private static long Apart(AiZone zone, EntityHandle left, EntityHandle right) => Math.Max(
        Math.Abs(Tile(zone, left).X - Tile(zone, right).X), Math.Abs(Tile(zone, left).Y - Tile(zone, right).Y));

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
        var zone = NewZone(npc => npc with
        {
            Rules = [new BehaviorRule { When = BehaviorWhen.AllyHurt, Value = 70, Do = BehaviorDo.HealAlly, Spell = Mend.Id, CooldownSeconds = 60 }],
        });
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

        Assert.Equal(12, zone.World.Read<VitalsComponent>(friend).Hp);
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
        Assert.Equal(20, zone.World.Read<VitalsComponent>(guard).Hp);
        Assert.False(FightRules.MayHurt(
            zone.Content, zone.World, zone.Context(tick).Tick, player, guard, null, out var reason));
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
            new NpcPlacement(AiTestKit.IdleNpc, new TilePosition(3, 3)));
        var spawn = new NpcSpawnSystem();
        var context = zone.Context(1);

        spawn.Execute(context);
        spawn.Execute(context);

        var npc = Assert.Single(Spawned(zone.World));
        Assert.Equal(Rare, zone.World.Read<NpcState>(npc).Definition);
        Assert.Equal(AiTestKit.IdleNpc, zone.World.Read<SpawnComponent>(npc).Definition);
        Assert.Equal(90, zone.World.Read<VitalsComponent>(npc).Hp);
    }

    [Fact]
    public void An_archer_shoots_its_foe()
    {
        var zone = NewZone(npc => npc with
        {
            Rules = BehaviorRules.Preset(BehaviorPreset.Archer),
            Weapon = new WeaponProfile { Shape = WeaponShape.Projectile, RangeTiles = 5, ProjectileSpeed = 192, AttackTicks = 30 },
        });
        var archer = Npc(zone, 1, 2, 2);
        zone.World.Add(archer, Casting.Empty);
        var player = AiTestKit.AddPlayer(zone, 2, new TilePosition(6, 2));
        var combat = new CombatSystem();
        var spells = new SpellSystem();
        Hurt(zone, player, archer);

        for (var tick = 1; tick <= 120; tick++)
        {
            zone.RunGameplay(tick);
            combat.Execute(zone.Context(tick));
            spells.Execute(zone.Context(tick));
            zone.Boundary.Commands.Clear();
        }

        Assert.True(zone.World.Read<VitalsComponent>(player).Hp < 100);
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
}
