namespace CryBits.Content.Definitions;

/// <summary>
/// One timed vital change applied by a consumable.
/// </summary>
/// <param name="Vital">The vital pool the effect targets.</param>
/// <param name="Amount">The signed amount restored or drained.</param>
/// <param name="DurationTicks">
/// The number of simulation ticks the effect lasts. Zero applies the whole amount immediately.
/// </param>
public readonly record struct PotionEffect(VitalKind Vital, int Amount, int DurationTicks);
