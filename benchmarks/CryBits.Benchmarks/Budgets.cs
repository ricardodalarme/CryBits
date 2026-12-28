namespace CryBits.Benchmarks;

/// <summary>The budgets <c>--check-budgets</c> enforces, one per load scenario.</summary>
/// <remarks>
/// Allocation and bandwidth are about 25% above the 2026-12-25 measurement and repeat within a few percent.
/// Timing ceilings are several times the measurement, because shared computers are noisy.
/// </remarks>
internal static class Budgets
{
    /// <summary>Gets the budget of one scenario.</summary>
    /// <param name="players">The player count.</param>
    /// <param name="clustered">Whether everyone stands in one place.</param>
    /// <returns>The budget.</returns>
    internal static Budget For(int players, bool clustered) =>
        (players, clustered) switch
        {
            (50, false) => new(235_000, 810, 100),
            (50, true) => new(285_000, 1_350, 100),
            (200, false) => new(975_000, 1_200, 150),
            (200, true) => new(1_400_000, 1_350, 500),
            (500, false) => new(2_700_000, 1_350, 250),
            (500, true) => new(5_000_000, 1_350, 600),
            _ => throw new ArgumentOutOfRangeException(nameof(players), players, "The scenario has no budget."),
        };
}

/// <summary>The limits of one load scenario.</summary>
/// <param name="AllocatedBytesPerTick">Managed bytes allocated by one tick.</param>
/// <param name="SnapshotBytesPerPlayerPerTick">Average snapshot bytes per player per tick.</param>
/// <param name="TickP99Ms">The tick time that only a large regression exceeds.</param>
internal readonly record struct Budget(
    double AllocatedBytesPerTick,
    double SnapshotBytesPerPlayerPerTick,
    double TickP99Ms
);
