using CryBits.Simulation.Harness.Replay;

namespace CryBits.Simulation.Tests.Harness;

/// <summary>
/// Pins the checked-in cross-OS determinism corpus.
/// </summary>
/// <remarks>
/// <para>
/// The corpus is the canonical text of a full three-hundred-tick run of <see cref="HarnessFixtures.Scenario"/>,
/// with its fingerprint as the last line. The test loads the file from the source tree, replays the fixture
/// scenario against it, and asserts that every recorded tick hash matches the live run, so a behavior change
/// that is not regenerated fails on every operating system at the first diverging tick.
/// </para>
/// <para>
/// The file is also compared byte-for-byte with a fresh capture, which catches a configuration change that a
/// tick hash cannot see on its own (a lifetime or identity seed that never fires inside the window).
/// </para>
/// <para>
/// Regenerating is deliberate: run the test once with <c>CRYBITS_REGENERATE_CORPUS=1</c>, then pin the new
/// fingerprint in <see cref="PinnedFingerprint"/>. The pinned value is asserted, so regeneration alone never
/// makes this test pass. A missing corpus fails when <c>CRYBITS_REQUIRE_DETERMINISM=1</c> is set, which is what
/// the CI gate does, so a broken checkout cannot turn determinism coverage into a silent skip.
/// </para>
/// </remarks>
public sealed class HarnessCorpusTests
{
    /// <summary>The pinned fingerprint of the checked-in corpus.</summary>
    /// <remarks>
    /// This value is the SHA-256 of the corpus text without its fingerprint line. Changing it is a determinism
    /// decision, not a test fix: a new value means the simulation or the fixture scenario changed.
    /// </remarks>
    public const string PinnedFingerprint = "2e32c26132ce09589a959f5372b2b6f57dd4c3cce29c31a5a775bf07a1ed4d40";

    /// <summary>Gets the number of ticks the corpus covers.</summary>
    public const int CorpusTicks = 300;

    /// <summary>The checked-in corpus replays on this machine and matches the pinned fingerprint.</summary>
    [Fact]
    public void Checked_in_corpus_replays_every_tick_hash()
    {
        var path = HarnessCorpus.FilePath();
        var scenario = HarnessFixtures.Scenario(ticks: CorpusTicks);

        if (HarnessCorpus.RegenerateRequested)
        {
            Directory.CreateDirectory(HarnessCorpus.DirectoryPath());
            File.WriteAllText(path, HarnessReplay.Capture(scenario).ToCanonicalText());
        }

        RequireCorpus(path);

        var record = HarnessReplayRecord.Load(path);

        Assert.Equal(HarnessFixtures.Revision, record.ContentRevision);
        Assert.Equal(HarnessFixtures.WorldSeed, record.WorldSeed);
        Assert.Equal(HarnessFixtures.Zone, record.Zone);
        Assert.Equal(CorpusTicks, record.TickCount);
        Assert.Equal(CorpusTicks, record.TickHashes.Length);
        Assert.Equal(HarnessFixtures.DefaultGroundItemDespawnTicks, record.GroundItemDespawnTicks);
        Assert.True(record.GroundItemDespawnTicks > 0, "The corpus must exercise ground-item expiry.");
        Assert.Equal(scenario.PartyIdSeed, record.PartyIdSeed);
        Assert.Equal(scenario.TradeIdSeed, record.TradeIdSeed);
        Assert.Equal(PinnedFingerprint, record.Fingerprint.ToHex());

        var live = HarnessReplay.Capture(scenario);

        Assert.Equal(PinnedFingerprint, live.Fingerprint.ToHex());
        Assert.Equal(record.Fingerprint, live.Fingerprint);
        Assert.Equal(record.TickHashes, live.TickHashes);
        Assert.Equal(record.ToCanonicalText(), HarnessCorpus.ReadCanonicalText(path));

        var replay = HarnessReplay.Play(scenario, record);

        Assert.True(replay.Matched, replay.Reason);
        Assert.Equal(-1L, replay.DivergedAtTick);

        HarnessCorpus.EmitFingerprint(live.Fingerprint.ToHex());
    }

    /// <summary>The corpus records a fixed config, so a record cannot silently drift from the fixture.</summary>
    [Fact]
    public void Corpus_pins_the_fixture_configuration()
    {
        RequireCorpus(HarnessCorpus.FilePath());

        var record = HarnessReplayRecord.Load(HarnessCorpus.FilePath());
        var scenario = HarnessFixtures.Scenario(ticks: CorpusTicks);

        // A format version bump invalidates every checked-in corpus, so it is pinned here deliberately.
        Assert.Equal(2, HarnessReplayRecord.FormatVersion);
        Assert.StartsWith(
            HarnessReplayRecord.FormatHeader + "\n",
            HarnessCorpus.ReadCanonicalText(HarnessCorpus.FilePath()),
            StringComparison.Ordinal);
        Assert.Equal(scenario.Rate.Hertz, record.Rate.Hertz);
        Assert.Equal(scenario.StartTick, record.StartTick);
        Assert.Equal(scenario.CommandLog, record.CommandLog);
        Assert.NotEmpty(record.CommandLog);
        Assert.NotEqual(0UL, record.FinalHash);
    }

    /// <summary>Fails on a missing corpus when the CI gate requires determinism coverage.</summary>
    private static void RequireCorpus(string path)
    {
        if (File.Exists(path))
        {
            return;
        }

        if (HarnessCorpus.Required)
        {
            Assert.Fail(
                $"{HarnessCorpus.RequiredVariable}=1 but the determinism corpus is missing at {path}. " +
                $"Run with {HarnessCorpus.RegenerateVariable}=1 to write it.");
        }

        Assert.Skip(
            $"The determinism corpus is not present at {path}. " +
            $"Run with {HarnessCorpus.RegenerateVariable}=1 to write it.");
    }
}
