using CryBits.Core.Hashing;
using CryBits.Simulation.Harness;
using CryBits.Simulation.Harness.Replay;

namespace CryBits.Simulation.Tests.Harness;

/// <summary>
/// Pins replay capture and verification: a record reproduces every tick hash, carries a stable fingerprint that
/// is the digest of its own canonical text, round-trips through that text, and rejects a scenario whose
/// configuration or action log changed.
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
        Assert.Equal(scenario.GroundItemDespawnTicks, record.GroundItemDespawnTicks);
        Assert.Equal(scenario.PartyIdSeed, record.PartyIdSeed);
        Assert.Equal(scenario.TradeIdSeed, record.TradeIdSeed);
        Assert.Equal(30, record.TickCount);
        Assert.Equal(scenario.CommandLog.Length, record.CommandLog.Length);
        Assert.Equal(record.FinalHash, record.TickHashes[^1]);
        Assert.NotEqual(ContentHash.Empty, record.Fingerprint);
        Assert.Equal(record.Fingerprint, replayed.Fingerprint);

        var text = record.ToCanonicalText();
        Assert.StartsWith(HarnessReplayRecord.FormatHeader + "\n", text, StringComparison.Ordinal);
        Assert.Contains(record.Fingerprint.ToHex(), text, StringComparison.Ordinal);
        Assert.Contains("world-seed:", text, StringComparison.Ordinal);
        Assert.False(text.Contains('\r', StringComparison.Ordinal), "The canonical text must use LF line endings.");
    }

    /// <summary>Two independent captures of the same run produce byte-identical text and the same fingerprint.</summary>
    [Fact]
    public void Two_captures_produce_byte_identical_canonical_text()
    {
        var first = HarnessReplay.Capture(HarnessFixtures.Scenario(ticks: 60));
        var second = HarnessReplay.Capture(HarnessFixtures.Scenario(ticks: 60));

        Assert.Equal(first.Fingerprint, second.Fingerprint);
        Assert.Equal(first.ToCanonicalText(), second.ToCanonicalText());
        Assert.Equal(first.ToCanonicalText(), HarnessReplayRecord.FromCanonicalText(second.ToCanonicalText()).ToCanonicalText());
    }

    /// <summary>The fingerprint is the SHA-256 of the canonical text without its fingerprint line.</summary>
    [Fact]
    public void Fingerprint_is_the_digest_of_the_text_without_the_fingerprint_line()
    {
        var record = HarnessReplay.Capture(HarnessFixtures.Scenario(ticks: 30));
        var text = record.ToCanonicalText();
        var fingerprintLine = HarnessReplayRecord.FingerprintKey + ":" + record.Fingerprint.ToHex() + "\n";

        Assert.EndsWith(fingerprintLine, text, StringComparison.Ordinal);

        var body = text[..^fingerprintLine.Length];

        Assert.Equal(ContentHash.FromUtf8(body), record.Fingerprint);
        Assert.NotEqual(ContentHash.FromUtf8(text), record.Fingerprint);
    }

    /// <summary>The canonical text round-trips through the parser, preserving every field.</summary>
    [Fact]
    public void Canonical_text_round_trips_through_its_parser()
    {
        var record = HarnessReplay.Capture(HarnessFixtures.Scenario(ticks: 60));
        var text = record.ToCanonicalText();
        var parsed = HarnessReplayRecord.FromCanonicalText(text);

        Assert.Equal(text, parsed.ToCanonicalText());
        Assert.Equal(record.Fingerprint, parsed.Fingerprint);
        Assert.Equal(record.ContentRevision, parsed.ContentRevision);
        Assert.Equal(record.WorldSeed, parsed.WorldSeed);
        Assert.Equal(record.Zone, parsed.Zone);
        Assert.Equal(record.Rate.Hertz, parsed.Rate.Hertz);
        Assert.Equal(record.StartTick, parsed.StartTick);
        Assert.Equal(record.TickCount, parsed.TickCount);
        Assert.Equal(record.GroundItemDespawnTicks, parsed.GroundItemDespawnTicks);
        Assert.Equal(record.PartyIdSeed, parsed.PartyIdSeed);
        Assert.Equal(record.TradeIdSeed, parsed.TradeIdSeed);
        Assert.Equal(record.SchemaHashes, parsed.SchemaHashes);
        Assert.Equal(record.CommandLog, parsed.CommandLog);
        Assert.Equal(record.TickHashes, parsed.TickHashes);
        Assert.Equal(record.FinalHash, parsed.FinalHash);
    }

    /// <summary>A corpus file checked out with Windows line endings parses to the same record.</summary>
    [Fact]
    public void Parser_accepts_windows_line_endings()
    {
        var record = HarnessReplay.Capture(HarnessFixtures.Scenario(ticks: 30));
        var crlf = record.ToCanonicalText().Replace("\n", "\r\n", StringComparison.Ordinal);

        Assert.Equal(record.ToCanonicalText(), HarnessReplayRecord.FromCanonicalText(crlf).ToCanonicalText());
        Assert.Equal(record.Fingerprint, HarnessReplayRecord.FromCanonicalText(crlf).Fingerprint);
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

    /// <summary>A changed ground-item window is rejected before the run, like a seed or rate change.</summary>
    [Fact]
    public void Replay_rejects_a_changed_ground_item_despawn_window()
    {
        var record = HarnessReplay.Capture(HarnessFixtures.Scenario(ticks: 30));

        var result = HarnessReplay.Play(HarnessFixtures.Scenario(ticks: 30, groundItemDespawnTicks: 120), record);

        Assert.False(result.Matched);
        Assert.Equal(-1L, result.DivergedAtTick);
        Assert.NotNull(result.Reason);
        Assert.Contains("ground stacks", result.Reason, StringComparison.Ordinal);
        Assert.Contains("120", result.Reason, StringComparison.Ordinal);
    }

    /// <summary>A changed party identity seed is rejected before the run.</summary>
    [Fact]
    public void Replay_rejects_a_changed_party_id_seed()
    {
        var record = HarnessReplay.Capture(HarnessFixtures.Scenario(ticks: 30));

        var result = HarnessReplay.Play(HarnessFixtures.Scenario(ticks: 30, partyIdSeed: 7), record);

        Assert.False(result.Matched);
        Assert.Equal(-1L, result.DivergedAtTick);
        Assert.NotNull(result.Reason);
        Assert.Contains("party identities", result.Reason, StringComparison.Ordinal);
    }

    /// <summary>A changed trade identity seed is rejected before the run.</summary>
    [Fact]
    public void Replay_rejects_a_changed_trade_id_seed()
    {
        var record = HarnessReplay.Capture(HarnessFixtures.Scenario(ticks: 30));

        var result = HarnessReplay.Play(HarnessFixtures.Scenario(ticks: 30, tradeIdSeed: 9), record);

        Assert.False(result.Matched);
        Assert.Equal(-1L, result.DivergedAtTick);
        Assert.NotNull(result.Reason);
        Assert.Contains("trade identities", result.Reason, StringComparison.Ordinal);
    }

    /// <summary>Options that would change a replayed configuration are rejected before a world is built.</summary>
    [Fact]
    public void Scenario_options_reject_a_changed_replay_configuration()
    {
        var scenario = HarnessFixtures.Scenario(ticks: 10);
        var options = scenario.ToOptions();

        var despawn = Assert.Throws<ArgumentException>(() =>
            scenario.CreateWorld(options with { GroundItemDespawnTicks = options.GroundItemDespawnTicks + 1 }));
        var party = Assert.Throws<ArgumentException>(() =>
            scenario.CreateWorld(options with { PartyIdSeed = options.PartyIdSeed + 1 }));
        var trade = Assert.Throws<ArgumentException>(() =>
            scenario.CreateWorld(options with { TradeIdSeed = options.TradeIdSeed + 1 }));

        Assert.Contains("ground stacks", despawn.Message, StringComparison.Ordinal);
        Assert.Contains("party identities", party.Message, StringComparison.Ordinal);
        Assert.Contains("trade identities", trade.Message, StringComparison.Ordinal);
    }

    /// <summary>The three completed configuration fields really change the simulated state.</summary>
    [Fact]
    public void Completed_configuration_fields_are_covered_by_the_state_hash()
    {
        var baseline = HarnessFixtures.Scenario(ticks: 90).Run().FinalHash;

        Assert.NotEqual(baseline, HarnessFixtures.Scenario(ticks: 90, groundItemDespawnTicks: 30).Run().FinalHash);
        Assert.NotEqual(baseline, HarnessFixtures.Scenario(ticks: 90, partyIdSeed: 7).Run().FinalHash);
        Assert.NotEqual(baseline, HarnessFixtures.Scenario(ticks: 90, tradeIdSeed: 9).Run().FinalHash);
    }

    /// <summary>A single wrong tick hash is reported with its tick, its expected hash, and its actual hash.</summary>
    [Fact]
    public void Replay_reports_the_divergent_tick_and_its_hashes()
    {
        var scenario = HarnessFixtures.Scenario(ticks: 30);
        var record = HarnessReplay.Capture(scenario);
        const int index = 11;
        var tampered = record.TickHashes.SetItem(index, unchecked(record.TickHashes[index] ^ 0x5A5A5A5A5A5A5A5AUL));
        var expectedRecord = new HarnessReplayRecord(
            record.ContentRevision,
            record.WorldSeed,
            record.Zone,
            record.Rate,
            record.StartTick,
            record.TickCount,
            record.GroundItemDespawnTicks,
            record.PartyIdSeed,
            record.TradeIdSeed,
            record.SchemaHashes,
            record.CommandLog,
            tampered);

        var result = HarnessReplay.Play(scenario, expectedRecord);

        Assert.False(result.Matched);
        Assert.Equal(record.StartTick.Value + index, result.DivergedAtTick);
        Assert.Equal(tampered[index], result.ExpectedHash);
        Assert.Equal(record.TickHashes[index], result.ActualHash);
        Assert.NotNull(result.Reason);
        Assert.Contains("diverged at tick 11", result.Reason, StringComparison.Ordinal);
        Assert.Contains($"0x{tampered[index]:x16}", result.Reason, StringComparison.Ordinal);
        Assert.Contains($"0x{record.TickHashes[index]:x16}", result.Reason, StringComparison.Ordinal);
    }

    /// <summary>A text that does not hash to its declared fingerprint is rejected with the field and line.</summary>
    [Fact]
    public void Parser_rejects_a_text_whose_fingerprint_does_not_match()
    {
        var record = HarnessReplay.Capture(HarnessFixtures.Scenario(ticks: 10));
        var text = record.ToCanonicalText();
        var tampered = text.Replace(
            $"tick-hash:{record.TickHashes[3]}",
            $"tick-hash:{record.TickHashes[3] + 1}",
            StringComparison.Ordinal);

        Assert.NotEqual(text, tampered);

        var error = Assert.Throws<HarnessReplayParseException>(() => HarnessReplayRecord.FromCanonicalText(tampered));

        Assert.Equal(HarnessReplayRecord.FingerprintKey, error.Field);
        Assert.Contains("hashes to", error.Reason, StringComparison.Ordinal);

        // One header line, eleven configuration lines, one line per action, one per tick hash.
        Assert.Equal(23 + record.CommandLog.Length, error.LineNumber);
    }

    /// <summary>A missing configuration field is reported by name.</summary>
    [Fact]
    public void Parser_reports_a_missing_field_by_name()
    {
        var record = HarnessReplay.Capture(HarnessFixtures.Scenario(ticks: 10));
        var text = record.ToCanonicalText().Replace(
            $"party-id-seed:{record.PartyIdSeed}\n",
            string.Empty,
            StringComparison.Ordinal);

        var error = Assert.Throws<HarnessReplayParseException>(() => HarnessReplayRecord.FromCanonicalText(text));

        Assert.Equal("trade-id-seed", error.Field);
        Assert.Contains("party-id-seed", error.Reason, StringComparison.Ordinal);
        Assert.Equal(9, error.LineNumber);
    }

    /// <summary>A record of another format version is rejected instead of being guessed at.</summary>
    [Fact]
    public void Parser_rejects_another_format_version()
    {
        var record = HarnessReplay.Capture(HarnessFixtures.Scenario(ticks: 10));
        var text = record.ToCanonicalText().Replace(
            HarnessReplayRecord.FormatHeader,
            "harness-replay/1",
            StringComparison.Ordinal);

        var error = Assert.Throws<HarnessReplayParseException>(() => HarnessReplayRecord.FromCanonicalText(text));

        Assert.Null(error.Field);
        Assert.Equal(1, error.LineNumber);
        Assert.Contains("harness-replay/1", error.Reason, StringComparison.Ordinal);
    }

    /// <summary>A text that parses but is not in canonical form is rejected instead of being echoed back.</summary>
    [Fact]
    public void Parser_rejects_non_canonical_formatting()
    {
        var record = HarnessReplay.Capture(HarnessFixtures.Scenario(ticks: 10));
        var text = record.ToCanonicalText();
        var fingerprintLine = HarnessReplayRecord.FingerprintKey + ":" + record.Fingerprint.ToHex() + "\n";
        var body = text[..^fingerprintLine.Length];

        // A zero-padded count parses to the same value, so only the canonical-form rule can reject it.
        var padded = body.Replace("tick-count:", "tick-count:0", StringComparison.Ordinal);
        Assert.NotEqual(body, padded);

        var forged = padded + HarnessReplayRecord.FingerprintKey + ":" + ContentHash.FromUtf8(padded).ToHex() + "\n";
        var error = Assert.Throws<HarnessReplayParseException>(() => HarnessReplayRecord.FromCanonicalText(forged));

        Assert.Contains("canonical", error.Reason, StringComparison.Ordinal);
    }
}
