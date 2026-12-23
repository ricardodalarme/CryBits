using System.Collections.Immutable;

namespace CryBits.Rendering.Views;

/// <summary>
/// The presentation view of an entity's content-defined vital pools.
/// </summary>
/// <remarks>
/// The pools are paired arrays in catalog order: the same index names the current and maximum values.
/// The view is replaced wholesale, never patched, so a content change cannot leave a stale maximum.
/// </remarks>
public sealed class CustomVitalsView
{
    private readonly ImmutableArray<int> _currents;
    private readonly ImmutableArray<int> _maximums;

    /// <summary>Creates a view from paired current and maximum values.</summary>
    /// <param name="currents">The current values, in catalog order.</param>
    /// <param name="maximums">The maximum values, in the same order.</param>
    /// <exception cref="ArgumentException">The arrays differ in length.</exception>
    public CustomVitalsView(ImmutableArray<int> currents, ImmutableArray<int> maximums)
    {
        if (currents.Length != maximums.Length)
        {
            throw new ArgumentException("The current and maximum vital arrays must have the same length.", nameof(maximums));
        }

        _currents = currents;
        _maximums = maximums;
    }

    /// <summary>The empty pool set.</summary>
    public static CustomVitalsView Empty { get; } =
        new(ImmutableArray<int>.Empty, ImmutableArray<int>.Empty);

    /// <summary>The current values, in catalog order.</summary>
    public ImmutableArray<int> Currents => _currents;

    /// <summary>The maximum values, in catalog order.</summary>
    public ImmutableArray<int> Maximums => _maximums;

    /// <summary>Gets one current value, or zero when the index is absent.</summary>
    /// <param name="index">The catalog index.</param>
    /// <returns>The current value.</returns>
    public int Current(int index) =>
        (uint)index < (uint)_currents.Length ? _currents[index] : 0;

    /// <summary>Gets one maximum value, or zero when the index is absent.</summary>
    /// <param name="index">The catalog index.</param>
    /// <returns>The maximum value.</returns>
    public int Maximum(int index) =>
        (uint)index < (uint)_maximums.Length ? _maximums[index] : 0;
}
