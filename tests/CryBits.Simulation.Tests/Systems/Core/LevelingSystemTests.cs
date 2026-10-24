using CryBits.Content.Rules;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Contracts.Events;
using CryBits.Simulation.Scheduling;
using ProgressionComponent = CryBits.Simulation.Contracts.Components.Progression;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Simulation.Tests.Systems.Core;

/// <summary>
/// Fixed-seed scenarios for experience awards, thresholds, multi-level awards, saturation, maximum
/// level, stat points, and derived vital pools.
/// </summary>
public sealed class LevelingSystemTests
{
    /// <summary>Experience exactly at the next threshold levels the character; one point less does not.</summary>
    [Fact]
    public void Experience_exactly_at_the_threshold_levels_up()
    {
        var zone = Zone(new ProgressionRules(100, 1000, 10, 3, 100));
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));

        Award(zone, player, 199, 1);
        Assert.Equal(1, zone.World.Read<ProgressionComponent>(player).Level);
        Assert.Equal(199, zone.World.Read<ProgressionComponent>(player).Experience);
        Assert.Equal(0, zone.Events<LevelUpEvent>().Length);

        Award(zone, player, 1, 2);
        var progression = zone.World.Read<ProgressionComponent>(player);
        Assert.Equal(2, progression.Level);
        Assert.Equal(200, progression.Experience);
        Assert.Equal(3, progression.StatPoints);

        var levelUps = zone.Events<LevelUpEvent>();
        Assert.Equal(1, levelUps.Length);
        Assert.Equal(2, levelUps[0].NewLevel);
    }

    /// <summary>A large award crosses several thresholds and emits one fact per level.</summary>
    [Fact]
    public void Large_award_emits_one_level_up_per_level()
    {
        var zone = Zone(new ProgressionRules(100, 1000, 10, 3, 100));
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));

        Award(zone, player, 700, 5);

        var progression = zone.World.Read<ProgressionComponent>(player);
        Assert.Equal(3, progression.Level);
        Assert.Equal(700, progression.Experience);
        Assert.Equal(6, progression.StatPoints);

        var levelUps = zone.Events<LevelUpEvent>();
        Assert.Equal(2, levelUps.Length);
        Assert.Equal(2, levelUps[0].NewLevel);
        Assert.Equal(3, levelUps[1].NewLevel);
    }

    /// <summary>An extreme award saturates the experience total and still levels to the maximum.</summary>
    [Fact]
    public void Extreme_award_saturates_without_overflow()
    {
        var zone = Zone(new ProgressionRules(100, 150, 99, 3, 100));
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1), experience: long.MaxValue - 5);

        Award(zone, player, long.MaxValue, 7);

        var progression = zone.World.Read<ProgressionComponent>(player);
        Assert.Equal(long.MaxValue, progression.Experience);
        Assert.Equal(99, progression.Level);
        Assert.Equal(98 * 3, progression.StatPoints);
    }

    /// <summary>The maximum level is enforced even when the curve is trivially reachable.</summary>
    [Fact]
    public void Maximum_level_is_enforced()
    {
        var zone = Zone(new ProgressionRules(100, 0, 3, 3, 100));
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));

        Award(zone, player, 10_000, 9);

        var progression = zone.World.Read<ProgressionComponent>(player);
        Assert.Equal(3, progression.Level);
        Assert.Equal(6, progression.StatPoints);
        Assert.Equal(2, zone.Events<LevelUpEvent>().Length);
    }

    /// <summary>Each level grants the configured number of attribute points.</summary>
    [Fact]
    public void Each_level_grants_stat_points()
    {
        var zone = Zone(new ProgressionRules(100, 1000, 10, 4, 100));
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));

        Award(zone, player, 200, 3);

        Assert.Equal(2, zone.World.Read<ProgressionComponent>(player).Level);
        Assert.Equal(4, zone.World.Read<ProgressionComponent>(player).StatPoints);
    }

    /// <summary>A level-up recomputes the derived maximum pools and clamps the current pools.</summary>
    [Fact]
    public void Level_up_recomputes_and_clamps_derived_vitals()
    {
        var zone = Zone(new ProgressionRules(100, 1000, 10, 3, 100));
        var player = CoreSystemTestKit.AddPlayer(
            zone,
            1,
            new TilePosition(1, 1),
            endurance: 2,
            intelligence: 1);

        using (var write = zone.World.Write<VitalsComponent>(player))
        {
            write.Value = new VitalsComponent(140, 60, 140, 60);
        }

        Award(zone, player, 200, 4);

        var vitals = zone.World.Read<VitalsComponent>(player);
        Assert.Equal(106, vitals.MaxHp);
        Assert.Equal(54, vitals.MaxMp);
        Assert.Equal(106, vitals.Hp);
        Assert.Equal(54, vitals.Mp);
    }

    /// <summary>A non-positive award changes nothing.</summary>
    [Fact]
    public void Non_positive_award_is_ignored()
    {
        var zone = Zone(new ProgressionRules(100, 1000, 10, 3, 100));
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));

        Award(zone, player, -50, 11);

        Assert.Equal(0, zone.World.Read<ProgressionComponent>(player).Experience);
        Assert.Equal(1, zone.World.Read<ProgressionComponent>(player).Level);
        Assert.Equal(0, zone.Events<LevelUpEvent>().Length);
    }

    /// <summary>An award aimed at an NPC is ignored because NPCs do not progress.</summary>
    [Fact]
    public void Award_to_an_npc_is_ignored()
    {
        var zone = Zone(new ProgressionRules(100, 1000, 10, 3, 100));
        var npc = CoreSystemTestKit.AddNpc(zone, 1, new TilePosition(2, 1));

        Award(zone, npc, 500, 12);

        Assert.False(zone.World.Has<ProgressionComponent>(npc));
        Assert.Equal(0, zone.Events<LevelUpEvent>().Length);
    }

    /// <summary>The system's threshold recurrence matches the content curve at the maximum level.</summary>
    [Fact]
    public void Threshold_recurrence_matches_the_content_curve()
    {
        var ruleSets = new[]
        {
            new ProgressionRules(100, 150, 99, 3, 100),
            new ProgressionRules(7, 250, 20, 2, 50),
            new ProgressionRules(1000, 50, 10, 1, 0),
            new ProgressionRules(50, 1000, 8, 3, 100),
            new ProgressionRules(30, 0, 3, 3, 100),
        };

        foreach (var rules in ruleSets)
        {
            var exact = Zone(rules);
            var exactPlayer = CoreSystemTestKit.AddPlayer(exact, 1, new TilePosition(1, 1));
            Award(exact, exactPlayer, rules.ExperienceToReachMaxLevel, 5);
            Assert.Equal(rules.MaxLevel, exact.World.Read<ProgressionComponent>(exactPlayer).Level);

            var shortByOne = Zone(rules);
            var shortPlayer = CoreSystemTestKit.AddPlayer(shortByOne, 1, new TilePosition(1, 1));
            Award(shortByOne, shortPlayer, rules.ExperienceToReachMaxLevel - 1, 5);
            Assert.True(shortByOne.World.Read<ProgressionComponent>(shortPlayer).Level < rules.MaxLevel);
        }
    }

    /// <summary>Stages one experience fact and runs the post-simulation phase that consumes it.</summary>
    private static void Award(CoreZone zone, CryBits.Core.Ids.EntityHandle entity, long amount, long tick)
    {
        zone.StageEvent(new ExperienceAwardedEvent(entity, amount, new CryBits.Core.Time.Tick(tick)));
        zone.RunPhase(SystemPhase.PostSimulation, tick);
    }

    /// <summary>Builds a zone with the progression rules under test.</summary>
    private static CoreZone Zone(ProgressionRules progression)
    {
        var rules = CoreSystemTestKit.Rules(
            movement: new MovementRules(1024, 1024, 3, 2),
            vitals: new VitalsRules(0, 0, 0),
            progression: progression);
        return CoreSystemTestKit.NewZone(CoreSystemTestKit.NewContent(rules));
    }
}
