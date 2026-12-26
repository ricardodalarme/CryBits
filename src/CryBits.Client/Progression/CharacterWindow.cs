using CryBits.Client.Inventory;
using CryBits.Client.Screens;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Content.Definitions;
using CryBits.Rendering.Views;
using System.Globalization;

namespace CryBits.Client.Progression;

/// <summary>The character's attributes and stats, and spending stat points.</summary>
public sealed class CharacterWindow(ScreenContext context) : ClientWindow(context)
{
    /// <summary>The list name of the content-defined stats.</summary>
    public const string CharacterStatsList = "character.stats";

    private readonly Dictionary<string, int> _pendingCustomStats = new(StringComparer.Ordinal);

    // Class, level and experience are shown here and on the HUD, so they are a part of their own.
    private readonly CharacterGrowth _growth = context.Shared(static c => new CharacterGrowth(c));

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Panel;

    /// <inheritdoc />
    public override InputAction ToggleAction => InputAction.Character;

    /// <inheritdoc />
    public override void Bind(InterfaceBindings b)
    {
        b.Flags["window.character"] = () => IsOpen;
        b.Actions["rpg.toggle_character"] = () => IsOpen = !IsOpen;
        b.Actions["rpg.confirm_custom_stats"] = ConfirmCustomStats;
        b.Actions["rpg.undo_custom_stats"] = UndoCustomStats;
        b.Values["hud.character_button"] = () => Context.Texts.Local("ui.hud.character_button", "Character (C)");
        b.Values["ui.character.confirm_stats"] = () => Context.Texts.Local("ui.character.confirm_stats", "Confirm");
        b.Values["ui.character.undo_stats"] = () => Context.Texts.Local("ui.character.undo_stats", "Undo");
        b.Values["player.stat_points"] = () => Context.Texts.Format(
            "ui.hud.stat_points",
            "Stat points: {0}",
            AvailableStatPoints());
        b.Flags["player.can_spend"] = () => AvailableStatPoints() > 0;
        Stat(b, "strength", AttributeKind.Strength, p => p.Strength);
        Stat(b, "endurance", AttributeKind.Endurance, p => p.Endurance);
        Stat(b, "intelligence", AttributeKind.Intelligence, p => p.Intelligence);
        Stat(b, "agility", AttributeKind.Agility, p => p.Agility);
        Stat(b, "will", AttributeKind.Will, p => p.Will);
        b.Lists[CharacterStatsList] = CharacterStatRows;
    }

    private IReadOnlyList<ListEntry> CharacterStatRows()
    {
        var rows = new List<ListEntry>();
        var definitions = Context.Content.Definitions.Stats;
        if (Context.Self?.Progression is not { } progression || definitions.Count == 0)
        {
            return rows;
        }

        var values = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["strength"] = progression.Strength,
            ["endurance"] = progression.Endurance,
            ["intelligence"] = progression.Intelligence,
            ["agility"] = progression.Agility,
            ["will"] = progression.Will,
            ["level"] = progression.Level,
        };
        var all = definitions.All;
        var count = Math.Min(all.Length, StatValues.Capacity);
        for (var index = 0; index < count; index++)
        {
            values[all[index].Key] = progression.CustomStats.IsDefaultOrEmpty || index >= progression.CustomStats.Length
                ? 0
                : progression.CustomStats[index];
        }

        var ordered = new List<(StatDefinition Definition, int Index)>(count);
        for (var index = 0; index < count; index++)
        {
            ordered.Add((all[index], index));
        }

        ordered.Sort(static (left, right) =>
        {
            var result = left.Definition.SortOrder.CompareTo(right.Definition.SortOrder);
            return result != 0 ? result : left.Definition.Id.CompareTo(right.Definition.Id);
        });
        foreach (var (definition, index) in ordered)
        {
            int value;
            var sources = string.Empty;
            if (definition.IsDerived)
            {
                if (definition.Formula is not { } formula || !StatFormula.TryEvaluate(formula, values, out value))
                {
                    continue;
                }

                value = Math.Clamp(value, definition.Minimum, definition.Maximum);
                sources = Context.Texts.Format("ui.character.stat_formula", "formula {0}", formula);
            }
            else
            {
                value = values.TryGetValue(definition.Key, out var effective)
                    ? effective
                    : definition.StartingValue;
                var pending = _pendingCustomStats.GetValueOrDefault(definition.Key);
                value += pending;
                var totals = ModifierTotals(definition.Key, progression.Level);
                var withoutSpend = ApplyPercent(
                    ClampStat(definition.StartingValue + totals.Flat, definition.Minimum, definition.Maximum),
                    totals.Percent,
                    definition.Minimum,
                    definition.Maximum);
                var spent = value - withoutSpend;
                sources = Context.Texts.Format(
                    "ui.character.stat_sources",
                    "base {0}, spent {1}, flat {2}, percent {3}%, gear {4}, class {5}, level {6}",
                    definition.StartingValue,
                    spent,
                    totals.Flat,
                    PercentText(totals.Percent),
                    totals.GearFlat,
                    totals.ClassFlat,
                    totals.LevelFlat);
                var key = definition.Key;
                var canSpend = definition.Spendable
                    && !definition.IsDerived
                    && value < definition.Maximum
                    && AvailableStatPoints() > 0;
                rows.Add(new ListEntry(
                    Context.Texts.Format(
                        "ui.character.stat_row_with_sources",
                        "{0}: {1} ({2})",
                        Context.Texts.Text(definition.Name),
                        value,
                        sources),
                    canSpend ? () => StageCustomStat(key) : () => { }));
                continue;
            }

            rows.Add(new ListEntry(
                Context.Texts.Format(
                    "ui.character.stat_row_with_sources",
                    "{0}: {1} ({2})",
                    Context.Texts.Text(definition.Name),
                    value,
                    sources),
                () => { }));
        }

        return rows;
    }

    private int PendingCustomSpend()
    {
        var total = 0;
        foreach (var amount in _pendingCustomStats.Values)
        {
            total += amount;
        }

        return total;
    }

    private int AvailableStatPoints() => Math.Max(0, (Context.Self?.Progression?.StatPoints ?? 0) - PendingCustomSpend());

    private void StageCustomStat(string key)
    {
        if (AvailableStatPoints() <= 0)
        {
            return;
        }

        _pendingCustomStats.TryGetValue(key, out var current);
        _pendingCustomStats[key] = current + 1;
    }

    private void UndoCustomStats() => _pendingCustomStats.Clear();

    private void ConfirmCustomStats()
    {
        if (_pendingCustomStats.Count == 0)
        {
            return;
        }

        var pending = _pendingCustomStats
            .Where(static pair => pair.Value > 0)
            .ToArray();
        _pendingCustomStats.Clear();
        foreach (var (key, count) in pending)
        {
            for (var index = 0; index < count; index++)
            {
                var statKey = key;
                Context.Requests.Send(() => Context.Session.Commands.AllocateNamedStatAsync(statKey));
            }
        }
    }

    private (int Flat, int Percent, int GearFlat, int ClassFlat, int LevelFlat) ModifierTotals(
        string key,
        int level)
    {
        var flat = 0;
        var percent = 0;
        var gearFlat = 0;
        var classFlat = 0;
        var levelFlat = 0;
        var levels = Math.Max(0, level - 1);

        if (Context.Self?.Profile is { } profile
            && Context.Content.Definitions.Classes.TryGet(profile.Class, out var characterClass)
            && characterClass is not null)
        {
            foreach (var modifier in characterClass.Modifiers)
            {
                if (!string.Equals(AttributeKey(modifier.Kind), key, StringComparison.Ordinal))
                {
                    continue;
                }

                var amount = modifier.PerLevel ? modifier.Amount * levels : modifier.Amount;
                if (modifier.Percent)
                {
                    percent += amount;
                }
                else
                {
                    flat += amount;
                    classFlat += modifier.PerLevel ? 0 : amount;
                    levelFlat += modifier.PerLevel ? amount : 0;
                }
            }

            foreach (var modifier in characterClass.StatModifiers)
            {
                if (!string.Equals(modifier.StatKey, key, StringComparison.Ordinal))
                {
                    continue;
                }

                var amount = modifier.PerLevel ? modifier.Amount * levels : modifier.Amount;
                if (modifier.Percent)
                {
                    percent += amount;
                }
                else
                {
                    flat += amount;
                    classFlat += modifier.PerLevel ? 0 : amount;
                    levelFlat += modifier.PerLevel ? amount : 0;
                }
            }
        }

        if (Context.Self?.Equipment is { } equipment)
        {
            for (var index = 0; index < equipment.Slots.Length; index++)
            {
                var slot = equipment[index];
                if (slot.IsEmpty || !Context.Content.Definitions.Items.TryGet(slot.Item, out var item))
                {
                    continue;
                }

                foreach (var modifier in item.Modifiers)
                {
                    if (!string.Equals(AttributeKey(modifier.Kind), key, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var amount = modifier.PerLevel ? modifier.Amount * levels : modifier.Amount;
                    if (modifier.Percent)
                    {
                        percent += amount;
                    }
                    else
                    {
                        flat += amount;
                        gearFlat += amount;
                    }
                }

                foreach (var modifier in item.StatModifiers)
                {
                    if (!string.Equals(modifier.StatKey, key, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var amount = modifier.PerLevel ? modifier.Amount * levels : modifier.Amount;
                    if (modifier.Percent)
                    {
                        percent += amount;
                    }
                    else
                    {
                        flat += amount;
                        gearFlat += amount;
                    }
                }
            }
        }

        return (flat, percent, gearFlat, classFlat, levelFlat);
    }

    private static string AttributeKey(AttributeKind kind) => kind switch
    {
        AttributeKind.Strength => "strength",
        AttributeKind.Endurance => "endurance",
        AttributeKind.Intelligence => "intelligence",
        AttributeKind.Agility => "agility",
        AttributeKind.Will => "will",
        _ => kind.ToString().ToLowerInvariant(),
    };

    private static int ApplyPercent(int value, int perMille, int minimum, int maximum)
    {
        if (perMille == 0 || value == 0)
        {
            return ClampStat(value, minimum, maximum);
        }

        var scaled = (long)value * (1000L + perMille) / 1000;
        var clamped = Math.Clamp(scaled, int.MinValue, int.MaxValue);
        return ClampStat((int)clamped, minimum, maximum);
    }

    private static int ClampStat(int value, int minimum, int maximum) =>
        value < minimum ? minimum : value > maximum ? maximum : value;

    private static string PercentText(int perMille)
    {
        var whole = perMille / 10;
        var fraction = Math.Abs(perMille % 10);
        return fraction == 0
            ? whole.ToString(CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture, $"{whole}.{fraction}");
    }

    private void Stat(InterfaceBindings b, string name, AttributeKind kind, Func<ProgressionView, int> read)
    {
        b.Values["player." + name] = () => StatWithSources(name, kind, read);
        b.Actions["rpg.spend_" + name] = () => Context.Requests.Send(() => Context.Session.Commands.AllocateStatAsync(kind));
    }

    private string StatWithSources(string name, AttributeKind kind, Func<ProgressionView, int> read)
    {
        int value = Context.Self?.Progression is { } progression ? read(progression) : 0;
        var level = Context.Self?.Progression?.Level ?? 1;
        var totals = ModifierTotals(name, level);
        var baseStats = Context.Self?.Profile is { } profile
            && Context.Content.Definitions.Classes.TryGet(profile.Class, out var characterClass)
            && characterClass is not null
            ? kind switch
            {
                AttributeKind.Strength => characterClass.BaseStats.Strength,
                AttributeKind.Endurance => characterClass.BaseStats.Endurance,
                AttributeKind.Intelligence => characterClass.BaseStats.Intelligence,
                AttributeKind.Agility => characterClass.BaseStats.Agility,
                AttributeKind.Will => characterClass.BaseStats.Will,
                _ => 0,
            }
            : 0;
        return Context.Texts.Format(
            "ui.hud.stat_sources",
            "{0}: {1} (base {2}, flat {3}, percent {4}%)",
            ItemText.AttributeName(Context, kind),
            value,
            baseStats,
            totals.Flat,
            PercentText(totals.Percent));
    }
}
