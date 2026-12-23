namespace CryBits.Content.Definitions;

/// <summary>The deterministic bounds that keep effect application and chains finite.</summary>
/// <remarks>
/// The item limit is checked by content validation and by the inventory system, so an item can never
/// consume and then stop halfway through its authored effect list. The runtime system applies the same
/// per-tick application bound to roots and follow-ups; the chain depth bounds recursion.
/// </remarks>
public static class EffectLimits
{
    /// <summary>The maximum number of effects one item definition may author.</summary>
    public const int MaxEffectsPerItem = 64;

    /// <summary>The maximum number of effect applications one tick may perform.</summary>
    public const int MaxApplicationsPerTick = 64;

    /// <summary>The maximum zero-based follow-up chain depth.</summary>
    public const int MaxChainDepth = 8;

    /// <summary>The maximum initial delay in simulation ticks (5 minutes at 20 Hz).</summary>
    public const int MaxDelayTicks = 6000;

    /// <summary>The maximum number of extra repeats after the first pulse.</summary>
    public const int MaxRepeatCount = 60;

    /// <summary>The maximum interval between repeats in simulation ticks (5 minutes at 20 Hz).</summary>
    public const int MaxRepeatIntervalTicks = 6000;
}
