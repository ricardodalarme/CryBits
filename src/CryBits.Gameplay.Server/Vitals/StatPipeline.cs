using CryBits.Gameplay.Shared.Equipment;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;

namespace CryBits.Gameplay.Server.Vitals;

/// <summary>Where a stat change came from.</summary>
public enum StatChangeSource : byte
{
    /// <summary>The class's own passive modifiers.</summary>
    Class = 0,

    /// <summary>A per-level class modifier.</summary>
    Level = 1,

    /// <summary>An equipped item's modifier.</summary>
    Equipment = 2,

    /// <summary>A status effect's modifier.</summary>
    Status = 3,

    /// <summary>A passive ability's modifier.</summary>
    Passive = 4,

    /// <summary>A variable-driven modifier.</summary>
    Variable = 5,
}

/// <summary>One flat or percent change to a stat.</summary>
/// <param name="Source">Where the change came from.</param>
/// <param name="Key">The stat key, such as <c>luck</c> or <c>strength</c>.</param>
/// <param name="Amount">The flat change or the percent change in per mille.</param>
/// <param name="Percent">Whether <paramref name="Amount"/> is a percent change in per mille.</param>
public readonly record struct StatChange(
    StatChangeSource Source,
    string Key,
    int Amount,
    bool Percent);

/// <summary>The result of resolving a stat in the written order.</summary>
/// <param name="Base">The base value before any modifier.</param>
/// <param name="Flat">The sum of every flat modifier.</param>
/// <param name="PercentPerMille">The sum of every percent modifier in per mille.</param>
/// <param name="Value">The final value after the percent change and the limits.</param>
public readonly record struct ResolvedStat(
    int Base,
    int Flat,
    int PercentPerMille,
    int Value);

/// <summary>
/// Applies flat and percent stat changes in the one written order: base, flat, percent, limits.
/// </summary>
/// <remarks>
/// Every source contributes a flat change, a percent change in parts per thousand, or both. The
/// pipeline sums the flat changes, sums the percent changes, scales the flat result once, and clamps
/// it into the stat's limits. A maximum that shrinks therefore lowers the value and a maximum that
/// grows never raises it on its own.
/// </remarks>
public static class StatPipeline
{
    /// <summary>Collects the class and per-level changes of one class.</summary>
    /// <param name="target">The list the changes are appended to.</param>
    /// <param name="definition">The character's class, or <see langword="null"/> when missing.</param>
    /// <param name="level">The character level; per-level changes count levels above one.</param>
    public static void AddClassChanges(
        List<StatChange> target,
        ClassDefinition? definition,
        int level)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (definition is null)
        {
            return;
        }

        var levels = Math.Max(0, level - 1);
        foreach (var modifier in definition.Modifiers)
        {
            var source = modifier.PerLevel ? StatChangeSource.Level : StatChangeSource.Class;
            var amount = modifier.PerLevel
                ? DerivedVitals.SaturatingMultiply(modifier.Amount, levels)
                : modifier.Amount;
            target.Add(new StatChange(source, AttributeKey(modifier.Kind), amount, modifier.Percent));
        }

        foreach (var modifier in definition.StatModifiers)
        {
            var source = modifier.PerLevel ? StatChangeSource.Level : StatChangeSource.Class;
            var amount = modifier.PerLevel
                ? DerivedVitals.SaturatingMultiply(modifier.Amount, levels)
                : modifier.Amount;
            target.Add(new StatChange(source, modifier.StatKey, amount, modifier.Percent));
        }
    }

    /// <summary>Collects the changes of every equipped item.</summary>
    /// <param name="target">The list the changes are appended to.</param>
    /// <param name="content">The pinned content snapshot that resolves the equipped items.</param>
    /// <param name="equipment">The equipment to inspect.</param>
    /// <param name="level">The character level; per-level item changes count levels above one.</param>
    public static void AddEquipmentChanges(
        List<StatChange> target,
        ContentSnapshot content,
        in EquipmentState equipment,
        int level)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(content);

        var levels = Math.Max(0, level - 1);
        var slots = equipment.Slots;
        for (var slot = 0; slot < slots.Length; slot++)
        {
            var stack = slots[slot];
            if (stack.IsEmpty || !content.Definitions.Items.TryGet(stack.Item, out var item))
            {
                continue;
            }

            foreach (var modifier in item.Modifiers)
            {
                var source = modifier.PerLevel ? StatChangeSource.Level : StatChangeSource.Equipment;
                var amount = modifier.PerLevel
                    ? DerivedVitals.SaturatingMultiply(modifier.Amount, levels)
                    : modifier.Amount;
                target.Add(new StatChange(source, AttributeKey(modifier.Kind), amount, modifier.Percent));
            }

            foreach (var modifier in item.StatModifiers)
            {
                var source = modifier.PerLevel ? StatChangeSource.Level : StatChangeSource.Equipment;
                var amount = modifier.PerLevel
                    ? DerivedVitals.SaturatingMultiply(modifier.Amount, levels)
                    : modifier.Amount;
                target.Add(new StatChange(source, modifier.StatKey, amount, modifier.Percent));
            }
        }
    }

    /// <summary>Resolves one stat from its base value and every matching change.</summary>
    /// <param name="key">The stat key to match.</param>
    /// <param name="baseValue">The base value before modifiers.</param>
    /// <param name="changes">Every change from every source, or <see langword="null"/> for none.</param>
    /// <param name="minimum">The smallest value the stat may have.</param>
    /// <param name="maximum">The largest value the stat may have.</param>
    /// <returns>The resolved value with its flat and percent sums.</returns>
    public static ResolvedStat Resolve(
        string key,
        int baseValue,
        IReadOnlyList<StatChange>? changes,
        int minimum,
        int maximum)
    {
        var flat = 0;
        var percent = 0;
        if (changes is not null)
        {
            for (var index = 0; index < changes.Count; index++)
            {
                var change = changes[index];
                if (!string.Equals(change.Key, key, StringComparison.Ordinal))
                {
                    continue;
                }

                if (change.Percent)
                {
                    percent = DerivedVitals.SaturatingAdd(percent, change.Amount);
                }
                else
                {
                    flat = DerivedVitals.SaturatingAdd(flat, change.Amount);
                }
            }
        }

        return Resolve(baseValue, flat, percent, minimum, maximum);
    }

    /// <summary>Resolves one stat from already summed flat and percent changes.</summary>
    /// <param name="baseValue">The base value before modifiers.</param>
    /// <param name="flat">The summed flat changes.</param>
    /// <param name="percentPerMille">The summed percent changes in per mille.</param>
    /// <param name="minimum">The smallest value the stat may have.</param>
    /// <param name="maximum">The largest value the stat may have.</param>
    /// <returns>The resolved value.</returns>
    internal static ResolvedStat Resolve(
        int baseValue,
        int flat,
        int percentPerMille,
        int minimum,
        int maximum)
    {
        var flatValue = DerivedVitals.SaturatingAdd(baseValue, flat);
        var scaled = ApplyPercent(flatValue, percentPerMille);
        var value = Math.Clamp(scaled, minimum, maximum);
        return new ResolvedStat(baseValue, flat, percentPerMille, value);
    }

    /// <summary>Returns the stable key of one built-in attribute.</summary>
    /// <param name="kind">The attribute kind.</param>
    /// <returns>The lowercase key, such as <c>strength</c>.</returns>
    public static string AttributeKey(AttributeKind kind) => kind switch
    {
        AttributeKind.Strength => "strength",
        AttributeKind.Endurance => "endurance",
        AttributeKind.Intelligence => "intelligence",
        AttributeKind.Agility => "agility",
        AttributeKind.Will => "will",
        _ => kind.ToString().ToLowerInvariant(),
    };

    /// <summary>Applies a per-mille percent change to a flat value, saturating.</summary>
    private static int ApplyPercent(int flatValue, int perMille)
    {
        if (perMille == 0 || flatValue == 0)
        {
            return flatValue;
        }

        var product = (long)flatValue * (1000L + perMille);
        var result = product / 1000;
        if (result > int.MaxValue)
        {
            return int.MaxValue;
        }

        return result < int.MinValue ? int.MinValue : (int)result;
    }
}
