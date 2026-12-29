using System.Globalization;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Items;
using CryBits.Client.Screens;
using CryBits.Content.Definitions.Stats;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Rendering.Views;
using Gum.Wireframe;

namespace CryBits.Client.Progression;

/// <summary>The character's attributes, stats and worn items, and spending stat points.</summary>
public sealed class CharacterWindow : ClientWindow
{
    /// <summary>The list name of the content-defined stats.</summary>
    public const string CharacterStatsList = "character.stats";

    /// <summary>Creates the character window.</summary>
    /// <param name="context">What every window can see.</param>
    public CharacterWindow(ScreenContext context)
        : base(context)
    {
        // Class, level and experience are shown here and on the HUD, so they are a part of their own.
        _ = context.Shared(static c => new CharacterGrowth(c));
        _ = context.Shared(static c => new WornItems(c));
    }

    // Beside another item window only the worn items show, in the size the screen file gives this instance.
    private GraphicalUiElement? _window;
    private (float Width, float Height) _full;
    private (float Width, float Height)? _compact;

    private bool Beside =>
        Context.IsSet("window.shop") || Context.IsSet("window.bank") || Context.IsSet("window.trade");

    private bool SheetShown => _compact is null || !Beside;

    // Item squares, so the keyboard and gamepad reach the worn items.
    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Items;

    /// <inheritdoc />
    public override InputAction ToggleAction => InputAction.Character;

    /// <inheritdoc />
    public override void Shown(string screen, GumInterface ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        _window = null;
        _compact = null;
        if (
            screen != "Hud"
            || ui.ElementOrNull("CharacterWindow") is not { } window
            || ui.ElementOrNull("CharacterCompact") is not { } compact
        )
        {
            return;
        }

        _window = window;
        _full = (window.Width, window.Height);
        _compact = (compact.Width, compact.Height);
    }

    /// <inheritdoc />
    public override void BeginFrame()
    {
        if (_window is { } window && _compact is { } compact)
        {
            (window.Width, window.Height) = Beside ? compact : _full;
        }
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Flags["window.character"] = () => IsOpen;
        bindings.Actions["rpg.toggle_character"] = () => IsOpen = !IsOpen;
        bindings.Values["hud.character_button"] = () => Context.Texts.Local("ui.hud.character_button", "Character (C)");
        bindings.Values["player.stat_points"] = () =>
            Context.Texts.Format("ui.hud.stat_points", "Stat points: {0}", AvailableStatPoints());
        bindings.Flags["player.can_spend"] = () => SheetShown && AvailableStatPoints() > 0;
        bindings.Flags["character.sheet"] = () => SheetShown;
        Stat(bindings, "strength", AttributeKind.Strength, p => p.Strength);
        Stat(bindings, "endurance", AttributeKind.Endurance, p => p.Endurance);
        Stat(bindings, "intelligence", AttributeKind.Intelligence, p => p.Intelligence);
        Stat(bindings, "agility", AttributeKind.Agility, p => p.Agility);
        Stat(bindings, "will", AttributeKind.Will, p => p.Will);
        bindings.Lists[CharacterStatsList] = CharacterStatRows;
    }

    private List<ListEntry> CharacterStatRows()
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
            values[all[index].Key] =
                progression.CustomStats.IsDefaultOrEmpty || index >= progression.CustomStats.Length
                    ? 0
                    : progression.CustomStats[index];
        }

        var ordered = new List<(StatDefinition Definition, int Index)>(count);
        for (var index = 0; index < count; index++)
        {
            ordered.Add((all[index], index));
        }

        ordered.Sort(
            static (left, right) =>
            {
                var result = left.Definition.SortOrder.CompareTo(right.Definition.SortOrder);
                return result != 0 ? result : left.Definition.Id.CompareTo(right.Definition.Id);
            }
        );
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
                value = values.TryGetValue(definition.Key, out var effective) ? effective : definition.StartingValue;
                var totals = ModifierTotals(definition.Key, progression.Level);
                var withoutSpend = ApplyPercent(
                    ClampStat(definition.StartingValue + totals.Flat, definition.Minimum, definition.Maximum),
                    totals.Percent,
                    definition.Minimum,
                    definition.Maximum
                );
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
                    totals.LevelFlat
                );
                var key = definition.Key;
                var canSpend =
                    definition.Spendable
                    && !definition.IsDerived
                    && value < definition.Maximum
                    && AvailableStatPoints() > 0;
                var row = Context.Texts.Format(
                    "ui.character.stat_row_with_sources",
                    "{0}: {1} ({2})",
                    Context.Texts.Text(definition.Name),
                    value,
                    sources
                );
                rows.Add(new ListEntry(canSpend ? "+ " + row : row, canSpend ? () => Spend(key) : () => { }));
                continue;
            }

            rows.Add(
                new ListEntry(
                    Context.Texts.Format(
                        "ui.character.stat_row_with_sources",
                        "{0}: {1} ({2})",
                        Context.Texts.Text(definition.Name),
                        value,
                        sources
                    ),
                    () => { }
                )
            );
        }

        return rows;
    }

    private int AvailableStatPoints() => Math.Max(0, Context.Self?.Progression?.StatPoints ?? 0);

    // The server spends one point per request and refuses once none is left, so a fast second press is safe.
    private void Spend(string statKey) =>
        Context.Requests.Send(() => new ProgressionSender(Context.Session.Commands).AllocateNamedStatAsync(statKey));

    private (int Flat, int Percent, int GearFlat, int ClassFlat, int LevelFlat) ModifierTotals(string key, int level)
    {
        var flat = 0;
        var percent = 0;
        var gearFlat = 0;
        var classFlat = 0;
        var levelFlat = 0;
        var levels = Math.Max(0, level - 1);

        if (
            Context.Self?.Profile is { } profile
            && Context.Content.Definitions.Classes.TryGet(profile.Class, out var characterClass)
            && characterClass is not null
        )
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

    private static string AttributeKey(AttributeKind kind) =>
        kind switch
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

        var scaled = value * (1000L + perMille) / 1000;
        var clamped = Math.Clamp(scaled, int.MinValue, int.MaxValue);
        return ClampStat((int)clamped, minimum, maximum);
    }

    private static int ClampStat(int value, int minimum, int maximum) =>
        value < minimum ? minimum
        : value > maximum ? maximum
        : value;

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
        b.Actions["rpg.spend_" + name] = () =>
            Context.Requests.Send(() => new ProgressionSender(Context.Session.Commands).AllocateStatAsync(kind));
    }

    private string StatWithSources(string name, AttributeKind kind, Func<ProgressionView, int> read)
    {
        var value = Context.Self?.Progression is { } progression ? read(progression) : 0;
        var level = Context.Self?.Progression?.Level ?? 1;
        var totals = ModifierTotals(name, level);
        var baseStats =
            Context.Self?.Profile is { } profile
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
            PercentText(totals.Percent)
        );
    }
}
