using System.Text.Json.Serialization;

namespace CryBits.Content.Rules;

/// <summary>
/// Integer character progression tunables.
/// </summary>
/// <remarks>
/// <para>
/// The experience curve is defined by the integer recurrence
/// <c>ExperienceToReachLevel(1) = BaseExperience</c> and
/// <c>ExperienceToReachLevel(n + 1) = ExperienceToReachLevel(n) * (1000 + ExperienceGrowthPerMille) / 1000</c>,
/// where the division truncates toward zero. It models the accumulated experience threshold of a
/// level: the threshold of the highest level is
/// <c>BaseExperience * (1 + ExperienceGrowthPerMille / 1000)^(MaxLevel - 1)</c> when the growth ratio
/// is exact. The constructor evaluates the recurrence with checked <see cref="long"/> arithmetic and
/// rejects a curve that overflows, so every level threshold is representable.
/// </para>
/// <para>
/// A <see langword="default"/> instance is invalid; use the constructor. Use
/// <see cref="GameRules.IsInitialized"/> to detect an uninitialized rule set.
/// </para>
/// </remarks>
public readonly record struct ProgressionRules
{
    /// <summary>The highest level this rule type accepts for its finite experience curve.</summary>
    /// <remarks>The bound keeps curve validation bounded and is far above any content level used by the game.</remarks>
    public const int MaxSupportedLevel = 1000;

    /// <summary>Creates progression rules.</summary>
    /// <param name="baseExperience">The experience threshold of level 1. Must be positive.</param>
    /// <param name="experienceGrowthPerMille">
    /// The per-level experience growth in parts per thousand. Must not be negative.
    /// </param>
    /// <param name="maxLevel">
    /// The highest reachable level. Must be between 1 and <see cref="MaxSupportedLevel"/>.
    /// </param>
    /// <param name="statPointsPerLevel">The attribute points granted per level. Must not be negative.</param>
    /// <param name="partySharePercent">
    /// The percentage of the killer's awarded experience distributed evenly among the eligible party
    /// members, including the killer. Must be between 0 and 100; 100 shares the whole award and 0
    /// disables party sharing.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A value is outside its allowed range, or the experience curve overflows <see cref="long"/>.
    /// </exception>
    [JsonConstructor]
    public ProgressionRules(
        int baseExperience,
        int experienceGrowthPerMille,
        int maxLevel,
        int statPointsPerLevel,
        int partySharePercent)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(baseExperience);
        ArgumentOutOfRangeException.ThrowIfNegative(experienceGrowthPerMille);

        if (maxLevel is < 1 or > MaxSupportedLevel)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxLevel),
                maxLevel,
                $"The maximum level must be between 1 and {MaxSupportedLevel}.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(statPointsPerLevel);

        if (partySharePercent is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(partySharePercent),
                partySharePercent,
                "The party share percentage must be between 0 and 100.");
        }

        BaseExperience = baseExperience;
        ExperienceGrowthPerMille = experienceGrowthPerMille;
        MaxLevel = maxLevel;
        StatPointsPerLevel = statPointsPerLevel;
        PartySharePercent = partySharePercent;
        ExperienceToReachMaxLevel = ComputeMaxLevelExperience(
            baseExperience,
            experienceGrowthPerMille,
            maxLevel,
            nameof(experienceGrowthPerMille));
    }

    /// <summary>The experience threshold of level 1.</summary>
    public int BaseExperience { get; }

    /// <summary>The per-level experience growth in parts per thousand.</summary>
    public int ExperienceGrowthPerMille { get; }

    /// <summary>The highest reachable level.</summary>
    public int MaxLevel { get; }

    /// <summary>The attribute points granted per level.</summary>
    public int StatPointsPerLevel { get; }

    /// <summary>
    /// The percentage of the killer's awarded experience distributed evenly among eligible party
    /// members, including the killer.
    /// </summary>
    /// <remarks>
    /// This is a share of one award, not a per-member multiplier: a percent of 100 gives every
    /// eligible member an equal part of the full award, while 0 disables sharing entirely.
    /// </remarks>
    public int PartySharePercent { get; }

    /// <summary>
    /// The percentage points of experience gained or lost for every level the defeated enemy is above or
    /// below the player. Zero turns level-difference scaling off.
    /// </summary>
    public int LevelDifferenceScalePercent { get; init; }

    /// <summary>A bonus applied to experience from kills in parts per thousand; 1000 doubles it (double-experience weekends).</summary>
    public int ExperienceBonusPerMille { get; init; }

    /// <summary>The extra experience per additional party member in parts per thousand; zero turns the party bonus off.</summary>
    public int PartyBonusPerMemberPerMille { get; init; }

    /// <summary>The experience threshold of <see cref="MaxLevel"/>, precomputed during construction.</summary>
    /// <remarks>This is the accumulated experience at the final level, not the amount for the last level-up.</remarks>
    public long ExperienceToReachMaxLevel { get; }

    /// <summary>Evaluates the checked experience recurrence up to <paramref name="maxLevel"/>.</summary>
    private static long ComputeMaxLevelExperience(
        int baseExperience,
        int growthPerMille,
        int maxLevel,
        string paramName)
    {
        var growthFactor = 1000L + growthPerMille;
        var required = (long)baseExperience;

        for (var level = 1; level < maxLevel; level++)
        {
            try
            {
                required = checked(required * growthFactor / 1000);
            }
            catch (OverflowException)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    growthPerMille,
                    "The experience curve overflows a 64-bit integer before the maximum level.");
            }
        }

        return required;
    }
}
