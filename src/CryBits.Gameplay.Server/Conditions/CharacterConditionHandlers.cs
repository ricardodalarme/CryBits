using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Stats;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Vitals;

namespace CryBits.Gameplay.Server.Conditions;

internal sealed class LevelConditionHandler : IConditionHandler<LevelCondition>
{
    public bool Evaluate(in ConditionContext context, LevelCondition condition)
    {
        var level = context.World.Has<ProgressionState>(context.Actor)
            ? context.World.Read<ProgressionState>(context.Actor).Level
            : 1;
        return Condition.Compare(level, condition.Operator, condition.Value);
    }
}

internal sealed class ClassConditionHandler : IConditionHandler<ClassCondition>
{
    public bool Evaluate(in ConditionContext context, ClassCondition condition) =>
        context.World.Has<PlayerProfile>(context.Actor)
        && context.World.Read<PlayerProfile>(context.Actor).Class == condition.ClassId;
}

internal sealed class StatConditionHandler : IConditionHandler<StatCondition>
{
    public bool Evaluate(in ConditionContext context, StatCondition condition)
    {
        if (BuiltInConditionHandlers.GetCachedFormula(condition, condition.StatKey) is not { } formula)
        {
            return false;
        }

        var extra =
            context.Variables is not null && context.World.Entities.IsAlive(context.Actor)
                ? context.Variables.CreateFormulaResolver(context.World.Entities.Key(context.Actor))
                : null;
        var value = BuiltInConditionHandlers.Evaluate(in context, formula, extra);
        return Condition.Compare(value, condition.Operator, condition.Value);
    }
}

internal sealed class VitalPercentConditionHandler : IConditionHandler<VitalPercentCondition>
{
    public bool Evaluate(in ConditionContext context, VitalPercentCondition condition)
    {
        if (!context.World.Has<VitalPools>(context.Actor))
        {
            return false;
        }

        var vitals = context.World.Read<VitalPools>(context.Actor);
        var (current, max) = condition.Vital == VitalKind.Hp ? (vitals.Hp, vitals.MaxHp) : (vitals.Mp, vitals.MaxMp);
        var percent = max <= 0 ? 0L : current * 100L / max;
        return Condition.Compare(percent, condition.Operator, condition.Percent);
    }
}

internal sealed class HasStatusConditionHandler : IConditionHandler<HasStatusCondition>
{
    public bool Evaluate(in ConditionContext context, HasStatusCondition condition) =>
        StatusRules.HasStatus(
            context.Content,
            context.World,
            context.Actor,
            condition.Status,
            condition.MinStacks,
            condition.Category
        );
}
