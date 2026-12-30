using CryBits.Content.Definitions;

namespace CryBits.Gameplay.Server.Conditions;

internal sealed class QuestStateConditionHandler : IConditionHandler<QuestStateCondition>
{
    public bool Evaluate(in ConditionContext context, QuestStateCondition condition) =>
        QuestRules.State(
            context.World,
            context.Content,
            context.Actor,
            condition.Quest,
            context.Variables,
            context.Parties,
            context.Tick,
            context.Day,
            context.QuestHistory
        ) == condition.State;
}

internal sealed class VariableConditionHandler : IConditionHandler<VariableCondition>
{
    public bool Evaluate(in ConditionContext context, VariableCondition condition)
    {
        var store = context.Variables;
        var owner =
            condition.Scope == VariableScope.World ? Guid.Empty : context.World.Entities.Key(context.Actor).Value;
        var left = store?.GetNumber(condition.Scope, owner, condition.Key) ?? 0L;
        long right;
        if (condition.OtherKey is not null)
        {
            var rightScope = condition.OtherScope ?? condition.Scope;
            var rightOwner =
                rightScope == VariableScope.World ? Guid.Empty : context.World.Entities.Key(context.Actor).Value;
            right = store?.GetNumber(rightScope, rightOwner, condition.OtherKey) ?? 0L;
        }
        else
        {
            right = condition.Value;
        }

        return Condition.Compare(left, condition.Operator, right);
    }
}

internal sealed class MapConditionHandler : IConditionHandler<MapCondition>
{
    public bool Evaluate(in ConditionContext context, MapCondition condition) =>
        context.World.Has<Contracts.Movement.Position>(context.Actor)
        && context.World.Read<Contracts.Movement.Position>(context.Actor).Map == condition.Map;
}

internal sealed class PartySizeConditionHandler : IConditionHandler<PartySizeCondition>
{
    public bool Evaluate(in ConditionContext context, PartySizeCondition condition)
    {
        var size = 1;
        if (
            context.Parties is not null
            && context.World.Entities.IsAlive(context.Actor)
            && context.Parties.TryGetParty(context.World.Entities.Key(context.Actor), out var party)
        )
        {
            size = Math.Max(1, party.MemberCount);
        }

        return Condition.Compare(size, condition.Operator, condition.Size);
    }
}

internal sealed class ChanceConditionHandler : IConditionHandler<ChanceCondition>
{
    public bool Evaluate(in ConditionContext context, ChanceCondition condition)
    {
        if (condition.Percent <= 0)
        {
            return false;
        }

        if (condition.Percent >= 100)
        {
            return true;
        }

        return context.Random is { } random && random.Value.NextInt32(100) < condition.Percent;
    }
}

internal sealed class FormulaConditionHandler : IConditionHandler<FormulaCondition>
{
    public bool Evaluate(in ConditionContext context, FormulaCondition condition)
    {
        if (BuiltInConditionHandlers.GetCachedFormula(condition, condition.Expression) is not { } formula)
        {
            return false;
        }

        var extra =
            context.Variables is not null && context.World.Entities.IsAlive(context.Actor)
                ? context.Variables.CreateFormulaResolver(context.World.Entities.Key(context.Actor))
                : null;
        return BuiltInConditionHandlers.Evaluate(in context, formula, extra) != 0L;
    }
}
