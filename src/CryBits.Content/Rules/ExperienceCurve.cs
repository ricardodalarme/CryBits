using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Formulas;

namespace CryBits.Content.Rules;

/// <summary>
/// Deterministic, integer-only experience threshold, level-difference scaling, and bonus calculations.
/// </summary>
/// <remarks>
/// Shared across simulation, client UI, content validation, and editor curve previews so every layer
/// agrees on the exact experience required for each level.
/// </remarks>
public static class ExperienceCurve
{
    /// <summary>
    /// Evaluates the accumulated experience threshold required to reach <paramref name="level"/>,
    /// honouring per-class tables and formulas before falling back to the global progression rules.
    /// </summary>
    /// <param name="rules">The game's global progression rules.</param>
    /// <param name="characterClass">The character's class, or <see langword="null"/> for global rules.</param>
    /// <param name="level">The target level. Level 1 or lower returns <c>0</c>.</param>
    /// <returns>The accumulated experience needed to reach <paramref name="level"/>.</returns>
    public static long ExperienceForLevel(in ProgressionRules rules, ClassDefinition? characterClass, int level)
    {
        if (level <= 1)
        {
            return 0;
        }

        if (characterClass is not null)
        {
            if (
                !characterClass.ExperienceTable.IsDefaultOrEmpty
                && TryFromTable(characterClass.ExperienceTable, level, out var classTableXp)
            )
            {
                return classTableXp;
            }

            if (
                !string.IsNullOrWhiteSpace(characterClass.ExperienceFormula)
                && TryFromFormula(characterClass.ExperienceFormula, level, rules.BaseExperience, out var classFormulaXp)
            )
            {
                return classFormulaXp;
            }
        }

        return ExperienceForLevel(in rules, level);
    }

    /// <summary>
    /// Evaluates the accumulated experience threshold required to reach <paramref name="level"/>
    /// using the global progression rules.
    /// </summary>
    /// <param name="rules">The game's global progression rules.</param>
    /// <param name="level">The target level. Level 1 or lower returns <c>0</c>.</param>
    /// <returns>The accumulated experience needed to reach <paramref name="level"/>.</returns>
    public static long ExperienceForLevel(in ProgressionRules rules, int level)
    {
        if (level <= 1)
        {
            return 0;
        }

        return Recurrence(rules.BaseExperience, rules.ExperienceGrowthPerMille, level);
    }

    /// <summary>
    /// Evaluates the default geometric recurrence:
    /// <c>threshold(1) = baseExperience</c>,
    /// <c>threshold(n + 1) = threshold(n) * (1000 + growthPerMille) / 1000</c>.
    /// </summary>
    /// <remarks>
    /// Level 2 therefore needs the base raised once, and each level drops the fraction of a point. A curve whose
    /// base gains less than a point from one growth would drop all of it and ask the same at every level, so
    /// that one alone carries the fractions from level to level.
    /// </remarks>
    /// <returns>The threshold, or <see cref="long.MaxValue"/> when it does not fit.</returns>
    public static long Recurrence(int baseExperience, int growthPerMille, int level)
    {
        if (growthPerMille > 0 && (long)baseExperience * growthPerMille < 1000)
        {
            return CarriedRecurrence(baseExperience, growthPerMille, level);
        }

        var required = (long)baseExperience;
        var factor = 1000L + growthPerMille;

        for (var current = 1; current < level; current++)
        {
            if (required > long.MaxValue / factor)
            {
                return long.MaxValue;
            }

            required = required * factor / 1000;
        }

        return required;
    }

    private static long CarriedRecurrence(int baseExperience, int growthPerMille, int level)
    {
        const long Scale = 1_000_000;
        var required = (Int128)baseExperience * Scale;
        var factor = 1000L + growthPerMille;

        for (var current = 1; current < level; current++)
        {
            required = required * factor / 1000;
            if (required / Scale >= long.MaxValue)
            {
                return long.MaxValue;
            }
        }

        return (long)(required / Scale);
    }

    /// <summary>
    /// Scales a base experience award by the level difference between the player and the defeated enemy.
    /// </summary>
    /// <param name="baseXp">The base experience reward.</param>
    /// <param name="playerLevel">The player's current level.</param>
    /// <param name="enemyLevel">The defeated enemy's level.</param>
    /// <param name="scalePercentPerLevel">
    /// Percentage adjustment per level difference (0 disables scaling). Positive enemy advantage boosts XP
    /// up to +100%; player advantage reduces XP down to a minimum of 10% (at least 1 XP when baseXp &gt; 0).
    /// </param>
    /// <returns>The scaled integer experience amount.</returns>
    public static long ScaleForLevelDifference(long baseXp, int playerLevel, int enemyLevel, int scalePercentPerLevel)
    {
        if (baseXp <= 0 || scalePercentPerLevel <= 0)
        {
            return Math.Max(0, baseXp);
        }

        var diff = (long)enemyLevel - playerLevel;
        var adjustment = Math.Clamp(diff * scalePercentPerLevel, -90L, 100L);
        var multiplier = 100L + adjustment;
        if (baseXp > long.MaxValue / multiplier)
        {
            return long.MaxValue;
        }

        var scaled = baseXp * multiplier / 100L;
        return scaled < 1 ? 1 : scaled;
    }

    /// <summary>
    /// Applies additive per-mille bonuses (global event bonus, party size bonus, and rested bonus)
    /// to an experience award using saturating integer arithmetic.
    /// </summary>
    /// <param name="baseXp">The base experience award.</param>
    /// <param name="globalBonusPerMille">Global time/event bonus in parts per thousand (e.g. 1000 = +100%).</param>
    /// <param name="partyMemberCount">Number of eligible party members sharing the kill (1 when solo).</param>
    /// <param name="partyBonusPerMemberPerMille">Bonus per additional party member in parts per thousand.</param>
    /// <param name="restedBonusPerMille">Rested bonus in parts per thousand when active.</param>
    /// <returns>The boosted integer experience amount.</returns>
    public static long ApplyBonuses(
        long baseXp,
        int globalBonusPerMille,
        int partyMemberCount,
        int partyBonusPerMemberPerMille,
        int restedBonusPerMille
    )
    {
        if (baseXp <= 0)
        {
            return 0;
        }

        var extraMembers = Math.Max(0, partyMemberCount - 1);
        var totalBonusPerMille =
            Math.Max(0, globalBonusPerMille)
            + ((long)extraMembers * Math.Max(0, partyBonusPerMemberPerMille))
            + Math.Max(0, restedBonusPerMille);

        if (totalBonusPerMille == 0)
        {
            return baseXp;
        }

        var factor = 1000L + totalBonusPerMille;
        if (baseXp > long.MaxValue / factor)
        {
            return long.MaxValue;
        }

        return baseXp * factor / 1000L;
    }

    private static bool TryFromTable(ImmutableArray<long> table, int level, out long required)
    {
        // Table index 0 is level 2, index k is level k + 2.
        var index = level - 2;
        if (index < 0)
        {
            required = 0;
            return true;
        }

        if (index < table.Length)
        {
            required = Math.Max(1, table[index]);
            return true;
        }

        // Beyond the end of the table, extrapolate from the last entry linearly by the last step.
        var last = table[^1];
        var step = table.Length >= 2 ? Math.Max(1, table[^1] - table[^2]) : Math.Max(1, last);
        var extraLevels = (long)(index - (table.Length - 1));
        if (extraLevels > (long.MaxValue - last) / step)
        {
            required = long.MaxValue;
            return true;
        }

        required = last + (extraLevels * step);
        return true;
    }

    private static bool TryFromFormula(string expression, int level, int baseExperience, out long required)
    {
        if (!Formula.TryParse(expression, out var formula, out _))
        {
            required = 0;
            return false;
        }

        var levelValue = (long)level;
        var baseValue = (long)baseExperience;
        var context = new FormulaContext(
            (name, out value) =>
            {
                if (name.SequenceEqual("level"))
                {
                    value = levelValue;
                    return true;
                }

                if (name.SequenceEqual("base"))
                {
                    value = baseValue;
                    return true;
                }

                value = 0;
                return false;
            }
        );

        var result = formula.Evaluate(in context).Value;
        required = result < 1 ? 1 : result;
        return true;
    }
}
