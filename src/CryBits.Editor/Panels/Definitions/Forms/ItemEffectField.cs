using CryBits.Content.Definitions;
using System.Collections.Immutable;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>
/// Describes the editable effects field of an item definition for the generated item form.
/// </summary>
/// <remarks>
/// The form shows editable rows for the vital effects a game maker changes in the grid. Effects with no
/// row, such as item grants, warps and module effects, are preserved unchanged in their authored
/// position, so a save never drops or reorders data the form cannot edit.
/// </remarks>
internal static class ItemEffectField
{
    /// <summary>The stable field name of the item effects list.</summary>
    internal const string Name = "Effects";

    /// <summary>Builds the effects field descriptor for <see cref="ItemDefinition"/>.</summary>
    internal static DefinitionFieldSpec Create() => new()
    {
        Name = Name,
        DisplayName = "When used",
        Category = "Use",
        Description = "The effects applied when the item is consumed.",
        ValueType = typeof(ImmutableArray<Effect>),
        Kind = DefinitionFieldKind.List,
        ListRowType = typeof(ItemEffectRow),
        ListColumns =
        [
            new DefinitionListColumn
            {
                Name = "Vital",
                DisplayName = "Restores",
                ValueType = typeof(VitalKind),
                Kind = DefinitionFieldKind.Enum,
                Optional = false,
                Getter = static row => ((ItemEffectRow)row).Vital,
                Setter = static (row, value) => ((ItemEffectRow)row) with { Vital = (VitalKind)value! },
            },
            new DefinitionListColumn
            {
                Name = "Amount",
                DisplayName = "Amount",
                ValueType = typeof(int),
                Kind = DefinitionFieldKind.Integer,
                Optional = false,
                Getter = static row => ((ItemEffectRow)row).Amount,
                Setter = static (row, value) => ((ItemEffectRow)row) with { Amount = (int)value! },
            },
        ],
        Getter = static record => Rows(((ItemDefinition)record).Effects),
        Setter = static (record, value) =>
        {
            var item = (ItemDefinition)record;
            return item with { Effects = BuildEffects(item.Effects, RowsFromValue(value)) };
        },
    };

    private static IReadOnlyList<ItemEffectRow> Rows(ImmutableArray<Effect> effects)
    {
        var rows = new List<ItemEffectRow>();
        for (var index = 0; index < effects.Length; index++)
        {
            switch (effects[index])
            {
                case HealEffect heal:
                    rows.Add(new ItemEffectRow(heal, VitalKind.Hp, heal.Amount, index));
                    break;
                case DamageEffect damage:
                    rows.Add(new ItemEffectRow(damage, VitalKind.Hp, -damage.Amount, index));
                    break;
                case ChangeVitalEffect change:
                    rows.Add(new ItemEffectRow(change, change.Vital, change.Amount, index));
                    break;
            }
        }

        return rows;
    }

    private static IReadOnlyList<ItemEffectRow> RowsFromValue(object? value)
    {
        var rows = new List<ItemEffectRow>();
        if (value is System.Collections.IEnumerable enumerable and not string)
        {
            foreach (var row in enumerable)
            {
                if (row is ItemEffectRow effectRow)
                {
                    rows.Add(effectRow);
                }
            }
        }

        return rows;
    }

    private static ImmutableArray<Effect> BuildEffects(
        ImmutableArray<Effect> current,
        IReadOnlyList<ItemEffectRow> rows)
    {
        var effects = ImmutableArray.CreateBuilder<Effect>();
        var byOrder = new Dictionary<int, ItemEffectRow>();
        foreach (var row in rows)
        {
            if (row.Order >= 0)
            {
                byOrder.TryAdd(row.Order, row);
            }
        }

        var emitted = new HashSet<ItemEffectRow>();
        for (var index = 0; index < current.Length; index++)
        {
            var effect = current[index];
            if (effect is HealEffect or DamageEffect or ChangeVitalEffect)
            {
                if (byOrder.TryGetValue(index, out var row) && emitted.Add(row))
                {
                    effects.Add(BuildEffect(row));
                }

                continue;
            }

            effects.Add(effect);
        }

        foreach (var row in rows)
        {
            if (emitted.Add(row))
            {
                effects.Add(BuildEffect(row));
            }
        }

        return effects.ToImmutable();
    }

    private static Effect BuildEffect(ItemEffectRow row) => row.Original switch
    {
        HealEffect heal when row.Vital == VitalKind.Hp && row.Amount == heal.Amount => heal,
        DamageEffect damage when row.Vital == VitalKind.Hp && row.Amount == -damage.Amount => damage,
        ChangeVitalEffect change when row.Vital == change.Vital && row.Amount == change.Amount => change,
        _ => new ChangeVitalEffect(row.Vital, row.Amount),
    };
}

/// <summary>One generated-form row editing an item effect.</summary>
/// <param name="Original">The authored effect the row was loaded from, or <see langword="null"/> for a new row.</param>
/// <param name="Vital">The vital pool the row changes.</param>
/// <param name="Amount">The signed change the row applies.</param>
/// <param name="Order">The position of the authored effect in the item effect list, or -1 for a new row.</param>
internal sealed record ItemEffectRow(Effect? Original, VitalKind Vital, int Amount, int Order)
{
    /// <summary>Creates an empty row for a newly added effect.</summary>
    public ItemEffectRow()
        : this(null, VitalKind.Hp, 0, -1)
    {
    }
}
