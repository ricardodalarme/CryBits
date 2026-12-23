namespace CryBits.Benchmarks;

/// <summary>The budgets <c>--check-budgets</c> enforces, one per load scenario.</summary>
/// <remarks>
/// Allocation and bandwidth are about 25% above the first measurement and repeat within a few percent.
/// Timing ceilings are several times the measurement, because shared computers are noisy.
/// </remarks>
internal static class Budgets
{
    /// <summary>Gets the budget of one scenario.</summary>
    /// <param name="players">The player count.</param>
    /// <param name="clustered">Whether everyone stands in one place.</param>
    /// <returns>The budget.</returns>
    internal static Budget For(int players, bool clustered) => (players, clustered) switch
    {
        (50, false) => new(310_000, 810, 100),
        (50, true) => new(610_000, 2_700, 100),
        (200, false) => new(1_400_000, 1_200, 150),
        (200, true) => new(7_700_000, 10_600, 500),
        (500, false) => new(5_400_000, 2_300, 250),
        (500, true) => new(45_000_000, 26_000, 2_000),
        _ => throw new ArgumentOutOfRangeException(nameof(players), players, "The scenario has no budget."),
    };
}

/// <summary>The limits of one load scenario.</summary>
/// <param name="AllocatedBytesPerTick">Managed bytes allocated by one tick.</param>
/// <param name="SnapshotBytesPerPlayerPerTick">Average snapshot bytes per player per tick.</param>
/// <param name="TickP99Ms">The tick time that only a large regression exceeds.</param>
internal readonly record struct Budget(double AllocatedBytesPerTick, double SnapshotBytesPerPlayerPerTick, double TickP99Ms);
