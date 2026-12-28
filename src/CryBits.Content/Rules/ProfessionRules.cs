using CryBits.Content.Definitions;

namespace CryBits.Content.Rules;

/// <summary>The numbers of professions, shared by the server and what players are shown.</summary>
public static class ProfessionRules
{
    /// <summary>How many levels above what something needs it takes to teach nothing.</summary>
    public const int TooEasyLevels = 5;

    /// <summary>The total experience at which a level begins. Level 1 begins at zero.</summary>
    /// <param name="profession">The profession.</param>
    /// <param name="level">The level.</param>
    /// <returns>The experience.</returns>
    public static long ExperienceFor(ProfessionDefinition profession, int level)
    {
        ArgumentNullException.ThrowIfNull(profession);
        var steps = Math.Max(0L, Math.Min(level, ProfessionDefinition.HighestLevel) - 1);
        return Math.Max(1, profession.ExperienceStep) * steps * (steps + 1) / 2;
    }

    /// <summary>The level a total of experience stands for.</summary>
    /// <param name="profession">The profession.</param>
    /// <param name="experience">The total experience.</param>
    /// <returns>The level, from 1.</returns>
    public static int Level(ProfessionDefinition profession, long experience)
    {
        ArgumentNullException.ThrowIfNull(profession);
        var level = 1;
        while (
            level < Math.Min(profession.MaxLevel, ProfessionDefinition.HighestLevel)
            && experience >= ExperienceFor(profession, level + 1)
        )
        {
            level++;
        }

        return level;
    }

    /// <summary>What something teaches: the easier it is for the character, the less.</summary>
    /// <param name="experience">What it teaches someone who has only just reached what it needs.</param>
    /// <param name="level">The character's level.</param>
    /// <param name="needed">The level it needs.</param>
    /// <returns>The experience gained.</returns>
    public static int Gain(int experience, int level, int needed) =>
        (int)(
            (long)experience
            * Math.Clamp(TooEasyLevels - (level - Math.Max(1, needed)), 0, TooEasyLevels)
            / TooEasyLevels
        );
}
