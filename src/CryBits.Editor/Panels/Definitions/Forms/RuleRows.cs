using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>The kinds of condition a row of the condition list can hold.</summary>
internal enum ConditionKind
{
    Level,
    Class,
    Stat,
    HealthOrMana,
    HasItem,
    Wears,
    FreeBagSlots,
    Quest,
    Variable,
    OnMap,
    PartySize,
    Chance,
    Formula,
    HasStatus,

    /// <summary>A nested group or a module condition; kept exactly as authored.</summary>
    Other,
}

/// <summary>The kinds of effect a row of the effect list can hold.</summary>
internal enum EffectKind
{
    ChangeVital,
    Heal,
    Damage,
    Drain,
    FullRestore,
    Revive,
    GiveItem,
    TakeItem,
    GiveExperience,
    GiveStatPoints,
    Warp,
    SetRespawn,
    SetVariable,
    ApplyStatus,
    RemoveStatus,
    ChangeClass,
    ResetStats,
    LearnSpell,
    LearnRecipe,
    Dash,
    ShowEffect,

    /// <summary>A module effect; kept exactly as authored.</summary>
    Other,
}

/// <summary>One editable condition.</summary>
internal sealed record ConditionRow
{
    public ConditionKind Kind { get; init; }

    public bool Not { get; init; }

    public ComparisonOperator Compare { get; init; } = ComparisonOperator.GreaterOrEqual;

    public long Value { get; init; } = 1;

    public string Text { get; init; } = string.Empty;

    public VariableScope Scope { get; init; }

    public VitalKind Vital { get; init; }

    public ContentId<ItemDefinition>? Item { get; init; }

    public ContentId<ClassDefinition>? Class { get; init; }

    public ContentId<QuestDefinition>? Quest { get; init; }

    public QuestState State { get; init; }

    public MapId? Map { get; init; }

    public StatusCategory StatusCategory { get; init; }

    public string Message { get; init; } = string.Empty;

    public bool Hidden { get; init; }

    /// <summary>The authored condition, so data the grid does not show survives an edit.</summary>
    public Condition? Original { get; init; }

    public static ImmutableArray<ConditionRow> From(ImmutableArray<Condition> conditions) =>
        conditions.IsDefaultOrEmpty ? [] : [.. conditions.Select(From)];

    public static ImmutableArray<Condition> Build(IEnumerable<ConditionRow> rows)
    {
        var built = rows.Select(Build).ToImmutableArray();
        // Records compare arrays by reference, so an empty list must be the shared empty array.
        return built.IsEmpty ? [] : built;
    }

    private static ConditionRow From(Condition condition)
    {
        var not = condition is NoneCondition { Conditions.Length: 1 };
        var inner = not ? ((NoneCondition)condition).Conditions[0] : condition;
        var row = new ConditionRow
        {
            Original = condition,
            Not = not,
            Message = condition.FailureMessage ?? string.Empty,
            Hidden = condition.Hidden,
        };
        return inner switch
        {
            LevelCondition c => row with { Kind = ConditionKind.Level, Compare = c.Operator, Value = c.Value },
            ClassCondition c => row with { Kind = ConditionKind.Class, Class = c.ClassId },
            StatCondition c => row with
            {
                Kind = ConditionKind.Stat,
                Text = c.StatKey,
                Compare = c.Operator,
                Value = c.Value,
            },
            VitalPercentCondition c => row with
            {
                Kind = ConditionKind.HealthOrMana,
                Vital = c.Vital,
                Compare = c.Operator,
                Value = c.Percent,
            },
            HasItemCondition c => row with { Kind = ConditionKind.HasItem, Item = c.Item, Value = c.Amount },
            ItemEquippedCondition c => row with { Kind = ConditionKind.Wears, Item = c.Item },
            FreeBagSlotsCondition c => row with { Kind = ConditionKind.FreeBagSlots, Value = c.Slots },
            QuestStateCondition c => row with { Kind = ConditionKind.Quest, Quest = c.Quest, State = c.State },
            VariableCondition c => row with
            {
                Kind = ConditionKind.Variable,
                Text = c.Key,
                Scope = c.Scope,
                Compare = c.Operator,
                Value = c.Value,
            },
            MapCondition c => row with { Kind = ConditionKind.OnMap, Map = c.Map },
            PartySizeCondition c => row with { Kind = ConditionKind.PartySize, Compare = c.Operator, Value = c.Size },
            ChanceCondition c => row with { Kind = ConditionKind.Chance, Value = c.Percent },
            FormulaCondition c => row with { Kind = ConditionKind.Formula, Text = c.Expression },
            HasStatusCondition c => row with
            {
                Kind = ConditionKind.HasStatus,
                Text = c.Status,
                Value = c.MinStacks,
                StatusCategory = c.Category,
            },
            _ => new ConditionRow { Original = condition, Kind = ConditionKind.Other },
        };
    }

    private static Condition Build(ConditionRow row)
    {
        if (row is { Kind: ConditionKind.Other, Original: { } kept })
        {
            return kept;
        }

        var number = (int)Math.Clamp(row.Value, int.MinValue, int.MaxValue);
        var original = row.Original is NoneCondition { Conditions.Length: 1 } wrapped
            ? wrapped.Conditions[0]
            : row.Original;
        Condition condition = row.Kind switch
        {
            ConditionKind.Class => new ClassCondition(row.Class ?? default),
            ConditionKind.Stat => new StatCondition(row.Text.Trim(), number, row.Compare),
            ConditionKind.HealthOrMana => new VitalPercentCondition(row.Vital, number, row.Compare),
            ConditionKind.HasItem => new HasItemCondition(row.Item ?? default, number),
            ConditionKind.Wears => new ItemEquippedCondition(row.Item ?? default),
            ConditionKind.FreeBagSlots => new FreeBagSlotsCondition(number),
            ConditionKind.Quest => new QuestStateCondition(row.Quest ?? default, row.State),
            ConditionKind.Variable => new VariableCondition(
                row.Text.Trim(),
                row.Scope,
                row.Compare,
                row.Value,
                (original as VariableCondition)?.OtherKey,
                (original as VariableCondition)?.OtherScope
            ),
            ConditionKind.OnMap => new MapCondition(row.Map ?? default),
            ConditionKind.PartySize => new PartySizeCondition(number, row.Compare),
            ConditionKind.Chance => new ChanceCondition(number),
            ConditionKind.Formula => new FormulaCondition(row.Text.Trim()),
            ConditionKind.HasStatus => new HasStatusCondition(row.Text.Trim(), Math.Max(1, number), row.StatusCategory),
            _ => new LevelCondition(number, row.Compare),
        };
        var message = string.IsNullOrWhiteSpace(row.Message) ? null : row.Message;
        return row.Not
            ? new NoneCondition([condition]) { FailureMessage = message, Hidden = row.Hidden }
            : condition with
            {
                FailureMessage = message,
                Hidden = row.Hidden,
            };
    }
}

/// <summary>One editable effect.</summary>
internal sealed record EffectRow
{
    public EffectKind Kind { get; init; }

    public VitalKind Vital { get; init; }

    public long Amount { get; init; }

    public string Formula { get; init; } = string.Empty;

    public ContentId<ClassDefinition>? Class { get; init; }

    public ContentId<ItemDefinition>? Item { get; init; }

    public ContentId<DamageTypeDefinition>? DamageType { get; init; }

    public MapId? Map { get; init; }

    public ContentId<VisualEffectDefinition>? Visual { get; init; }

    public ContentId<RecipeDefinition>? Recipe { get; init; }

    public int X { get; init; }

    public int Y { get; init; }

    public string Name { get; init; } = string.Empty;

    public StatusCategory StatusCategory { get; init; }

    public VariableScope Scope { get; init; }

    public VariableOperation Operation { get; init; }

    public long Max { get; init; }

    public int Percent { get; init; } = 100;

    public EffectTarget Target { get; init; }

    public int Radius { get; init; }

    public int Chance { get; init; } = 100;

    public ImmutableArray<ConditionRow> Conditions { get; init; } = [];

    /// <summary>The authored effect, so data the grid does not show survives an edit.</summary>
    public Effect? Original { get; init; }

    public static ImmutableArray<EffectRow> From(ImmutableArray<Effect> effects) =>
        effects.IsDefaultOrEmpty ? [] : [.. effects.Select(From)];

    public static ImmutableArray<Effect> Build(IEnumerable<EffectRow> rows)
    {
        var built = rows.Select(Build).ToImmutableArray();
        // Records compare arrays by reference, so an empty list must be the shared empty array.
        return built.IsEmpty ? [] : built;
    }

    private static EffectRow From(Effect effect)
    {
        var row = new EffectRow
        {
            Original = effect,
            Formula = effect.AmountFormula ?? string.Empty,
            Target = effect.Target,
            Radius = effect.AreaRadiusTiles,
            Chance = effect.ChancePercent,
            Conditions = ConditionRow.From(effect.Conditions),
        };
        return effect switch
        {
            ChangeVitalEffect e => row with { Kind = EffectKind.ChangeVital, Vital = e.Vital, Amount = e.Amount },
            HealEffect e => row with { Kind = EffectKind.Heal, Amount = e.Amount },
            DamageEffect e => row with { Kind = EffectKind.Damage, Amount = e.Amount, DamageType = e.DamageType },
            DrainEffect e => row with { Kind = EffectKind.Drain, Amount = e.Amount, Percent = e.HealPercent },
            FullRestoreEffect => row with { Kind = EffectKind.FullRestore },
            ReviveEffect e => row with { Kind = EffectKind.Revive, Percent = e.HpPercent },
            GiveItemEffect e => row with { Kind = EffectKind.GiveItem, Item = e.Item, Amount = e.Amount },
            TakeItemEffect e => row with { Kind = EffectKind.TakeItem, Item = e.Item, Amount = e.Amount },
            GiveExperienceEffect e => row with { Kind = EffectKind.GiveExperience, Amount = e.Amount },
            GiveStatPointsEffect e => row with { Kind = EffectKind.GiveStatPoints, Amount = e.Amount },
            ChangeClassEffect e => row with { Kind = EffectKind.ChangeClass, Class = e.ClassId },
            ResetStatsEffect => row with { Kind = EffectKind.ResetStats },
            WarpEffect e => row with { Kind = EffectKind.Warp, Map = e.Map, X = e.Position.X, Y = e.Position.Y },
            SetRespawnEffect e => row with
            {
                Kind = EffectKind.SetRespawn,
                Map = e.Map,
                X = e.Position.X,
                Y = e.Position.Y,
            },
            SetVariableEffect e => row with
            {
                Kind = EffectKind.SetVariable,
                Name = e.Key,
                Scope = e.Scope,
                Operation = e.Operation,
                Amount = e.Value,
                Max = e.MaxValue,
            },
            ApplyStatusEffect e => row with
            {
                Kind = EffectKind.ApplyStatus,
                Name = e.Status,
                Amount = e.DurationTicks,
            },
            RemoveStatusEffect e => row with
            {
                Kind = EffectKind.RemoveStatus,
                Name = e.Status,
                StatusCategory = e.Category,
            },
            LearnSpellEffect e => row with { Kind = EffectKind.LearnSpell, Name = e.Spell },
            LearnRecipeEffect e => row with { Kind = EffectKind.LearnRecipe, Recipe = e.Recipe },
            DashEffect e => row with { Kind = EffectKind.Dash, Amount = e.Tiles },
            PlayVisualEffect e => row with { Kind = EffectKind.ShowEffect, Visual = e.Visual },
            _ => new EffectRow { Original = effect, Kind = EffectKind.Other },
        };
    }

    private static Effect Build(EffectRow row)
    {
        if (row is { Kind: EffectKind.Other, Original: { } kept })
        {
            return kept;
        }

        var amount = (int)Math.Clamp(row.Amount, int.MinValue, int.MaxValue);
        Effect effect = row.Kind switch
        {
            EffectKind.Heal => new HealEffect(amount),
            EffectKind.Damage => new DamageEffect(amount) { DamageType = row.DamageType },
            EffectKind.Drain => new DrainEffect(amount, row.Percent),
            EffectKind.FullRestore => new FullRestoreEffect(),
            EffectKind.Revive => new ReviveEffect(row.Percent),
            EffectKind.GiveItem => new GiveItemEffect(row.Item ?? default, amount),
            EffectKind.TakeItem => new TakeItemEffect(row.Item ?? default, amount),
            EffectKind.GiveExperience => new GiveExperienceEffect(amount),
            EffectKind.GiveStatPoints => new GiveStatPointsEffect(amount),
            EffectKind.ChangeClass => new ChangeClassEffect(row.Class ?? default),
            EffectKind.ResetStats => new ResetStatsEffect(),
            EffectKind.Warp => new WarpEffect(row.Map ?? default, new(row.X, row.Y)),
            EffectKind.SetRespawn => new SetRespawnEffect(row.Map ?? default, new(row.X, row.Y)),
            EffectKind.SetVariable => new SetVariableEffect(
                row.Name.Trim(),
                row.Scope,
                row.Operation,
                row.Amount,
                row.Max
            ),
            EffectKind.ApplyStatus => new ApplyStatusEffect(row.Name.Trim(), amount),
            EffectKind.RemoveStatus => new RemoveStatusEffect(row.Name.Trim(), row.StatusCategory),
            EffectKind.LearnSpell => new LearnSpellEffect(row.Name.Trim()),
            EffectKind.LearnRecipe => new LearnRecipeEffect(row.Recipe ?? default),
            EffectKind.Dash => new DashEffect(amount),
            EffectKind.ShowEffect => new PlayVisualEffect(row.Visual ?? default),
            _ => new ChangeVitalEffect(row.Vital, amount),
        };
        return effect with
        {
            Target = row.Target,
            // The radius means something only for an area; a new row carries one so picking an area just works.
            AreaRadiusTiles = row.Target is EffectTarget.AreaEnemies or EffectTarget.AreaAllies or EffectTarget.AreaAll
                ? row.Radius
                : 0,
            ChancePercent = row.Chance,
            AmountFormula = string.IsNullOrWhiteSpace(row.Formula) ? null : row.Formula.Trim(),
            Conditions = ConditionRow.Build(row.Conditions),
        };
    }
}
