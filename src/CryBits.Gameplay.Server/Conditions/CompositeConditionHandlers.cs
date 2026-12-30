using CryBits.Content.Definitions;

namespace CryBits.Gameplay.Server.Conditions;

internal sealed class AllConditionHandler : IConditionHandler<AllCondition>
{
    public bool Evaluate(in ConditionContext context, AllCondition condition)
    {
        foreach (var child in condition.Conditions)
        {
            var result = ConditionEvaluator.EvaluateNested(in context, child);
            if (!result.Passed)
            {
                if (string.IsNullOrWhiteSpace(condition.FailureMessage) && !condition.Hidden)
                {
                    if (context.Evaluation is { } evaluation)
                    {
                        evaluation.Result = result;
                    }
                }

                return false;
            }
        }

        return true;
    }
}

internal sealed class AnyConditionHandler : IConditionHandler<AnyCondition>
{
    public bool Evaluate(in ConditionContext context, AnyCondition condition)
    {
        if (condition.Conditions.IsDefaultOrEmpty)
        {
            return false;
        }

        foreach (var child in condition.Conditions)
        {
            if (ConditionEvaluator.EvaluateNested(in context, child).Passed)
            {
                return true;
            }
        }

        return false;
    }
}

internal sealed class NoneConditionHandler : IConditionHandler<NoneCondition>
{
    public bool Evaluate(in ConditionContext context, NoneCondition condition)
    {
        foreach (var child in condition.Conditions)
        {
            if (ConditionEvaluator.EvaluateNested(in context, child).Passed)
            {
                return false;
            }
        }

        return true;
    }
}
