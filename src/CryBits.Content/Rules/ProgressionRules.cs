namespace CryBits.Content.Rules;

/// <summary>
/// Integer character progression tunables.
/// </summary>
/// <remarks>A <see langword="default"/> instance is invalid; use the constructor.</remarks>
public readonly record struct ProgressionRules
{
    /// <summary>Creates progression rules.</summary>
    /// <param name="baseExperience">The experience required to reach the second level. Must be positive.</param>
    /// <param name="experienceGrowthPerMille">
    /// The per-level experience growth in parts per thousand. Must not be negative.
    /// </param>
    /// <param name="maxLevel">The highest reachable level. Must be positive.</param>
    /// <param name="statPointsPerLevel">The attribute points granted per level. Must not be negative.</param>
    /// <param name="partySharePercent">The percentage of experience shared with the party, from 0 to 100.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is outside its allowed range.</exception>
    public ProgressionRules(
        int baseExperience,
        int experienceGrowthPerMille,
        int maxLevel,
        int statPointsPerLevel,
        int partySharePercent)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(baseExperience);
        ArgumentOutOfRangeException.ThrowIfNegative(experienceGrowthPerMille);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLevel);
        ArgumentOutOfRangeException.ThrowIfNegative(statPointsPerLevel);
        ArgumentOutOfRangeException.ThrowIfNegative(partySharePercent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(partySharePercent, 100);

        BaseExperience = baseExperience;
        ExperienceGrowthPerMille = experienceGrowthPerMille;
        MaxLevel = maxLevel;
        StatPointsPerLevel = statPointsPerLevel;
        PartySharePercent = partySharePercent;
    }

    /// <summary>The experience required to reach the second level.</summary>
    public int BaseExperience { get; }

    /// <summary>The per-level experience growth in parts per thousand.</summary>
    public int ExperienceGrowthPerMille { get; }

    /// <summary>The highest reachable level.</summary>
    public int MaxLevel { get; }

    /// <summary>The attribute points granted per level.</summary>
    public int StatPointsPerLevel { get; }

    /// <summary>The percentage of experience shared with the party.</summary>
    public int PartySharePercent { get; }
}
