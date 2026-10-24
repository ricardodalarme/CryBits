using CryBits.Simulation.Harness.Hashing;
using CryBits.Simulation.Harness.Scenarios;
using System.Globalization;

namespace CryBits.Simulation.Harness.Replay;

/// <summary>
/// The outcome of replaying a recorded scenario.
/// </summary>
/// <param name="Matched">Whether the replay reproduced every recorded tick hash.</param>
/// <param name="DivergedAtTick">The tick the replay diverged at, or <c>-1</c> when it matched.</param>
/// <param name="ExpectedHash">The recorded hash at the divergence, or zero.</param>
/// <param name="ActualHash">The reproduced hash at the divergence, or zero.</param>
/// <param name="Reason">
/// A description of a configuration, action-log, or per-tick divergence, or <see langword="null"/> when the
/// replay matched.
/// </param>
public readonly record struct HarnessReplayResult(
    bool Matched,
    long DivergedAtTick,
    ulong ExpectedHash,
    ulong ActualHash,
    string? Reason);

/// <summary>
/// Captures and replays harness runs.
/// </summary>
/// <remarks>
/// <para>
/// Capture runs the scenario and turns the result into a <see cref="HarnessReplayRecord"/>. Play re-runs the
/// same scenario and compares the recorded configuration, command log, and per-tick hashes. A configuration or
/// log mismatch fails before any tick is simulated, so a changed scenario is reported as a scenario change
/// rather than as a mysterious divergence at tick zero. A hash mismatch names the diverging tick and both
/// hashes, which is what a cross-OS corpus failure must report.
/// </para>
/// <para>
/// A replay is a verification operation: it never mutates the record and never shares a world with the run
/// that produced it.
/// </para>
/// </remarks>
public static class HarnessReplay
{
    /// <summary>Runs a scenario and captures its replay record.</summary>
    /// <param name="scenario">The scenario to run.</param>
    /// <returns>The record of the run.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scenario"/> is <see langword="null"/>.</exception>
    public static HarnessReplayRecord Capture(HarnessScenario scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);

        var result = scenario.Run();

        return new HarnessReplayRecord(
            scenario.Content.Revision,
            scenario.WorldSeed,
            scenario.Zone,
            scenario.Rate,
            scenario.StartTick,
            scenario.TickCount,
            scenario.GroundItemDespawnTicks,
            scenario.PartyIdSeed,
            scenario.TradeIdSeed,
            HarnessSchemaHashes.Capture(scenario.Content),
            scenario.CommandLog,
            result.TickHashes);
    }

    /// <summary>Replays a scenario and compares it against a record.</summary>
    /// <param name="scenario">The scenario to re-run.</param>
    /// <param name="record">The record to compare against.</param>
    /// <returns>The replay outcome.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static HarnessReplayResult Play(HarnessScenario scenario, HarnessReplayRecord record)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentNullException.ThrowIfNull(record);

        var mismatch = CompareConfiguration(scenario, record);
        if (mismatch is not null)
        {
            return new HarnessReplayResult(false, -1, 0, 0, mismatch);
        }

        var result = scenario.Run();
        var expected = record.TickHashes;

        if (expected.Length != result.Ticks.Length)
        {
            return new HarnessReplayResult(
                false,
                -1,
                0,
                0,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The record holds {expected.Length} tick hash(es) but the replay produced {result.Ticks.Length}."));
        }

        for (var index = 0; index < expected.Length; index++)
        {
            var actual = result.TickHashes[index];

            if (actual != expected[index])
            {
                var tick = record.StartTick.Value + index;

                return new HarnessReplayResult(
                    false,
                    tick,
                    expected[index],
                    actual,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The replay diverged at tick {tick}: the record expects state hash 0x{expected[index]:x16} but the replay produced 0x{actual:x16}."));
            }
        }

        return new HarnessReplayResult(true, -1, 0, 0, null);
    }

    /// <summary>Compares a scenario's configuration and command log against a record.</summary>
    private static string? CompareConfiguration(HarnessScenario scenario, HarnessReplayRecord record)
    {
        if (!scenario.Content.Revision.Equals(record.ContentRevision))
        {
            return "The scenario content revision differs from the record.";
        }

        if (scenario.WorldSeed != record.WorldSeed)
        {
            return "The scenario world seed differs from the record.";
        }

        if (!scenario.Zone.Equals(record.Zone))
        {
            return "The scenario zone differs from the record.";
        }

        if (scenario.Rate.Hertz != record.Rate.Hertz)
        {
            return "The scenario tick rate differs from the record.";
        }

        if (scenario.StartTick != record.StartTick || scenario.TickCount != record.TickCount)
        {
            return "The scenario tick window differs from the record.";
        }

        if (scenario.GroundItemDespawnTicks != record.GroundItemDespawnTicks)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"The scenario expires ground stacks after {scenario.GroundItemDespawnTicks} tick(s) but the record uses {record.GroundItemDespawnTicks}.");
        }

        if (scenario.PartyIdSeed != record.PartyIdSeed)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"The scenario seeds party identities at {scenario.PartyIdSeed} but the record uses {record.PartyIdSeed}.");
        }

        if (scenario.TradeIdSeed != record.TradeIdSeed)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"The scenario seeds trade identities at {scenario.TradeIdSeed} but the record uses {record.TradeIdSeed}.");
        }

        if (scenario.TickCount != record.TickHashes.Length)
        {
            return "The record tick count and its hash count disagree.";
        }

        if (!HarnessSchemaHashes.Capture(scenario.Content).Combined.Equals(record.SchemaHashes.Combined))
        {
            return "The scenario schema identity differs from the record.";
        }

        if (scenario.CommandLog.Length != record.CommandLog.Length)
        {
            return "The scenario action log length differs from the record.";
        }

        for (var index = 0; index < scenario.CommandLog.Length; index++)
        {
            if (!string.Equals(scenario.CommandLog[index], record.CommandLog[index], StringComparison.Ordinal))
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"The scenario action log differs from the record at line {index}: '{scenario.CommandLog[index]}'.");
            }
        }

        return null;
    }
}
