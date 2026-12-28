using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Formulas;
using CryBits.Contracts.Movement;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Conditions;

/// <summary>The outcome of evaluating one or more <see cref="Condition"/>s.</summary>
/// <param name="Passed"><see langword="true"/> when every required condition held.</param>
/// <param name="FailureReason">
/// Readable reason for the player when <paramref name="Passed"/> is <see langword="false"/>, or
/// <see langword="null"/> when passed or when the failed condition is marked hidden.
/// </param>
public readonly record struct ConditionResult(bool Passed, string? FailureReason)
{
    /// <summary>A passing result.</summary>
    public static readonly ConditionResult Ok = new(true, null);

    /// <summary>Creates a failure result for <paramref name="condition"/> respecting its custom message and visibility.</summary>
    public static ConditionResult Fail(Condition condition) =>
        condition.Hidden
            ? new(false, null)
            : new(
                false,
                string.IsNullOrWhiteSpace(condition.FailureMessage) ? condition.Describe() : condition.FailureMessage
            );
}

/// <summary>
/// Per-evaluation view passed to condition handlers.
/// </summary>
public readonly ref struct ConditionContext
{
    /// <summary>Creates a condition evaluation context.</summary>
    public ConditionContext(
        World world,
        ContentSnapshot content,
        EntityHandle actor,
        EntityHandle target = default,
        VariableStore? variables = null,
        IPartyQuery? parties = null,
        DeterministicRandom? random = null,
        TickContext? tick = null,
        IGameDay? day = null
    )
    {
        World = world;
        Content = content;
        Actor = actor;
        Target = target;
        Variables = variables;
        Parties = parties;
        Random = random is { } generator ? new StrongBox<DeterministicRandom>(generator) : null;
        Tick = tick;
        Day = day;
    }

    /// <summary>The simulation world.</summary>
    public World World { get; }

    /// <summary>The pinned content snapshot.</summary>
    public ContentSnapshot Content { get; }

    /// <summary>The entity being checked.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Optional secondary target entity.</summary>
    public EntityHandle Target { get; }

    /// <summary>Optional variable store for character and world variables.</summary>
    public VariableStore? Variables { get; }

    /// <summary>Optional party query for party-size conditions.</summary>
    public IPartyQuery? Parties { get; }

    /// <summary>
    /// The seeded generator of this check, shared by every condition in it so each roll advances it, or
    /// <see langword="null"/> when the caller has none; a chance below 100 then never passes.
    /// </summary>
    public StrongBox<DeterministicRandom>? Random { get; }

    /// <summary>Optional simulation tick context for time-based formulas.</summary>
    public TickContext? Tick { get; }

    /// <summary>Optional game day provider for daily formulas.</summary>
    public IGameDay? Day { get; }
}

/// <summary>Evaluates one concrete <see cref="Condition"/> record type.</summary>
/// <typeparam name="TCondition">The condition record type.</typeparam>
public interface IConditionHandler<in TCondition>
    where TCondition : Condition
{
    /// <summary>Returns <see langword="true"/> when <paramref name="condition"/> holds for the actor.</summary>
    bool Evaluate(in ConditionContext context, TCondition condition);
}

/// <summary>
/// Open, immutable registry of simulation condition handlers, matching <see cref="ContentVocabulary"/>.
/// </summary>
public sealed class ConditionHandlerRegistry
{
    private static readonly ConditionalWeakTable<Condition, CachedFormula> FormulaCache = [];

    private sealed class CachedFormula(Formula? value)
    {
        public Formula? Value { get; } = value;
    }

    private readonly Dictionary<Type, Func<ConditionContext, Condition, bool>> _handlers;

    private ConditionHandlerRegistry(Dictionary<Type, Func<ConditionContext, Condition, bool>> handlers)
    {
        _handlers = handlers;
    }

    /// <summary>The registry holding handlers for every built-in condition.</summary>
    public static ConditionHandlerRegistry BuiltIn { get; } = CreateBuiltIn();

    /// <summary>Returns a new registry that also handles <typeparamref name="TCondition"/>.</summary>
    public ConditionHandlerRegistry Register<TCondition>(IConditionHandler<TCondition> handler)
        where TCondition : Condition
    {
        ArgumentNullException.ThrowIfNull(handler);
        var copy = new Dictionary<Type, Func<ConditionContext, Condition, bool>>(_handlers)
        {
            [typeof(TCondition)] = (ctx, cond) => handler.Evaluate(in ctx, (TCondition)cond),
        };
        return new ConditionHandlerRegistry(copy);
    }

    /// <summary>Attempts to resolve a handler for <paramref name="conditionType"/>.</summary>
    internal bool TryGet(
        Type conditionType,
        [MaybeNullWhen(false)] out Func<ConditionContext, Condition, bool> handler
    ) => _handlers.TryGetValue(conditionType, out handler);

    private static ConditionHandlerRegistry CreateBuiltIn()
    {
        var handlers = new Dictionary<Type, Func<ConditionContext, Condition, bool>>
        {
            [typeof(LevelCondition)] = static (ctx, c) => EvaluateLevel(in ctx, (LevelCondition)c),
            [typeof(ClassCondition)] = static (ctx, c) => EvaluateClass(in ctx, (ClassCondition)c),
            [typeof(StatCondition)] = static (ctx, c) => EvaluateStat(in ctx, (StatCondition)c),
            [typeof(VitalPercentCondition)] = static (ctx, c) => EvaluateVitalPercent(in ctx, (VitalPercentCondition)c),
            [typeof(HasItemCondition)] = static (ctx, c) => EvaluateHasItem(in ctx, (HasItemCondition)c),
            [typeof(ItemEquippedCondition)] = static (ctx, c) => EvaluateItemEquipped(in ctx, (ItemEquippedCondition)c),
            [typeof(FreeBagSlotsCondition)] = static (ctx, c) => EvaluateFreeBagSlots(in ctx, (FreeBagSlotsCondition)c),
            [typeof(QuestStateCondition)] = static (ctx, c) => EvaluateQuestState(in ctx, (QuestStateCondition)c),
            [typeof(VariableCondition)] = static (ctx, c) => EvaluateVariable(in ctx, (VariableCondition)c),
            [typeof(MapCondition)] = static (ctx, c) => EvaluateMap(in ctx, (MapCondition)c),
            [typeof(PartySizeCondition)] = static (ctx, c) => EvaluatePartySize(in ctx, (PartySizeCondition)c),
            [typeof(ChanceCondition)] = static (ctx, c) => EvaluateChance(in ctx, (ChanceCondition)c),
            [typeof(FormulaCondition)] = static (ctx, c) => EvaluateFormula(in ctx, (FormulaCondition)c),
            [typeof(HasStatusCondition)] = static (ctx, c) => EvaluateHasStatus(in ctx, (HasStatusCondition)c),
        };
        return new ConditionHandlerRegistry(handlers);
    }

    private static bool EvaluateLevel(in ConditionContext ctx, LevelCondition c)
    {
        var level = ctx.World.Has<ProgressionState>(ctx.Actor) ? ctx.World.Read<ProgressionState>(ctx.Actor).Level : 1;
        return Condition.Compare(level, c.Operator, c.Value);
    }

    private static bool EvaluateClass(in ConditionContext ctx, ClassCondition c) =>
        ctx.World.Has<PlayerProfile>(ctx.Actor) && ctx.World.Read<PlayerProfile>(ctx.Actor).Class == c.ClassId;

    private static bool EvaluateHasStatus(in ConditionContext ctx, HasStatusCondition c) =>
        StatusRules.HasStatus(ctx.Content, ctx.World, ctx.Actor, c.Status, c.MinStacks, c.Category);

    private static Formula? GetCachedFormula(Condition condition, string expression) =>
        FormulaCache
            .GetValue(condition, c => new CachedFormula(
                Formula.TryParse(expression, out var parsed, out _) ? parsed : null
            ))
            .Value;

    private static bool EvaluateStat(in ConditionContext ctx, StatCondition c)
    {
        if (GetCachedFormula(c, c.StatKey) is not { } formula)
        {
            return false;
        }

        var extra =
            ctx.Variables is not null && ctx.World.Entities.IsAlive(ctx.Actor)
                ? ctx.Variables.CreateFormulaResolver(ctx.World.Entities.Key(ctx.Actor))
                : null;
        var val = Evaluate(in ctx, formula, extra);
        return Condition.Compare(val, c.Operator, c.Value);
    }

    private static bool EvaluateVitalPercent(in ConditionContext ctx, VitalPercentCondition c)
    {
        if (!ctx.World.Has<VitalPools>(ctx.Actor))
        {
            return false;
        }

        var vitals = ctx.World.Read<VitalPools>(ctx.Actor);
        var (current, max) = c.Vital == VitalKind.Hp ? (vitals.Hp, vitals.MaxHp) : (vitals.Mp, vitals.MaxMp);
        var percent = max <= 0 ? 0L : current * 100L / max;
        return Condition.Compare(percent, c.Operator, c.Percent);
    }

    private static bool EvaluateHasItem(in ConditionContext ctx, HasItemCondition c)
    {
        if (!ctx.World.Has<InventoryState>(ctx.Actor))
        {
            return false;
        }

        var inv = ctx.World.Read<InventoryState>(ctx.Actor);
        long total = 0;
        for (var i = 0; i < InventoryState.Capacity; i++)
        {
            var stack = inv.GetSlot(i);
            if (!stack.IsEmpty && stack.Item == c.Item)
            {
                total += stack.Amount;
            }
        }

        return total >= c.Amount;
    }

    private static bool EvaluateItemEquipped(in ConditionContext ctx, ItemEquippedCondition c)
    {
        if (!ctx.World.Has<EquipmentState>(ctx.Actor))
        {
            return false;
        }

        var eq = ctx.World.Read<EquipmentState>(ctx.Actor);
        for (var i = 0; i < EquipmentState.Capacity; i++)
        {
            var stack = eq.Get((EquipmentSlot)i);
            if (!stack.IsEmpty && stack.Item == c.Item)
            {
                return true;
            }
        }

        return false;
    }

    private static bool EvaluateFreeBagSlots(in ConditionContext ctx, FreeBagSlotsCondition c)
    {
        if (!ctx.World.Has<InventoryState>(ctx.Actor))
        {
            return false;
        }

        var inv = ctx.World.Read<InventoryState>(ctx.Actor);
        var free = 0;
        for (var i = 0; i < InventoryState.Capacity; i++)
        {
            if (inv.GetSlot(i).IsEmpty)
            {
                free++;
            }
        }

        return free >= c.Slots;
    }

    private static bool EvaluateQuestState(in ConditionContext ctx, QuestStateCondition c) =>
        QuestRules.State(ctx.World, ctx.Content, ctx.Actor, c.Quest, ctx.Variables, ctx.Parties, ctx.Tick, ctx.Day)
        == c.State;

    private static bool EvaluateVariable(in ConditionContext ctx, VariableCondition c)
    {
        var store = ctx.Variables;
        var owner = c.Scope == VariableScope.World ? Guid.Empty : ctx.World.Entities.Key(ctx.Actor).Value;
        var lhs = store?.GetNumber(c.Scope, owner, c.Key) ?? 0L;
        long rhs;
        if (c.OtherKey is not null)
        {
            var rhsScope = c.OtherScope ?? c.Scope;
            var rhsOwner = rhsScope == VariableScope.World ? Guid.Empty : ctx.World.Entities.Key(ctx.Actor).Value;
            rhs = store?.GetNumber(rhsScope, rhsOwner, c.OtherKey) ?? 0L;
        }
        else
        {
            rhs = c.Value;
        }

        return Condition.Compare(lhs, c.Operator, rhs);
    }

    private static bool EvaluateMap(in ConditionContext ctx, MapCondition c) =>
        ctx.World.Has<Position>(ctx.Actor) && ctx.World.Read<Position>(ctx.Actor).Map == c.Map;

    private static bool EvaluatePartySize(in ConditionContext ctx, PartySizeCondition c)
    {
        var size = 1;
        if (
            ctx.Parties is not null
            && ctx.World.Entities.IsAlive(ctx.Actor)
            && ctx.Parties.TryGetParty(ctx.World.Entities.Key(ctx.Actor), out var party)
        )
        {
            size = Math.Max(1, party.MemberCount);
        }

        return Condition.Compare(size, c.Operator, c.Size);
    }

    private static bool EvaluateChance(in ConditionContext ctx, ChanceCondition c)
    {
        if (c.Percent <= 0)
        {
            return false;
        }

        if (c.Percent >= 100)
        {
            return true;
        }

        return ctx.Random is { } random && random.Value.NextInt32(100) < c.Percent;
    }

    private static bool EvaluateFormula(in ConditionContext ctx, FormulaCondition c)
    {
        if (GetCachedFormula(c, c.Expression) is not { } formula)
        {
            return false;
        }

        var extra =
            ctx.Variables is not null && ctx.World.Entities.IsAlive(ctx.Actor)
                ? ctx.Variables.CreateFormulaResolver(ctx.World.Entities.Key(ctx.Actor))
                : null;
        return Evaluate(in ctx, formula, extra) != 0L;
    }

    private static long Evaluate(in ConditionContext ctx, Formula formula, FormulaValueResolver? extra) =>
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

/// <summary>
/// Evaluates shared <see cref="Condition"/> lists and nested boolean groups (<c>all</c>, <c>any</c>, <c>none</c>).
/// </summary>
public static class ConditionEvaluator
{
    /// <summary>Evaluates every condition in <paramref name="conditions"/> (logical AND).</summary>
    public static ConditionResult EvaluateAll(
        in ConditionContext context,
        ImmutableArray<Condition> conditions,
        ConditionHandlerRegistry? handlers = null
    )
    {
        if (conditions.IsDefaultOrEmpty)
        {
            return ConditionResult.Ok;
        }

        var registry = handlers ?? context.World.Shared<ConditionHandlerRegistry>() ?? ConditionHandlerRegistry.BuiltIn;
        for (var i = 0; i < conditions.Length; i++)
        {
            var result = Evaluate(in context, conditions[i], registry, depth: 0);
            if (!result.Passed)
            {
                return result with { FailureReason = WithNames(context.Content, conditions[i], result.FailureReason) };
            }
        }

        return ConditionResult.Ok;
    }

    /// <summary>Evaluates a single condition (including nested composite groups).</summary>
    public static ConditionResult Evaluate(
        in ConditionContext context,
        Condition condition,
        ConditionHandlerRegistry? handlers = null
    ) =>
        Evaluate(
            in context,
            condition,
            handlers ?? context.World.Shared<ConditionHandlerRegistry>() ?? ConditionHandlerRegistry.BuiltIn,
            depth: 0
        );

    // Descriptions carry content ids; players read the names instead.
    private static string? WithNames(ContentSnapshot content, Condition condition, string? reason)
    {
        if (reason is null)
        {
            return null;
        }

        var definitions = content.Definitions;
        switch (condition)
        {
            case HasItemCondition c when definitions.Items.TryGet(c.Item, out var item):
                return reason.Replace(
                    "item " + c.Item.Value,
                    content.Localization.Get(item.Name),
                    StringComparison.Ordinal
                );
            case ItemEquippedCondition c when definitions.Items.TryGet(c.Item, out var item):
                return reason.Replace(
                    "Item " + c.Item.Value,
                    content.Localization.Get(item.Name),
                    StringComparison.Ordinal
                );
            case ClassCondition c when definitions.Classes.TryGet(c.ClassId, out var character):
                return reason.Replace(
                    c.ClassId.Value.ToString(),
                    content.Localization.Get(character.Name),
                    StringComparison.Ordinal
                );
            case MapCondition c when content.Maps.TryGet(c.Map, out var map):
                return reason.Replace(
                    c.Map.Value.ToString(),
                    content.Localization.Get(map.Definition.Name),
                    StringComparison.Ordinal
                );
            case QuestStateCondition c when definitions.Get<QuestDefinition>().TryGet(c.Quest, out var quest):
                return reason.Replace(
                    c.Quest.Value.ToString(),
                    content.Localization.Get(quest.Name),
                    StringComparison.Ordinal
                );
            default:
                return reason;
        }
    }

    private static ConditionResult Evaluate(
        in ConditionContext context,
        Condition condition,
        ConditionHandlerRegistry registry,
        int depth
    )
    {
        ArgumentNullException.ThrowIfNull(condition);
        if (depth > ConditionLimits.MaxDepth || context.Actor.IsNone || !context.World.Entities.IsAlive(context.Actor))
        {
            return ConditionResult.Fail(condition);
        }

        switch (condition)
        {
            case AllCondition all:
                foreach (var child in all.Conditions)
                {
                    var r = Evaluate(in context, child, registry, depth + 1);
                    if (!r.Passed)
                    {
                        return string.IsNullOrWhiteSpace(all.FailureMessage) && !all.Hidden
                            ? r
                            : ConditionResult.Fail(all);
                    }
                }

                return ConditionResult.Ok;

            case AnyCondition any:
                if (any.Conditions.IsDefaultOrEmpty)
                {
                    return ConditionResult.Fail(any);
                }

                foreach (var child in any.Conditions)
                {
                    if (Evaluate(in context, child, registry, depth + 1).Passed)
                    {
                        return ConditionResult.Ok;
                    }
                }

                return ConditionResult.Fail(any);

            case NoneCondition none:
                foreach (var child in none.Conditions)
                {
                    if (Evaluate(in context, child, registry, depth + 1).Passed)
                    {
                        return ConditionResult.Fail(none);
                    }
                }

                return ConditionResult.Ok;

            default:
                if (registry.TryGet(condition.GetType(), out var handler) && handler(context, condition))
                {
                    return ConditionResult.Ok;
                }

                return ConditionResult.Fail(condition);
        }
    }
}
