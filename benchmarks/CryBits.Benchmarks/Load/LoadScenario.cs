namespace CryBits.Benchmarks.Load;

/// <summary>One headless load matrix entry.</summary>
/// <param name="Players">The number of simulated player sessions.</param>
/// <param name="Clustered">Whether every player starts in one chunk instead of spread across the map.</param>
/// <param name="WarmupTicks">The number of unmeasured warmup ticks.</param>
/// <param name="MeasuredTicks">The number of measured ticks.</param>
internal sealed record LoadScenario(int Players, bool Clustered, int WarmupTicks, int MeasuredTicks)
{
    /// <summary>The layout label shown in the report.</summary>
    internal string Layout => Clustered ? "clustered" : "spread";
}
