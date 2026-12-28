using System.Globalization;

namespace CryBits.Benchmarks.Load;

/// <summary>Measured outcome of one load matrix entry.</summary>
/// <param name="Scenario">The scenario that produced the result.</param>
/// <param name="TickP50Ms">Median authoritative tick time.</param>
/// <param name="TickP95Ms">95th percentile authoritative tick time.</param>
/// <param name="TickP99Ms">99th percentile authoritative tick time.</param>
/// <param name="TickMaxMs">Slowest measured tick.</param>
/// <param name="AllocatedBytesPerTick">Managed bytes allocated on the tick thread per tick.</param>
/// <param name="SnapshotBytesPerPlayerPerTick">Average snapshot bytes sent per player per tick.</param>
/// <param name="SnapshotsPerPlayerPerTick">Average snapshots sent per player per tick.</param>
/// <param name="SaveFlushMs">Time to flush all pending character saves.</param>
/// <param name="SavesSubmitted">Character saves handed to the persistence worker.</param>
internal sealed record LoadResult(
    LoadScenario Scenario,
    double TickP50Ms,
    double TickP95Ms,
    double TickP99Ms,
    double TickMaxMs,
    double AllocatedBytesPerTick,
    double SnapshotBytesPerPlayerPerTick,
    double SnapshotsPerPlayerPerTick,
    double SaveFlushMs,
    long SavesSubmitted
)
{
    /// <summary>Renders the result as one Markdown table row.</summary>
    /// <returns>The row without a trailing newline.</returns>
    internal string ToMarkdownRow() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"| {Scenario.Players} | {Scenario.Layout} | {TickP50Ms:F2} | {TickP95Ms:F2} | {TickP99Ms:F2} | {TickMaxMs:F2} | {AllocatedBytesPerTick:F0} | {SnapshotBytesPerPlayerPerTick:F0} | {SnapshotsPerPlayerPerTick:F3} | {SaveFlushMs:F2} | {SavesSubmitted} |"
        );
}
