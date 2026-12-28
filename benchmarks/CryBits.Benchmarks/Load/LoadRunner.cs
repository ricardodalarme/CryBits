using System.Diagnostics;

namespace CryBits.Benchmarks.Load;

/// <summary>Runs the headless-client load matrix over the composed production server tick.</summary>
internal static class LoadRunner
{
    /// <summary>The default matrix of load scenarios.</summary>
    /// <returns>The 50, 200, and 500 player spread and clustered scenarios.</returns>
    internal static IReadOnlyList<LoadScenario> DefaultScenarios()
    {
        var scenarios = new List<LoadScenario>(6);
        foreach (var players in new[] { 50, 200, 500 })
        {
            var ticks = players >= 500 ? 60 : 120;
            scenarios.Add(new LoadScenario(players, Clustered: false, WarmupTicks: 45, MeasuredTicks: ticks));
            scenarios.Add(new LoadScenario(players, Clustered: true, WarmupTicks: 45, MeasuredTicks: ticks));
        }

        return scenarios;
    }

    /// <summary>Runs one scenario against the production tick host.</summary>
    /// <param name="scenario">The scenario to run.</param>
    /// <returns>The measured result.</returns>
    internal static async Task<LoadResult> RunAsync(LoadScenario scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);

        var world = await LoadWorld.CreateAsync(scenario).ConfigureAwait(false);
        await using (world.ConfigureAwait(false))
        {
            for (var tick = 0; tick < scenario.WarmupTicks; tick++)
            {
                world.QueueMoves();
                world.ExecuteTick();
                world.Acknowledge();
            }

            var measuredTimes = new double[scenario.MeasuredTicks];
            long totalAllocated = 0;
            long totalSnapshotBytes = 0;
            long totalSnapshots = 0;

            for (var sample = 0; sample < scenario.MeasuredTicks; sample++)
            {
                world.QueueMoves();
                world.ResetCounters();

                var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                var started = Stopwatch.GetTimestamp();
                world.ExecuteTick();
                var finished = Stopwatch.GetTimestamp();
                var allocatedAfter = GC.GetAllocatedBytesForCurrentThread();

                measuredTimes[sample] = (finished - started) * 1000.0 / Stopwatch.Frequency;
                totalAllocated += allocatedAfter - allocatedBefore;
                totalSnapshotBytes += world.SnapshotBytes;
                totalSnapshots += world.SnapshotCount;

                world.Acknowledge();
            }

            var flushWatch = Stopwatch.StartNew();
            var flushed = await world.Host.FlushPersistenceAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            flushWatch.Stop();
            if (!flushed)
            {
                throw new InvalidOperationException("The in-memory persistence worker did not flush in time.");
            }

            Array.Sort(measuredTimes);
            var players = scenario.Players;
            var measured = scenario.MeasuredTicks;

            return new LoadResult(
                scenario,
                Percentile(measuredTimes, 0.50),
                Percentile(measuredTimes, 0.95),
                Percentile(measuredTimes, 0.99),
                measuredTimes[^1],
                (double)totalAllocated / measured,
                (double)totalSnapshotBytes / players / measured,
                (double)totalSnapshots / players / measured,
                flushWatch.Elapsed.TotalMilliseconds,
                world.SavesSubmitted
            );
        }
    }

    private static double Percentile(double[] sorted, double quantile)
    {
        if (sorted.Length == 0)
        {
            return 0;
        }

        var rank = (int)Math.Ceiling(quantile * sorted.Length) - 1;
        return sorted[Math.Clamp(rank, 0, sorted.Length - 1)];
    }
}
