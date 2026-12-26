using System.Text.Json.Serialization;

namespace CryBits.Content.Rules;

/// <summary>
/// Integer vital regeneration tunables.
/// </summary>
/// <remarks>A <see langword="default"/> instance is invalid; use the constructor.</remarks>
public readonly record struct VitalsRules
{
    /// <summary>Creates vital regeneration rules.</summary>
    /// <param name="regenIntervalTicks">
    /// The number of ticks between regeneration passes. Zero disables regeneration.
    /// </param>
    /// <param name="hpPerRegen">The hit points restored per pass. Must not be negative.</param>
    /// <param name="mpPerRegen">The magic points restored per pass. Must not be negative.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is outside its allowed range.</exception>
    [JsonConstructor]
    public VitalsRules(int regenIntervalTicks, int hpPerRegen, int mpPerRegen)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(regenIntervalTicks);
        ArgumentOutOfRangeException.ThrowIfNegative(hpPerRegen);
        ArgumentOutOfRangeException.ThrowIfNegative(mpPerRegen);

        RegenIntervalTicks = regenIntervalTicks;
        HpPerRegen = hpPerRegen;
        MpPerRegen = mpPerRegen;
    }

    /// <summary>The number of ticks between regeneration passes, or zero when disabled.</summary>
    public int RegenIntervalTicks { get; }

    /// <summary>The hit points restored per regeneration pass.</summary>
    public int HpPerRegen { get; }

    /// <summary>The magic points restored per regeneration pass.</summary>
    public int MpPerRegen { get; }
}
