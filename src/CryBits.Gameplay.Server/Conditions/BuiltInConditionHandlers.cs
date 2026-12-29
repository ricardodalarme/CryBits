using System.Runtime.CompilerServices;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Formulas;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Conditions;

/// <summary>The engine's condition handlers, added through the same public route a game's condition uses.</summary>
internal static class BuiltInConditionHandlers
{
    internal static void Configure(ServerBuilder server)
    {
        server
            .AddConditionHandler(new LevelConditionHandler())
            .AddConditionHandler(new ClassConditionHandler())
            .AddConditionHandler(new StatConditionHandler())
            .AddConditionHandler(new VitalPercentConditionHandler())
            .AddConditionHandler(new HasItemConditionHandler())
            .AddConditionHandler(new ItemEquippedConditionHandler())
            .AddConditionHandler(new FreeBagSlotsConditionHandler())
            .AddConditionHandler(new QuestStateConditionHandler())
            .AddConditionHandler(new VariableConditionHandler())
            .AddConditionHandler(new MapConditionHandler())
            .AddConditionHandler(new PartySizeConditionHandler())
            .AddConditionHandler(new ChanceConditionHandler())
            .AddConditionHandler(new FormulaConditionHandler())
            .AddConditionHandler(new HasStatusConditionHandler())
            .AddConditionHandler(new AllConditionHandler())
            .AddConditionHandler(new AnyConditionHandler())
            .AddConditionHandler(new NoneConditionHandler());
    }

    private static readonly ConditionalWeakTable<Condition, CachedFormula> FormulaCache = [];

    private sealed class CachedFormula(Formula? value)
    {
        public Formula? Value { get; } = value;
    }

    internal static Formula? GetCachedFormula(Condition condition, string expression) =>
        FormulaCache
            .GetValue(condition, c => new CachedFormula(
                Formula.TryParse(expression, out var parsed, out _) ? parsed : null
            ))
            .Value;

    internal static long Evaluate(in ConditionContext ctx, Formula formula, FormulaValueResolver? extra) =>
        ctx.Random is { } random
            ? SimulationFormulaContext
                .Evaluate(
                    formula,
                    ctx.World,
                    ctx.Content,
                    ctx.Actor,
                    ctx.Target,
                    ref random.Value,
                    ctx.Parties,
                    extra,
                    ctx.Tick,
                    ctx.Day
                )
                .Value
            : SimulationFormulaContext
                .Evaluate(
                    formula,
                    ctx.World,
                    ctx.Content,
                    ctx.Actor,
                    ctx.Target,
                    ctx.Parties,
                    null,
                    extra,
                    ctx.Tick,
                    ctx.Day
                )
                .Value;
}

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

internal sealed class HasItemConditionHandler : IConditionHandler<HasItemCondition>
{
    public bool Evaluate(in ConditionContext context, HasItemCondition condition)
    {
        if (!context.World.Has<InventoryState>(context.Actor))
        {
            return false;
        }

        var inventory = context.World.Read<InventoryState>(context.Actor);
        long total = 0;
        for (var index = 0; index < InventoryState.Capacity; index++)
        {
            var stack = inventory.GetSlot(index);
            if (!stack.IsEmpty && stack.Item == condition.Item)
            {
                total += stack.Amount;
            }
        }

        return total >= condition.Amount;
    }
}

internal sealed class ItemEquippedConditionHandler : IConditionHandler<ItemEquippedCondition>
{
    public bool Evaluate(in ConditionContext context, ItemEquippedCondition condition)
    {
        if (!context.World.Has<EquipmentState>(context.Actor))
        {
            return false;
        }

        var equipment = context.World.Read<EquipmentState>(context.Actor);
        for (var index = 0; index < EquipmentState.Capacity; index++)
        {
            var stack = equipment.Get((EquipmentSlot)index);
            if (!stack.IsEmpty && stack.Item == condition.Item)
            {
                return true;
            }
        }

        return false;
    }
}

internal sealed class FreeBagSlotsConditionHandler : IConditionHandler<FreeBagSlotsCondition>
{
    public bool Evaluate(in ConditionContext context, FreeBagSlotsCondition condition)
    {
        if (!context.World.Has<InventoryState>(context.Actor))
        {
            return false;
        }

        var inventory = context.World.Read<InventoryState>(context.Actor);
        var free = 0;
        for (var index = 0; index < InventoryState.Capacity; index++)
        {
            if (inventory.GetSlot(index).IsEmpty)
            {
                free++;
            }
        }

        return free >= condition.Slots;
    }
}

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
