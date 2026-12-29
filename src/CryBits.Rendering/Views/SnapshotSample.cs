namespace CryBits.Rendering.Views;

/// <summary>
/// One authoritative sample of a replicated value, tagged with the tick it belongs to.
/// </summary>
/// <typeparam name="T">The replicated view value.</typeparam>
/// <param name="Tick">The simulation tick of the sample.</param>
/// <param name="Sequence">The snapshot sequence that produced the sample.</param>
/// <param name="Value">The sampled value.</param>
public readonly record struct SnapshotSample<T>(ulong Tick, uint Sequence, T Value)
{
    /// <summary>Returns a copy of the sample with a different value.</summary>
    /// <param name="value">The replacement value.</param>
    /// <returns>The same sample identity with <paramref name="value"/>.</returns>
    public SnapshotSample<T> WithValue(T value) => new(Tick, Sequence, value);
}
