using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Stats;

namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>
/// The stats a character of a class would have, in the game's order: base, flat changes, percent
/// changes, limits. Statuses and other things only a running game knows are left out.
/// </summary>
internal static class StatEstimate
{
    public static IReadOnlyDictionary<string, int> Of(
        ContentSnapshot content,
        ClassDefinition? hero,
        int level,
        IEnumerable<ItemDefinition> worn
    )
    {
        var flat = new Dictionary<string, long>(StringComparer.Ordinal);
        var percent = new Dictionary<string, long>(StringComparer.Ordinal);
        var levels = Math.Max(0, level - 1);
        var items = worn.ToArray();
        var changes = (hero?.Modifiers ?? [])
            .Concat(items.SelectMany(static item => item.Modifiers))
            .Select(static change => (Key: KeyOf(change.Kind), change.Amount, change.Percent, change.PerLevel))
            .Concat(
                (hero?.StatModifiers ?? [])
                    .Concat(items.SelectMany(static item => item.StatModifiers))
                    .Select(static change => (Key: change.StatKey, change.Amount, change.Percent, change.PerLevel))
            );
        foreach (var (key, amount, isPercent, perLevel) in changes)
        {
            var into = isPercent ? percent : flat;
            into[key] = into.GetValueOrDefault(key) + (perLevel ? (long)amount * levels : amount);
        }

        var values = new Dictionary<string, int>(StringComparer.Ordinal) { ["level"] = level };
        var start = hero?.BaseStats ?? StatBlock.Zero;
        Put("strength", start.Strength, 0, int.MaxValue);
        Put("endurance", start.Endurance, 0, int.MaxValue);
        Put("intelligence", start.Intelligence, 0, int.MaxValue);
        Put("agility", start.Agility, 0, int.MaxValue);
        Put("will", start.Will, 0, int.MaxValue);
        var all = content.Definitions.Stats.Items;
        foreach (var stat in all.Where(static stat => !stat.IsDerived))
        {
            Put(stat.Key, stat.StartingValue, stat.Minimum, stat.Maximum);
        }

        // A formula may need another derived stat, so pass until nothing more resolves.
        var left = all.Where(static stat => stat.IsDerived).ToList();
        for (var progress = true; progress; )
        {
            progress = false;
            foreach (var stat in left.ToArray())
            {
                if (stat.Formula is { } formula && StatFormula.TryEvaluate(formula, values, out var value))
                {
                    Put(stat.Key, value, stat.Minimum, stat.Maximum);
                    left.Remove(stat);
                    progress = true;
                }
            }
        }

        return values;

        void Put(string key, long baseValue, int minimum, int maximum)
        {
            var value = (baseValue + flat.GetValueOrDefault(key)) * (1000 + percent.GetValueOrDefault(key)) / 1000;
            values[key] = (int)Math.Clamp(value, minimum, maximum);
        }
    }

    // The game adds a point of health for each endurance and of mana for each intelligence.
    public static int MaxHp(ClassDefinition hero, IReadOnlyDictionary<string, int> values) =>
        Math.Max(0, hero.BaseVitals.MaxHp + values["endurance"]);

    public static int MaxMp(ClassDefinition hero, IReadOnlyDictionary<string, int> values) =>
        Math.Max(0, hero.BaseVitals.MaxMp + values["intelligence"]);

    private static string KeyOf(AttributeKind kind) => BuiltInStats.Keys[(int)kind];
}
