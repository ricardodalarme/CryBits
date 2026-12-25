using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>
/// The condition and effect lists every editor form shares. A column shows only for the kinds that use it.
/// </summary>
internal static class RuleLists
{
    private static readonly IReadOnlyList<DefinitionListColumn> ConditionColumns = BuildConditionColumns();

    /// <summary>A column holding a list of conditions.</summary>
    internal static DefinitionListColumn Conditions(string name, string displayName) => new()
    {
        Name = name,
        DisplayName = displayName,
        Kind = DefinitionFieldKind.List,
        ValueType = typeof(ImmutableArray<ConditionRow>),
        ListRowType = typeof(ConditionRow),
        NestedColumns = ConditionColumns,
    };

    /// <summary>A condition column of list rows that hold real conditions rather than editor rows.</summary>
    internal static DefinitionListColumn Conditions<TRow>(
        string name,
        string displayName,
        Func<TRow, ImmutableArray<Condition>> get,
        Func<TRow, ImmutableArray<Condition>, TRow> set)
        where TRow : class => Conditions(name, displayName) with
        {
            Getter = row => ConditionRow.From(get((TRow)row)),
            Setter = (row, value) => set((TRow)row, ConditionRow.Build(Rows<ConditionRow>(value))),
        };

    /// <summary>A column holding a list of effects.</summary>
    internal static DefinitionListColumn Effects(string name, string displayName) => new()
    {
        Name = name,
        DisplayName = displayName,
        Kind = DefinitionFieldKind.List,
        ValueType = typeof(ImmutableArray<EffectRow>),
        ListRowType = typeof(EffectRow),
        NestedColumns = BuildEffectColumns(),
    };

    /// <summary>The generated form field that edits a definition's conditions.</summary>
    internal static DefinitionFieldSpec ConditionField<T>(
        string name,
        string displayName,
        string category,
        string description,
        Func<T, ImmutableArray<Condition>> get,
        Func<T, ImmutableArray<Condition>, T> set)
        where T : class => new()
    {
        Name = name,
        DisplayName = displayName,
        Category = category,
        Description = description,
        ValueType = typeof(ImmutableArray<ConditionRow>),
        Kind = DefinitionFieldKind.List,
        ListRowType = typeof(ConditionRow),
        ListColumns = ConditionColumns,
        Getter = record => ConditionRow.From(get((T)record)),
        Setter = (record, value) => set((T)record, ConditionRow.Build(Rows<ConditionRow>(value))),
    };

    /// <summary>The generated form field that edits a definition's effects.</summary>
    internal static DefinitionFieldSpec EffectField<T>(
        string name,
        string displayName,
        string category,
        string description,
        Func<T, ImmutableArray<Effect>> get,
        Func<T, ImmutableArray<Effect>, T> set)
        where T : class => new()
    {
        Name = name,
        DisplayName = displayName,
        Category = category,
        Description = description,
        ValueType = typeof(ImmutableArray<EffectRow>),
        Kind = DefinitionFieldKind.List,
        ListRowType = typeof(EffectRow),
        ListColumns = BuildEffectColumns(),
        Getter = record => EffectRow.From(get((T)record)),
        Setter = (record, value) => set((T)record, EffectRow.Build(Rows<EffectRow>(value))),
    };

    private static IEnumerable<TRow> Rows<TRow>(object? value) =>
        value is System.Collections.IEnumerable rows ? rows.OfType<TRow>() : [];

    private static DefinitionListColumn[] BuildConditionColumns()
    {
        static Func<object?, bool> When(params ConditionKind[] kinds) =>
            kind => kind is ConditionKind k && kinds.Contains(k);

        return
        [
            Enum<ConditionKind>("Kind", "Check", null),
            Enum<VitalKind>("Vital", "Pool", When(ConditionKind.HealthOrMana)),
            Reference("Item", "Item", DefinitionReferenceKind.Item, typeof(ContentId<ItemDefinition>?),
                When(ConditionKind.HasItem, ConditionKind.Wears)),
            Reference("Class", "Class", DefinitionReferenceKind.Class, typeof(ContentId<ClassDefinition>?),
                When(ConditionKind.Class)),
            Reference("Quest", "Quest", DefinitionReferenceKind.Quest, typeof(ContentId<QuestDefinition>?),
                When(ConditionKind.Quest)),
            Enum<QuestState>("State", "Is", When(ConditionKind.Quest)),
            Reference("Map", "Map", DefinitionReferenceKind.Map, typeof(MapId?), When(ConditionKind.OnMap)),
            Text("Text", "Name or formula",
                When(ConditionKind.Stat, ConditionKind.Variable, ConditionKind.Formula, ConditionKind.HasStatus)),
            Enum<StatusCategory>("StatusCategory", "Status category", When(ConditionKind.HasStatus)),
            Enum<VariableScope>("Scope", "Belongs to", When(ConditionKind.Variable)),
            Enum<ComparisonOperator>("Compare", "Compare", When(
                ConditionKind.Level, ConditionKind.Stat, ConditionKind.HealthOrMana,
                ConditionKind.Variable, ConditionKind.PartySize)) with
            {
                DefaultValue = ComparisonOperator.GreaterOrEqual,
            },
            Number("Value", "Value", typeof(long), When(
                ConditionKind.Level, ConditionKind.Stat, ConditionKind.HealthOrMana, ConditionKind.HasItem,
                ConditionKind.FreeBagSlots, ConditionKind.Variable, ConditionKind.PartySize, ConditionKind.Chance,
                ConditionKind.HasStatus)) with { DefaultValue = 1L },
            Flag("Not", "Reverse (not)", kind => kind is not ConditionKind.Other),
            Text("Message", "Refusal text", kind => kind is not ConditionKind.Other),
            Flag("Hidden", "Hide the requirement", kind => kind is not ConditionKind.Other),
            Carried("Original", typeof(Condition)),
        ];
    }

    private static DefinitionListColumn[] BuildEffectColumns()
    {
        static Func<object?, bool> When(params EffectKind[] kinds) => kind => kind is EffectKind k && kinds.Contains(k);
        Func<object?, bool> authored = kind => kind is not EffectKind.Other;

        return
        [
            Enum<EffectKind>("Kind", "Effect", null),
            Enum<VitalKind>("Vital", "Pool", When(EffectKind.ChangeVital)),
            Reference("Item", "Item", DefinitionReferenceKind.Item, typeof(ContentId<ItemDefinition>?),
                When(EffectKind.GiveItem, EffectKind.TakeItem)),
            Reference("Class", "Class", DefinitionReferenceKind.Class, typeof(ContentId<ClassDefinition>?),
                When(EffectKind.ChangeClass)),
            Reference("DamageType", "Damage type", DefinitionReferenceKind.Definition,
                typeof(ContentId<DamageTypeDefinition>?), When(EffectKind.Damage)) with
            {
                ReferenceType = typeof(DamageTypeDefinition),
            },
            Reference("Visual", "Visual effect", DefinitionReferenceKind.Definition,
                typeof(ContentId<VisualEffectDefinition>?), When(EffectKind.ShowEffect)) with
            {
                ReferenceType = typeof(VisualEffectDefinition),
            },
            Reference("Map", "Map", DefinitionReferenceKind.Map, typeof(MapId?), When(EffectKind.Warp, EffectKind.SetRespawn)),
            Number("X", "Tile X", typeof(int), When(EffectKind.Warp, EffectKind.SetRespawn)),
            Number("Y", "Tile Y", typeof(int), When(EffectKind.Warp, EffectKind.SetRespawn)),
            Text("Name", "Name", When(
                EffectKind.SetVariable, EffectKind.ApplyStatus, EffectKind.RemoveStatus, EffectKind.LearnSpell)),
            Enum<StatusCategory>("StatusCategory", "Status category", When(EffectKind.RemoveStatus)),
            Enum<VariableScope>("Scope", "Belongs to", When(EffectKind.SetVariable)),
            Enum<VariableOperation>("Operation", "Change", When(EffectKind.SetVariable)),
            Number("Amount", "Amount", typeof(long), When(
                EffectKind.ChangeVital, EffectKind.Heal, EffectKind.Damage, EffectKind.Drain, EffectKind.GiveItem,
                EffectKind.TakeItem, EffectKind.GiveExperience, EffectKind.GiveStatPoints, EffectKind.SetVariable,
                EffectKind.ApplyStatus, EffectKind.Dash)) with { DefaultValue = 1L },
            Number("Max", "Highest (random)", typeof(long), When(EffectKind.SetVariable)),
            Text("Formula", "Amount formula", When(
                EffectKind.ChangeVital, EffectKind.Heal, EffectKind.Damage, EffectKind.Drain, EffectKind.GiveItem,
                EffectKind.TakeItem, EffectKind.GiveExperience, EffectKind.GiveStatPoints, EffectKind.SetVariable)),
            Number("Percent", "Percent", typeof(int), When(EffectKind.Drain, EffectKind.Revive)) with { DefaultValue = 100 },
            Enum<EffectTarget>("Target", "Applies to", authored),
            Number("Radius", "Area radius (tiles)", typeof(int), authored) with { Minimum = 0, DefaultValue = 1 },
            Number("Chance", "Chance %", typeof(int), authored) with { Minimum = 0, Maximum = 100, DefaultValue = 100 },
            Conditions("Conditions", "Only when") with { VisibleFor = authored },
            Carried("Original", typeof(Effect)),
        ];
    }

    private static DefinitionListColumn Enum<T>(string name, string display, Func<object?, bool>? visible) => new()
    {
        Name = name,
        DisplayName = display,
        Kind = DefinitionFieldKind.Enum,
        ValueType = typeof(T),
        Optional = false,
        VisibleFor = visible,
    };

    private static DefinitionListColumn Reference(
        string name,
        string display,
        DefinitionReferenceKind kind,
        Type type,
        Func<object?, bool> visible) => new()
    {
        Name = name,
        DisplayName = display,
        Kind = DefinitionFieldKind.Reference,
        ReferenceKind = kind,
        ValueType = type,
        VisibleFor = visible,
    };

    private static DefinitionListColumn Text(string name, string display, Func<object?, bool> visible) => new()
    {
        Name = name,
        DisplayName = display,
        VisibleFor = visible,
    };

    private static DefinitionListColumn Number(string name, string display, Type type, Func<object?, bool> visible) =>
        new()
        {
            Name = name,
            DisplayName = display,
            ValueType = type,
            Kind = type == typeof(long) ? DefinitionFieldKind.LongInteger : DefinitionFieldKind.Integer,
            VisibleFor = visible,
        };

    private static DefinitionListColumn Flag(string name, string display, Func<object?, bool> visible) => new()
    {
        Name = name,
        DisplayName = display,
        Kind = DefinitionFieldKind.Boolean,
        ValueType = typeof(bool),
        VisibleFor = visible,
    };

    // Never shown: the authored value travels with its row when rows move or are removed.
    private static DefinitionListColumn Carried(string name, Type type) => new()
    {
        Name = name,
        DisplayName = name,
        Kind = DefinitionFieldKind.Carried,
        ValueType = type,
        VisibleFor = static _ => false,
    };
}
