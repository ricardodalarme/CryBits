using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Testing;
using CryBits.Testing.Replay;
using CryBits.Testing.Scenarios;

namespace CryBits.Simulation.Tests.Harness;

/// <summary>
/// Pins the fixture coverage: the determinism scenario must really run the leveling system and the ground
/// item expiry sweep, and the state hash must cover a player profile name.
/// </summary>
/// <remarks>
/// A fingerprint is only worth something if the scenario it covers exercises the systems it claims to. These
/// tests assert the behavior directly, so they fail if the fixture silently loses its experience producer or if
/// a stack never reaches its expiry.
/// </remarks>
public sealed class HarnessCorpusCoverageTests
{
    /// <summary>The fixture consumable awards experience and levels the character through the real producer.</summary>
    [Fact]
    public void Fixture_consumable_awards_experience_and_levels()
    {
        var world = HarnessFixtures.Scenario(ticks: 61).CreateWorld();

        world.RunTick();
        var alice = world.FindHandle(HarnessFixtures.Alice);
        Assert.Equal(1, world.World.Read<ProgressionState>(alice).Level);
        Assert.Equal(0, world.World.Read<ProgressionState>(alice).Experience);

        world.Run(60);

        var progression = world.World.Read<ProgressionState>(alice);

        // Two dummy kills (40 each) happen before the potion.
        Assert.Equal(80 + HarnessFixtures.PotionExperience, progression.Experience);
        Assert.Equal(7, progression.Level);
        Assert.Equal(6 * world.Content.Rules.Progression.StatPointsPerLevel, progression.StatPoints);
        Assert.True(
            world.World.Read<InventoryState>(alice).GetSlot(3).IsEmpty,
            "Using the consumable must consume it from its slot.");
    }

    /// <summary>A dropped stack expires on its authored inclusive despawn tick and not one tick earlier.</summary>
    [Fact]
    public void Ground_item_window_expires_a_dropped_stack()
    {
        const int window = 20;
        var scenario = new HarnessScenarioBuilder(
                HarnessFixtures.Content(),
                HarnessFixtures.WorldSeed,
                HarnessFixtures.Zone,
                HarnessFixtures.Map)
            .WithTicks(40)
            .WithGroundItemDespawnTicks(window)
            .Player(
                HarnessFixtures.Alice,
                new TilePosition(1, 1),
                "Alice",
                HarnessFixtures.HeroClass,
                inventory: HarnessFixtures.Inventory((HarnessFixtures.Rock, 2)))
            .At(5).Drop(HarnessFixtures.Alice, 0, 2)
            .Build();

        var world = scenario.CreateWorld();

        world.Run(6);
        Assert.Equal(2, GroundQuantity(world));

        world.Run(19);
        Assert.Equal(2, GroundQuantity(world));

        // The drop lands at tick 5, so the inclusive expiry tick is 5 + window.
        world.Run(1);
        Assert.Equal(0, GroundQuantity(world));
        Assert.Equal(0, world.TotalItemQuantity(HarnessFixtures.Rock));
    }

    /// <summary>The corpus scenario expires a looted stack inside its three-hundred-tick window.</summary>
    [Fact]
    public void Fixture_corpus_window_expires_a_looted_stack()
    {
        Assert.True(
            HarnessFixtures.DefaultGroundItemDespawnTicks > 0,
            "The fixture corpus must use a non-zero ground-item window so expiry is exercised.");

        var world = HarnessFixtures.Scenario().CreateWorld();
        world.Run(36);

        var found = false;
        EntityHandle handle = default;

        foreach (var candidate in world.World.Query<GroundItem>())
        {
            handle = candidate;
            found = true;
            break;
        }

        Assert.True(found, "The fixture must leave a looted stack on the ground by tick 35.");

        var ground = world.World.Read<GroundItem>(handle);
        Assert.True(ground.DespawnTick > 0, "A looted stack must carry the fixture window.");
        Assert.True(
            ground.DespawnTick <= world.Tick.Value + HarnessFixtures.DefaultGroundItemDespawnTicks,
            "The fixture window must be the lifetime the system applied.");

        // No pickup of this stack is scheduled, so it must be gone once its inclusive expiry tick arrives.
        world.Run((int)(ground.DespawnTick - world.Tick.Value));

        Assert.False(
            world.World.Entities.IsAlive(handle),
            "The looted stack must expire at its authored despawn tick.");
    }

    /// <summary>Two profiles that differ only in their name produce different state hashes.</summary>
    [Fact]
    public void Player_profile_name_changes_the_state_hash()
    {
        var alice = HarnessFixtures.Scenario(ticks: 30);
        var renamed = HarnessFixtures.Scenario(ticks: 30, aliceName: "Alicf");

        Assert.NotEqual(alice.Run().FinalHash, renamed.Run().FinalHash);

        // The name is part of the canonical command log too, so a rename is a configuration change, not an
        // opaque hash divergence.
        Assert.NotEqual(
            HarnessReplay.Capture(alice).ToCanonicalText(),
            HarnessReplay.Capture(renamed).ToCanonicalText());
    }

    /// <summary>Counts the amount of the fixture material lying on the ground.</summary>
    private static long GroundQuantity(HarnessWorld world)
    {
        long total = 0;

        foreach (var handle in world.World.Query<GroundItem>())
        {
            var ground = world.World.Read<GroundItem>(handle);
            if (ground.Item.Equals(HarnessFixtures.Rock))
            {
                total += ground.Amount;
            }
        }

        return total;
    }
}
