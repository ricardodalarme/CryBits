using System.Text.Json.Serialization;

namespace CryBits.Content.Rules;

/// <summary>
/// Integer movement tunables used by the deterministic movement kernel.
/// </summary>
/// <remarks>
/// Speeds are expressed in world units per simulation tick, where one tile edge is
/// <see cref="CryBits.Core.Math.WorldUnits.PerTile"/> units. A <see langword="default"/> instance is
/// invalid; use the constructor.
/// </remarks>
public readonly record struct MovementRules
{
    /// <summary>Creates movement rules.</summary>
    /// <param name="walkUnitsPerTick">The walking speed in world units per tick. Must be positive.</param>
    /// <param name="runUnitsPerTick">
    /// The running speed in world units per tick. Must be at least <paramref name="walkUnitsPerTick"/>.
    /// </param>
    /// <param name="diagonalCostNumerator">The numerator of the diagonal cost ratio. Must be positive.</param>
    /// <param name="diagonalCostDenominator">The denominator of the diagonal cost ratio. Must be positive.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is outside its allowed range.</exception>
    [JsonConstructor]
    public MovementRules(
        int walkUnitsPerTick,
        int runUnitsPerTick,
        int diagonalCostNumerator,
        int diagonalCostDenominator)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(walkUnitsPerTick);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(runUnitsPerTick);
        ArgumentOutOfRangeException.ThrowIfLessThan(runUnitsPerTick, walkUnitsPerTick);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(diagonalCostNumerator);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(diagonalCostDenominator);

        WalkUnitsPerTick = walkUnitsPerTick;
        RunUnitsPerTick = runUnitsPerTick;
        DiagonalCostNumerator = diagonalCostNumerator;
        DiagonalCostDenominator = diagonalCostDenominator;
    }

    /// <summary>The walking speed in world units per tick.</summary>
    public int WalkUnitsPerTick { get; }

    /// <summary>The running speed in world units per tick.</summary>
    public int RunUnitsPerTick { get; }

    /// <summary>The numerator of the diagonal cost ratio.</summary>
    public int DiagonalCostNumerator { get; }

    /// <summary>The denominator of the diagonal cost ratio.</summary>
    public int DiagonalCostDenominator { get; }
}
