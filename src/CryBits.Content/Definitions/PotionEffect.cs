namespace CryBits.Content.Definitions;

/// <summary>
/// One timed vital change applied by a consumable.
/// </summary>
/// <remarks>
/// <para>
/// A negative <see cref="Amount"/> is valid and models a damage or drain effect applied by a harmful
/// potion. A negative <see cref="DurationTicks"/> is invalid because it has no meaning in the tick
/// scheduler.
/// </para>
/// <para>
/// <see cref="DurationTicks"/> zero applies the whole amount immediately.
/// </para>
/// </remarks>
public readonly record struct PotionEffect
{
    /// <summary>Creates a potion effect.</summary>
    /// <param name="vital">The vital pool the effect targets.</param>
    /// <param name="amount">The signed amount restored or drained. Negative values are allowed.</param>
    /// <param name="durationTicks">
    /// The number of simulation ticks the effect lasts. Zero applies the whole amount immediately.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="durationTicks"/> is negative.</exception>
    public PotionEffect(VitalKind vital, int amount, int durationTicks)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(durationTicks);

        Vital = vital;
        Amount = amount;
        DurationTicks = durationTicks;
    }

    /// <summary>The vital pool the effect targets.</summary>
    public VitalKind Vital { get; }

    /// <summary>The signed amount restored or drained.</summary>
    public int Amount { get; }

    /// <summary>
    /// The number of simulation ticks the effect lasts, or zero when the whole amount applies
    /// immediately.
    /// </summary>
    public int DurationTicks { get; }
}
