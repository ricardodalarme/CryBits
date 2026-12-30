using System.Runtime.CompilerServices;
using CryBits.Content.Definitions;
using CryBits.Content.Formulas;
using CryBits.Gameplay.Server.Formulas;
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
