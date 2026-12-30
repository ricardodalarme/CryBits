using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>
/// The condition and effect lists every editor form shares. A column shows only for the kinds that use it,
/// and the fields of each kind come from its record.
/// </summary>
internal static partial class RuleLists
{
    /// <summary>A column holding a list of conditions.</summary>
    internal static DefinitionListColumn Conditions(
        string name,
        string displayName,
        ContentVocabulary? vocabulary = null
    ) =>
        new()
        {
            Name = name,
            DisplayName = displayName,
            Kind = DefinitionFieldKind.List,
            ValueType = typeof(ImmutableArray<ConditionRow>),
            ListRowType = typeof(ConditionRow),
            NestedColumns = BuildConditionColumns(vocabulary ?? ContentVocabulary.BuiltIn),
        };

    /// <summary>A condition column of list rows that hold real conditions rather than editor rows.</summary>
    internal static DefinitionListColumn Conditions<TRow>(
        string name,
        string displayName,
        Func<TRow, ImmutableArray<Condition>> get,
        Func<TRow, ImmutableArray<Condition>, TRow> set,
        ContentVocabulary? vocabulary = null
    )
        where TRow : class =>
        Conditions(name, displayName, vocabulary) with
        {
            Getter = row => ConditionRow.From(get((TRow)row), vocabulary),
            Setter = (row, value) => set((TRow)row, ConditionRow.Build(Rows<ConditionRow>(value))),
        };

    /// <summary>A column holding a list of effects.</summary>
    internal static DefinitionListColumn Effects(
        string name,
        string displayName,
        ContentVocabulary? vocabulary = null
    ) =>
        new()
        {
            Name = name,
            DisplayName = displayName,
            Kind = DefinitionFieldKind.List,
            ValueType = typeof(ImmutableArray<EffectRow>),
            ListRowType = typeof(EffectRow),
            NestedColumns = BuildEffectColumns(vocabulary ?? ContentVocabulary.BuiltIn),
        };

    /// <summary>The generated form field that edits a definition's conditions.</summary>
    internal static DefinitionFieldSpec ConditionField<T>(
        string name,
        string displayName,
        string category,
        string description,
        Func<T, ImmutableArray<Condition>> get,
        Func<T, ImmutableArray<Condition>, T> set,
        ContentVocabulary? vocabulary = null
    )
        where T : class =>
        new()
        {
            Name = name,
            DisplayName = displayName,
            Category = category,
            Description = description,
            ValueType = typeof(ImmutableArray<ConditionRow>),
            Kind = DefinitionFieldKind.List,
            ListRowType = typeof(ConditionRow),
            ListColumns = BuildConditionColumns(vocabulary ?? ContentVocabulary.BuiltIn),
            Getter = record => ConditionRow.From(get((T)record), vocabulary),
            Setter = (record, value) => set((T)record, ConditionRow.Build(Rows<ConditionRow>(value))),
        };

    /// <summary>The generated form field that edits a definition's effects.</summary>
    internal static DefinitionFieldSpec EffectField<T>(
        string name,
        string displayName,
        string category,
        string description,
        Func<T, ImmutableArray<Effect>> get,
        Func<T, ImmutableArray<Effect>, T> set,
        ContentVocabulary? vocabulary = null
    )
        where T : class =>
        new()
        {
            Name = name,
            DisplayName = displayName,
            Category = category,
            Description = description,
            ValueType = typeof(ImmutableArray<EffectRow>),
            Kind = DefinitionFieldKind.List,
            ListRowType = typeof(EffectRow),
            ListColumns = BuildEffectColumns(vocabulary ?? ContentVocabulary.BuiltIn),
            Getter = record => EffectRow.From(get((T)record), vocabulary),
            Setter = (record, value) => set((T)record, EffectRow.Build(Rows<EffectRow>(value))),
        };

    private static IEnumerable<TRow> Rows<TRow>(object? value) =>
        value is System.Collections.IEnumerable rows ? rows.OfType<TRow>() : [];

    private static List<DefinitionListColumn> BuildConditionColumns(ContentVocabulary vocabulary) =>
        BuildRuleColumns<Condition>(vocabulary, "Check", typeof(LevelCondition), conditions: null);

    private static List<DefinitionListColumn> BuildEffectColumns(ContentVocabulary vocabulary) =>
        BuildRuleColumns<Effect>(vocabulary, "Effect", typeof(ChangeVitalEffect), BuildConditionColumns(vocabulary));

    // A null list of condition columns means the rules being built are conditions, so a group holds more of them.
    private static List<DefinitionListColumn> BuildRuleColumns<T>(
        ContentVocabulary vocabulary,
        string kindLabel,
        Type defaultKind,
        IReadOnlyList<DefinitionListColumn>? conditions
    )
    {
        var kinds = new List<RuleKindChoice>(
            vocabulary.Of<T>().Select(static entry => new RuleKindChoice(entry.Name, entry.Type))
        );
        if (kinds.Count == 0)
        {
            kinds.Add(RuleKindChoice.Unknown);
        }

        var options = kinds.Cast<object>().ToList();
        if (!options.Contains(RuleKindChoice.Unknown))
        {
            options.Add(RuleKindChoice.Unknown);
        }

        var defaultChoice = kinds.FirstOrDefault(choice => choice.Type == defaultKind) ?? kinds[0];
        var types = kinds.Where(static kind => kind.Type is not null).Select(static kind => kind.Type!).ToArray();
        var fields = RuleFields.DescribeMany(types);
        var columns = new List<DefinitionListColumn>
        {
            new()
            {
                Name = "Kind",
                DisplayName = kindLabel,
                Kind = DefinitionFieldKind.Enum,
                ValueType = typeof(RuleKindChoice),
                Options = options,
                DefaultValue = defaultChoice,
                Getter = row => row is RuleRow rule ? rule.Kind : RuleKindChoice.Unknown,
                Setter = (row, value) =>
                    row is RuleRow rule ? rule.WithKind(value as RuleKindChoice ?? RuleKindChoice.Unknown) : row,
            },
        };

        foreach (var field in Order(fields))
        {
            if (field.IsConditions)
            {
                columns.Add(ConditionsColumn(field, conditions ?? columns, isGroup: conditions is null));
                continue;
            }

            columns.Add(BuildRuleColumn(field));
        }

        columns.Add(Carried("Original", typeof(T)));
        return columns;
    }

    private static DefinitionListColumn ConditionsColumn(
        RuleField field,
        IReadOnlyList<DefinitionListColumn> nested,
        bool isGroup
    ) =>
        new()
        {
            Name = "Conditions",
            DisplayName = isGroup ? "Of these" : "Only when",
            Kind = DefinitionFieldKind.List,
            ValueType = typeof(ImmutableArray<ConditionRow>),
            ListRowType = typeof(ConditionRow),
            NestedColumns = nested,
            IsGroup = isGroup,
            VisibleFor = Visible(field),
            Getter = row =>
                row is RuleRow rule && rule.Get(field.Path) is { } value ? value : ImmutableArray<ConditionRow>.Empty,
            Setter = (row, value) =>
                row is RuleRow rule ? rule.WithValue(field.Path, value ?? ImmutableArray<ConditionRow>.Empty) : row,
        };

    private static IEnumerable<RuleField> Order(IEnumerable<RuleField> fields)
    {
        string[] preferred =
        [
            "Vital",
            "Item",
            "ClassId",
            "DamageType",
            "Visual",
            "Map",
            "Position.X",
            "Position.Y",
            "Status",
            "Category",
            "Spell",
            "Recipe",
            "Key",
            "Scope",
            "Operation",
            "Value",
            "MaxValue",
            "Amount",
            "Tiles",
            "HpPercent",
            "HealPercent",
            "DurationTicks",
            "Conditions",
            "Target",
            "AreaRadiusTiles",
            "ChancePercent",
            "AmountFormula",
            "DelayTicks",
            "RepeatCount",
            "RepeatIntervalTicks",
            "Level",
            "ClassId",
            "Operator",
            "Stats",
            "Percent",
            "Slots",
            "Quest",
            "State",
            "Map",
            "StatKey",
            "Expression",
            "Status",
            "MinStacks",
            "Size",
            "OtherKey",
            "OtherScope",
        ];
        return fields
            .OrderBy(field => Array.IndexOf(preferred, field.Path) is var at && at < 0 ? preferred.Length : at)
            .ThenBy(static field => field.Path, StringComparer.Ordinal);
    }

    private static Func<object?, bool> Visible(RuleField field) =>
        kind => kind is RuleKindChoice { Type: { } type } && field.Owners.Contains(type);

    private static DefinitionListColumn BuildRuleColumn(RuleField field)
    {
        var declared = field.ValueType;
        var effective = Nullable.GetUnderlyingType(declared) ?? declared;
        var nullable = Nullable.GetUnderlyingType(declared) is not null;
        var column = new DefinitionListColumn
        {
            Name = field.Path,
            DisplayName = field.Label,
            VisibleFor = Visible(field),
            Getter = row => row is RuleRow rule ? rule.Get(field.Path) : null,
            Setter = (row, value) => row is RuleRow rule ? rule.WithValue(field.Path, value) : row,
        };
        if (effective == typeof(LocalizationKey))
        {
            return column with { Kind = DefinitionFieldKind.LocalizationText, ValueType = typeof(LocalizationKey) };
        }

        if (effective == typeof(string))
        {
            return column with { Kind = DefinitionFieldKind.Text, ValueType = typeof(string), Optional = true };
        }

        if (effective == typeof(bool))
        {
            return column with { Kind = DefinitionFieldKind.Boolean, ValueType = typeof(bool) };
        }

        if (effective == typeof(int) || effective == typeof(long))
        {
            return column with
            {
                Kind = effective == typeof(int) ? DefinitionFieldKind.Integer : DefinitionFieldKind.LongInteger,
                ValueType = effective,
                Minimum = field.Form is { Min: > int.MinValue } form
                    ? (int)Math.Clamp(form.Min, int.MinValue, int.MaxValue)
                    : null,
                Maximum = field.Form is { Max: < int.MaxValue } max
                    ? (int)Math.Clamp(max.Max, int.MinValue, int.MaxValue)
                    : null,
                DefaultValue = DefaultNumber(field, effective),
            };
        }

        if (effective.IsEnum)
        {
            return column with
            {
                Kind = nullable ? DefinitionFieldKind.Choice : DefinitionFieldKind.Enum,
                ValueType = declared,
                DefaultValue = DefaultEnum(field, effective),
            };
        }

        if (ReferenceTarget(effective) is { } reference)
        {
            var nullableType = typeof(Nullable<>).MakeGenericType(effective);
            return column with
            {
                Kind = DefinitionFieldKind.Reference,
                ValueType = nullableType,
                ReferenceKind = reference.Kind,
                ReferenceType = reference.Type,
                Assets = field.Form?.Asset ?? default,
                Optional = true,
            };
        }

        return column with
        {
            Kind = DefinitionFieldKind.Text,
            ValueType = typeof(string),
            Optional = true,
        };
    }

    private static object DefaultNumber(RuleField field, Type type)
    {
        if (field.Form?.Start is { } start)
        {
            return type == typeof(long)
                ? Convert.ToInt64(start, CultureInfo.InvariantCulture)
                : Convert.ToInt32(start, CultureInfo.InvariantCulture);
        }

        long value = field.Path switch
        {
            "Amount" => 1,
            "Value" => 1,
            "ChancePercent" => 100,
            "Percent" => 100,
            "HealPercent" => 100,
            "HpPercent" => 100,
            "DurationTicks" => 1,
            "Tiles" => 1,
            "Slots" => 1,
            "MinStacks" => 1,
            "Level" => 1,
            "Size" => 2,
            _ => 0,
        };
        return type == typeof(long) ? value : (int)value;
    }

    private static object DefaultEnum(RuleField field, Type type)
    {
        if (field.Form?.Start is { } start && start.GetType() == type)
        {
            return start;
        }

        if (field.Path == "Operator")
        {
            return ComparisonOperator.GreaterOrEqual;
        }

        return Activator.CreateInstance(type)!;
    }

    private static (DefinitionReferenceKind Kind, Type? Type)? ReferenceTarget(Type type)
    {
        if (type == typeof(AssetId))
        {
            return (DefinitionReferenceKind.Asset, null);
        }

        if (type == typeof(MapId))
        {
            return (DefinitionReferenceKind.Map, null);
        }

        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(ContentId<>))
        {
            return null;
        }

        var target = type.GetGenericArguments()[0];
        var kind = System.Enum.TryParse(
            target.Name.Replace("Definition", string.Empty, StringComparison.Ordinal),
            out DefinitionReferenceKind found
        )
            ? found
            : DefinitionReferenceKind.Definition;
        return (kind, target);
    }

    // Never shown: the authored value travels with its row when rows move or are removed.
    private static DefinitionListColumn Carried(string name, Type type) =>
        new()
        {
            Name = name,
            DisplayName = name,
            Kind = DefinitionFieldKind.Carried,
            ValueType = type,
            VisibleFor = static _ => false,
        };
}
