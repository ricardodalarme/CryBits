using CryBits.Core.Hashing;
using CryBits.Simulation.Harness;
using CryBits.Simulation.Harness.Replay;

namespace CryBits.Simulation.Tests.Harness;

/// <summary>
/// Pins replay capture and verification: a record reproduces every tick hash, carries a stable fingerprint, and
/// rejects a scenario whose configuration or action log changed.
/// </summary>
public sealed class HarnessReplayTests
{
    /// <summary>Replaying the recorded scenario reproduces every per-tick hash.</summary>
    [Fact]
    public void Replay_reproduces_every_tick_hash()
    {
        var record = HarnessReplay.Capture(HarnessFixtures.Scenario(ticks: 60));

        var result = HarnessReplay.Play(HarnessFixtures.Scenario(ticks: 60), record);

        Assert.True(result.Matched, result.Reason);
        Assert.Equal(-1L, result.DivergedAtTick);
        Assert.Equal(60, record.TickHashes.Length);
    }

    /// <summary>The record pins the configuration, the action log, and a stable cross-process fingerprint.</summary>
    [Fact]
    public void Record_carries_a_stable_fingerprint()
    {
        var scenario = HarnessFixtures.Scenario(ticks: 30);
        var record = HarnessReplay.Capture(scenario);
        var replayed = HarnessReplay.Capture(HarnessFixtures.Scenario(ticks: 30));

        Assert.Equal(HarnessFixtures.Revision, record.ContentRevision);
        Assert.Equal(HarnessFixtures.WorldSeed, record.WorldSeed);
        Assert.Equal(HarnessFixtures.Zone, record.Zone);
        Assert.Equal(30, record.TickCount);
        Assert.Equal(scenario.CommandLog.Length, record.CommandLog.Length);
        Assert.Equal(record.FinalHash, record.TickHashes[^1]);
        Assert.NotEqual(ContentHash.Empty, record.Fingerprint);
        Assert.Equal(record.Fingerprint, replayed.Fingerprint);

        var text = record.ToCanonicalText();
        Assert.Contains("harness-replay/2", text, StringComparison.Ordinal);
        Assert.Contains(record.Fingerprint.ToHex(), text, StringComparison.Ordinal);
        Assert.Contains("world-seed:", text, StringComparison.Ordinal);
    }

    /// <summary>A changed world seed is reported before any tick is simulated.</summary>
    [Fact]
    public void Replay_rejects_a_changed_seed()
    {
        var record = HarnessReplay.Capture(HarnessFixtures.Scenario(ticks: 30));

        var result = HarnessReplay.Play(
            HarnessFixtures.Scenario(seed: HarnessFixtures.WorldSeed + 1, ticks: 30),
            record);

        Assert.False(result.Matched);
        Assert.NotNull(result.Reason);
        Assert.Contains("seed", result.Reason, StringComparison.Ordinal);
    }

    /// <summary>A changed action schedule is reported as a scenario change, not as a tick divergence.</summary>
    [Fact]
    public void Replay_rejects_a_changed_action_log()
    {
        var record = HarnessReplay.Capture(HarnessFixtures.Scenario(ticks: 30));

        var result = HarnessReplay.Play(HarnessFixtures.Scenario(ticks: 30, withParty: false), record);

        Assert.False(result.Matched);
        Assert.NotNull(result.Reason);
        Assert.Contains("action log", result.Reason, StringComparison.Ordinal);
    }
}
