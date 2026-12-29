using CryBits.Content.Definitions.Stats;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Testing.Scenarios;

namespace CryBits.Simulation.Tests.Harness;

/// <summary>Fixed-seed scenarios for the experience a kill awards, alone and in a party.</summary>
public sealed class KillExperienceTests
{
    /// <summary>The reward of the fixture dummy.</summary>
    private const long DummyReward = 40;

    [Fact]
    public void Solo_kills_give_the_killer_the_whole_reward_and_eventually_a_level()
    {
        var world = Scenario(withParty: false).CreateWorld();
        world.Run(400);

        var alice = world.World.Read<ProgressionState>(world.FindHandle(HarnessFixtures.Alice));
        var bob = world.World.Read<ProgressionState>(world.FindHandle(HarnessFixtures.Bob));

        Assert.True(alice.Experience >= DummyReward * 3);
        Assert.Equal(0, alice.Experience % DummyReward);
        Assert.True(alice.Level > 1);
        Assert.True(alice.StatPoints > 0);
        Assert.Equal(0, bob.Experience);
    }

    [Fact]
    public void Party_members_split_the_shared_part_of_a_kill()
    {
        var world = Scenario(withParty: true).CreateWorld();
        world.Run(30);

        var pool = DummyReward * world.Content.Rules.Progression.PartySharePercent / 100;
        var alice = world.World.Read<ProgressionState>(world.FindHandle(HarnessFixtures.Alice));
        var bob = world.World.Read<ProgressionState>(world.FindHandle(HarnessFixtures.Bob));

        Assert.True(pool > 0);
        Assert.Equal(DummyReward - pool + (pool / 2), alice.Experience);
        Assert.Equal(pool / 2, bob.Experience);
    }

    [Fact]
    public void A_point_earned_by_killing_is_spent_on_endurance_and_saved()
    {
        var builder = Builder(withParty: false);
        builder.At(380).AllocateStat(HarnessFixtures.Alice, AttributeKind.Endurance);
        var world = builder.Build().CreateWorld();
        world.Run(379);

        var alice = world.FindHandle(HarnessFixtures.Alice);
        var before = world.World.Read<ProgressionState>(alice);
        var maxHp = world.World.Read<Gameplay.Shared.Vitals.VitalPools>(alice).MaxHp;

        world.Run(21);

        var after = world.World.Read<ProgressionState>(alice);
        Assert.Equal(before.StatPoints - 1, after.StatPoints);
        Assert.Equal(before.Endurance + 1, after.Endurance);
        // The recompute adds the class base endurance on top of the point.
        Assert.True(world.World.Read<Gameplay.Shared.Vitals.VitalPools>(alice).MaxHp > maxHp);
    }

    [Fact]
    public void A_player_without_points_cannot_spend_one()
    {
        var builder = Builder(withParty: false);
        builder.At(2).AllocateStat(HarnessFixtures.Bob, AttributeKind.Strength);
        var world = builder.Build().CreateWorld();
        world.Run(4);

        var bob = world.World.Read<ProgressionState>(world.FindHandle(HarnessFixtures.Bob));
        Assert.Equal(0, bob.Strength);
        Assert.Equal(0, bob.StatPoints);
    }

    [Fact]
    public void Kill_experience_is_deterministic() => Assert.Equal(Run(), Run());

    private static ulong Run()
    {
        var world = Scenario(withParty: true).CreateWorld();
        world.Run(400);
        return world.ComputeStateHash();
    }

    private static HarnessScenario Scenario(bool withParty) => Builder(withParty).Build();

    private static HarnessScenarioBuilder Builder(bool withParty)
    {
        var builder = new HarnessScenarioBuilder(
            HarnessFixtures.Content(),
            HarnessFixtures.WorldSeed,
            HarnessFixtures.Zone,
            HarnessFixtures.Map
        )
            .WithTickRate(30)
            .WithTicks(400)
            .Player(HarnessFixtures.Alice, new TilePosition(2, 1), "Alice", HarnessFixtures.HeroClass)
            .Player(HarnessFixtures.Bob, new TilePosition(1, 2), "Bob", HarnessFixtures.HeroClass)
            .Npc(
                HarnessFixtures.DummyKey,
                new TilePosition(3, 1),
                HarnessFixtures.Dummy,
                hp: 10,
                maxHp: 10,
                respawnSeconds: 1
            );

        if (withParty)
        {
            builder.At(1).PartyInvite(HarnessFixtures.Alice, HarnessFixtures.Bob);
            builder.At(2).PartyAccept(HarnessFixtures.Bob, HarnessFixtures.Alice);
        }

        for (var tick = 5; tick < 400; tick += 32)
        {
            builder.At(tick).Attack(HarnessFixtures.Alice, HarnessFixtures.DummyKey);
        }

        return builder;
    }
}
