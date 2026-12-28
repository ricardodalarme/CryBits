using System.Diagnostics;
using CryBits.Content.Catalogs;
using CryBits.Contracts.Movement;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Testing;

namespace CryBits.Simulation.Tests.Harness;

/// <summary>
/// Pins the determinism contract of the harness: the same scenario always produces the same per-tick hashes,
/// and the three-hundred-tick scenario really exercises the domains it claims to.
/// </summary>
public sealed class HarnessDeterminismTests
{
    /// <summary>The harness assembly is loadable from the test host.</summary>
    [Fact]
    public void Harness_assembly_loads() =>
        Assert.Equal("CryBits.Testing", typeof(HarnessWorld).Assembly.GetName().Name);

    /// <summary>Two independent runs of the same scenario agree on every tick and on the final hash.</summary>
    [Fact]
    public void Same_scenario_twice_produces_identical_per_tick_hashes()
    {
        var first = HarnessFixtures.Scenario().Run();
        var second = HarnessFixtures.Scenario().Run();

        Assert.Equal(first.TickCount, second.TickCount);
        Assert.Equal(first.TickHashes, second.TickHashes);
        Assert.Equal(first.FinalHash, second.FinalHash);
        Assert.Empty(first.Violations);
    }

    /// <summary>Where a process writes its fingerprint; unset in a normal run.</summary>
    private const string FingerprintFileVariable = "CRYBITS_FINGERPRINT_FILE";

    /// <summary>Writes the fingerprint that another process, or CI on another system, compares.</summary>
    [Fact]
    public void Writes_the_fingerprint_of_this_process()
    {
        var path = Environment.GetEnvironmentVariable(FingerprintFileVariable)
            ?? Path.Combine(HarnessRepository.Root(), "artifacts", "determinism", "fingerprint.txt");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Fingerprint() + "\n");
    }

    /// <summary>
    /// A second process agrees. It has other string hash seeds and static state, which two runs in one process
    /// share.
    /// </summary>
    [Fact]
    public async Task Another_process_reaches_the_same_fingerprint()
    {
        var ct = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("crybits-determinism-");
        try
        {
            var path = Path.Combine(folder.FullName, "fingerprint.txt");
            var start = new ProcessStartInfo("dotnet")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            start.ArgumentList.Add(typeof(HarnessDeterminismTests).Assembly.Location);
            start.ArgumentList.Add("-method");
            start.ArgumentList.Add(
                $"{typeof(HarnessDeterminismTests).FullName}.{nameof(Writes_the_fingerprint_of_this_process)}"
            );
            start.Environment[FingerprintFileVariable] = path;

            using var process = Process.Start(start) ?? throw new InvalidOperationException("No second process.");
            var text = process.StandardOutput.ReadToEndAsync(ct);
            var error = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);

            Assert.True(process.ExitCode == 0, await text + await error);
            Assert.Equal(Fingerprint(), (await File.ReadAllTextAsync(path, ct)).Trim());
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static string Fingerprint() => string.Join(',', HarnessFixtures.Scenario().Run().TickHashes);

    /// <summary>The three-hundred-tick scenario covers movement, combat, loot, inventory, party, trade, death, and ground items.</summary>
    [Fact]
    public void Three_hundred_tick_scenario_covers_every_domain()
    {
        var world = HarnessFixtures.Scenario().CreateWorld();

        // Ticks 0..3: the player arrives next to the NPC and kills it; the loot roll creates a ground stack.
        world.Run(4);

        var dummy = world.FindHandle(HarnessFixtures.DummyKey);
        var alice = world.FindHandle(HarnessFixtures.Alice);

        Assert.True(world.World.Read<VitalPools>(dummy).IsDead, "the combat NPC must die on the attack tick.");
        Assert.Equal(new TilePosition(2, 1), world.World.Read<Position>(alice).Tile);
        Assert.True(CountGroundItems(world) > 0, "the NPC death must roll a ground stack.");

        // Ticks 4..34: the NPC respawns at its spawn binding and the player picked the dropped material up.
        world.Run(31);

        Assert.False(world.World.Read<VitalPools>(dummy).IsDead, "the combat NPC must respawn.");
        Assert.True(
            world.TotalItemQuantity(HarnessFixtures.Rock) >= 2,
            "the dropped and picked-up material must be back in the world."
        );

        // Ticks 35..79: the pre-trade state. The trade still has to be committed.
        world.Run(45);

        var swordBefore = world.TotalItemQuantity(HarnessFixtures.Sword);
        var goldBefore = world.TotalItemQuantity(HarnessFixtures.Gold);

        Assert.Equal(1, swordBefore);
        Assert.Equal(15, goldBefore);

        // Ticks 80..86: invite, offers, both confirmations, and a committed transfer.
        world.Run(7);

        Assert.Equal(swordBefore, world.TotalItemQuantity(HarnessFixtures.Sword));
        Assert.Equal(goldBefore, world.TotalItemQuantity(HarnessFixtures.Gold));

        var bob = world.FindHandle(HarnessFixtures.Bob);
        Assert.Contains(world.World.Read<InventoryState>(bob).Slots.ToArray(), stack =>
            stack.Item.Equals(HarnessFixtures.Sword)
        );
        Assert.DoesNotContain(world.World.Read<InventoryState>(alice).Slots.ToArray(), stack =>
            stack.Item.Equals(HarnessFixtures.Sword)
        );

        Assert.True(
            world.Party.TryGetParty(HarnessFixtures.Alice, out var party),
            "the party commands must form a party."
        );
        Assert.Equal(2, party.MemberCount);

        // Ticks 87..299: the player death and respawn, the post-respawn movement, and the repeated kills.
        world.Run(213);

        Assert.True(world.World.Entities.IsAlive(bob), "the dead player must respawn as the same entity.");
        Assert.False(world.World.Read<VitalPools>(bob).IsDead);
        Assert.Equal(new TilePosition(1, 2), world.World.Read<Position>(bob).Tile);
        Assert.Equal(299L, world.Tick.Value);
    }

    /// <summary>A content revision, seed, or schema change alters the fingerprint deliberately.</summary>
    [Fact]
    public void Content_revision_seed_and_schema_changes_alter_the_hash()
    {
        var baseline = HarnessFixtures.Scenario(ticks: 30).Run().FinalHash;
        var revised = HarnessFixtures
            .Scenario(content: HarnessFixtures.Content(revision: HarnessFixtures.OtherRevision), ticks: 30)
            .Run()
            .FinalHash;
        var reseeded = HarnessFixtures.Scenario(seed: HarnessFixtures.WorldSeed + 1, ticks: 30).Run().FinalHash;
        var reschema = HarnessFixtures
            .Scenario(
                content: HarnessFixtures.Content(
                    schemaVersion: new ContentSchemaVersion(ContentSchemaVersion.Current.Value + 1)
                ),
                ticks: 30
            )
            .Run()
            .FinalHash;

        Assert.NotEqual(baseline, revised);
        Assert.NotEqual(baseline, reseeded);
        Assert.NotEqual(baseline, reschema);
        Assert.NotEqual(revised, reseeded);
    }

    /// <summary>The fingerprint covers the inventory, party aggregate, and ground-item state.</summary>
    [Fact]
    public void State_hash_covers_inventory_party_and_ground_item_state()
    {
        var baseline = HarnessFixtures.Scenario(ticks: 30).Run().FinalHash;
        var richerInventory = HarnessFixtures.Scenario(ticks: 30, bobGold: 6).Run().FinalHash;
        var expiringGround = HarnessFixtures.Scenario(ticks: 30, groundItemDespawnTicks: 30).Run().FinalHash;

        // A party only exists after its commands run, so the party comparison needs a window past tick 71.
        var partyBaseline = HarnessFixtures.Scenario(ticks: 90).Run().FinalHash;
        var withoutParty = HarnessFixtures.Scenario(ticks: 90, withParty: false).Run().FinalHash;

        Assert.NotEqual(baseline, richerInventory);
        Assert.NotEqual(baseline, expiringGround);
        Assert.NotEqual(partyBaseline, withoutParty);
    }

    /// <summary>Counts the ground-item entities of a world.</summary>
    private static int CountGroundItems(HarnessWorld world)
    {
        var count = 0;

        foreach (var _ in world.World.Query<GroundItem>())
        {
            count++;
        }

        return count;
    }
}
