using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Rules;

namespace CryBits.Client.Progression;

/// <summary>
/// What a player is told about classes: which can be picked, how they grow, what a level needs and what
/// it brings. The character creation screen and the character window both read it.
/// </summary>
/// <param name="content">The game's content.</param>
/// <param name="local">The text of a key, or the given fallback.</param>
/// <param name="name">The text of a content key.</param>
public sealed class ClassSummary(
    ContentSnapshot content,
    Func<string, string, string> local,
    Func<LocalizationKey, string> name
)
{
    /// <summary>The classes a new character can be, in authored order. Locked ones are left out.</summary>
    /// <param name="content">The game's content.</param>
    public static IReadOnlyList<ClassDefinition> Playable(ContentSnapshot content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return [.. content.Definitions.Classes.Items.Where(static candidate => !candidate.Locked)];
    }

    /// <summary>The experience a character of a class needs in total to reach a level.</summary>
    /// <param name="characterClass">The class, or <see langword="null"/> for the game's rules.</param>
    /// <param name="level">The level.</param>
    public long ExperienceFor(ClassDefinition? characterClass, int level) =>
        ExperienceCurve.ExperienceForLevel(content.Rules.Progression, characterClass, level);

    /// <summary>What the class picker says about one class: description, pools, growth and promotions.</summary>
    /// <param name="characterClass">The class.</param>
    public string Describe(ClassDefinition characterClass)
    {
        ArgumentNullException.ThrowIfNull(characterClass);
        var lines = new List<string>();
        if (characterClass.Description is { } about)
        {
            lines.Add(name(about));
        }

        lines.Add(
            Format(
                "ui.characters.class_stats",
                "Health {0}   Mana {1}",
                characterClass.BaseVitals.MaxHp,
                characterClass.BaseVitals.MaxMp
            )
        );
        lines.Add(Growth(characterClass));
        foreach (var next in Promotions(characterClass))
        {
            lines.Add(
                Format("ui.class.promotion", "At level {0}: {1}", Math.Max(1, next.RequiredLevel), name(next.Name))
            );
        }

        return string.Join('\n', lines);
    }

    /// <summary>What each level of a class adds.</summary>
    /// <param name="characterClass">The class.</param>
    public string Growth(ClassDefinition characterClass)
    {
        ArgumentNullException.ThrowIfNull(characterClass);
        var parts = Gains(characterClass);
        return parts.Count == 0
            ? local("ui.class.no_growth", "No growth per level.")
            : Format("ui.class.growth", "Each level: {0}", string.Join(", ", parts));
    }

    /// <summary>The next level that brings a reward, or nothing when none is left.</summary>
    /// <param name="characterClass">The class.</param>
    /// <param name="level">The character's level.</param>
    public string NextReward(ClassDefinition characterClass, int level)
    {
        ArgumentNullException.ThrowIfNull(characterClass);
        var reward = characterClass
            .LevelRewards.Where(candidate => candidate.Level > level)
            .OrderBy(static candidate => candidate.Level)
            .FirstOrDefault();
        if (reward is null)
        {
            return string.Empty;
        }

        var parts = Rewards(reward);
        return parts.Count == 0
            ? string.Empty
            : Format("ui.class.next_reward", "At level {0}: {1}", reward.Level, string.Join(", ", parts));
    }

    /// <summary>What reaching a level brought, or nothing when it brought nothing to tell.</summary>
    /// <param name="characterClass">The class.</param>
    /// <param name="level">The level reached.</param>
    public string Gained(ClassDefinition characterClass, int level)
    {
        ArgumentNullException.ThrowIfNull(characterClass);
        var parts = Gains(characterClass);
        foreach (var reward in characterClass.LevelRewards.Where(candidate => candidate.Level == level))
        {
            parts.AddRange(Rewards(reward));
        }

        return parts.Count == 0 ? string.Empty : string.Join(", ", parts);
    }

    private IEnumerable<ClassDefinition> Promotions(ClassDefinition from) =>
        content.Definitions.Classes.Items.Where(candidate => candidate.ParentClass == from.Id);

    private List<string> Gains(ClassDefinition characterClass)
    {
        var parts = new List<string>();
        foreach (var modifier in characterClass.Modifiers)
        {
            if (modifier.PerLevel && !modifier.Percent)
            {
                parts.Add(Points(modifier.Amount, local("ui.attribute." + modifier.Kind, modifier.Kind.ToString())));
            }
        }

        foreach (var modifier in characterClass.StatModifiers)
        {
            if (
                modifier.PerLevel
                && !modifier.Percent
                && content.Definitions.Stats.Items.FirstOrDefault(s => s.Key == modifier.StatKey) is { } stat
            )
            {
                parts.Add(Points(modifier.Amount, name(stat.Name)));
            }
        }

        var statPoints = characterClass.StatPointsPerLevel ?? content.Rules.Progression.StatPointsPerLevel;
        if (statPoints > 0)
        {
            parts.Add(Format("ui.class.stat_points", "+{0} stat points", statPoints));
        }

        return parts;
    }

    private List<string> Rewards(LevelRewardDefinition reward)
    {
        var parts = new List<string>();
        if (reward.StatPoints > 0)
        {
            parts.Add(Format("ui.class.stat_points", "+{0} stat points", reward.StatPoints));
        }

        foreach (var effect in reward.Effects)
        {
            switch (effect)
            {
                case GiveItemEffect give when content.Definitions.Items.TryGet(give.Item, out var item):
                    parts.Add(Format("ui.class.reward_item", "{0}x {1}", give.Amount, name(item.Name)));
                    break;
                case GiveStatPointsEffect points:
                    parts.Add(Format("ui.class.stat_points", "+{0} stat points", points.Amount));
                    break;
                case FullRestoreEffect:
                    parts.Add(local("ui.class.reward_restore", "full recovery"));
                    break;
            }
        }

        return parts;
    }

    private static string Points(int amount, string what) =>
        string.Create(CultureInfo.InvariantCulture, $"{amount:+#;-#;0} {what}");

    private string Format(string key, string fallback, params object[] arguments) =>
        string.Format(CultureInfo.InvariantCulture, local(key, fallback), arguments);
}
