using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Modules;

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
    public static ConditionResult Fail(Condition condition) => Fail(condition, content: null);

    internal static ConditionResult Fail(Condition condition, ContentSnapshot? content) =>
        condition.Hidden
            ? new(false, null)
            : new(
                false,
                string.IsNullOrWhiteSpace(condition.FailureMessage)
                    ? content is null
                        ? condition.Describe()
                        : condition.Describe(content)
                    : condition.FailureMessage
            );
}

/// <summary>The evaluation state shared by nested conditions.</summary>
internal sealed class ConditionEvaluation(ConditionHandlerRegistry registry, int depth)
{
    internal ConditionHandlerRegistry Registry { get; } = registry;

    internal int Depth { get; } = depth;

    internal ConditionResult? Result { get; set; }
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
        IGameDay? day = null,
        QuestHistoryStore? questHistory = null
    )
        : this(
            world,
            content,
            actor,
            target,
            variables,
            parties,
            random is { } generator ? new StrongBox<DeterministicRandom>(generator) : null,
            tick,
            day,
            questHistory,
            evaluation: null
        ) { }

    private ConditionContext(
        World world,
        ContentSnapshot content,
        EntityHandle actor,
        EntityHandle target,
        VariableStore? variables,
        IPartyQuery? parties,
        StrongBox<DeterministicRandom>? random,
        TickContext? tick,
        IGameDay? day,
        QuestHistoryStore? questHistory,
        ConditionEvaluation? evaluation
    )
    {
        World = world;
        Content = content;
        Actor = actor;
        Target = target;
        Variables = variables;
        Parties = parties;
        Random = random;
        Tick = tick;
        Day = day;
        QuestHistory = questHistory;
        Evaluation = evaluation;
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

    /// <summary>Optional quest history store for repeatable quest prerequisites.</summary>
    public QuestHistoryStore? QuestHistory { get; }

    internal ConditionEvaluation? Evaluation { get; }

    internal ConditionContext WithEvaluation(ConditionEvaluation evaluation) =>
        new(World, Content, Actor, Target, Variables, Parties, Random, Tick, Day, QuestHistory, evaluation);
}

/// <summary>Evaluates one concrete <see cref="Condition"/> record type.</summary>
/// <typeparam name="TCondition">The condition record type.</typeparam>
public interface IConditionHandler<in TCondition>
    where TCondition : Condition
{
    /// <summary>Returns <see langword="true"/> when <paramref name="condition"/> holds for the actor.</summary>
    bool Evaluate(in ConditionContext context, TCondition condition);
}

/// <summary>One registered condition handler, whatever its condition type.</summary>
internal abstract class ConditionHandlerEntry
{
    internal abstract ConditionResult Evaluate(in ConditionContext context, Condition condition);
}

internal sealed class TypedConditionHandlerEntry<TCondition>(IConditionHandler<TCondition> handler)
    : ConditionHandlerEntry
    where TCondition : Condition
{
    internal override ConditionResult Evaluate(in ConditionContext context, Condition condition) =>
        handler.Evaluate(in context, (TCondition)condition)
            ? ConditionResult.Ok
            : ConditionResult.Fail(condition, context.Content);
}

/// <summary>
/// Open, immutable registry of simulation condition handlers, matching <see cref="ContentVocabulary"/>.
/// </summary>
public sealed class ConditionHandlerRegistry
{
    private readonly Dictionary<Type, ConditionHandlerEntry> _handlers;

    private ConditionHandlerRegistry(Dictionary<Type, ConditionHandlerEntry> handlers)
    {
        _handlers = handlers;
    }

    /// <summary>Creates an empty registry.</summary>
    internal ConditionHandlerRegistry()
        : this([]) { }

    /// <summary>The registry holding handlers for every built-in condition.</summary>
    public static ConditionHandlerRegistry BuiltIn { get; } = CreateBuiltIn();

    /// <summary>Returns a new registry that also handles <typeparamref name="TCondition"/>.</summary>
    public ConditionHandlerRegistry Register<TCondition>(IConditionHandler<TCondition> handler)
        where TCondition : Condition
    {
        ArgumentNullException.ThrowIfNull(handler);
        var copy = new Dictionary<Type, ConditionHandlerEntry>(_handlers)
        {
            [typeof(TCondition)] = new TypedConditionHandlerEntry<TCondition>(handler),
        };
        return new ConditionHandlerRegistry(copy);
    }

    internal void Add<TCondition>(IConditionHandler<TCondition> handler)
        where TCondition : Condition
    {
        ArgumentNullException.ThrowIfNull(handler);
        _handlers.Add(typeof(TCondition), new TypedConditionHandlerEntry<TCondition>(handler));
    }

    /// <summary>Attempts to resolve a handler for <paramref name="conditionType"/>.</summary>
    internal bool TryGet(Type conditionType, [MaybeNullWhen(false)] out ConditionHandlerEntry handler) =>
        _handlers.TryGetValue(conditionType, out handler);

    private static ConditionHandlerRegistry CreateBuiltIn()
    {
        var game = new GameBuilder();
        BuiltInConditionHandlers.Configure(game.Part<ServerBuilder>());
        return game.Build().Part<ServerModel>().ConditionHandlers;
    }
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
            var result = EvaluateCore(in context, conditions[i], registry, depth: 0);
            if (!result.Passed)
            {
                return result;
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
        EvaluateCore(
            in context,
            condition,
            handlers ?? context.World.Shared<ConditionHandlerRegistry>() ?? ConditionHandlerRegistry.BuiltIn,
            depth: 0
        );

    internal static ConditionResult EvaluateNested(in ConditionContext context, Condition condition)
    {
        var evaluation = context.Evaluation
            ?? new ConditionEvaluation(
                context.World.Shared<ConditionHandlerRegistry>() ?? ConditionHandlerRegistry.BuiltIn,
                depth: 0
            );
        return EvaluateCore(
            in context,
            condition,
            evaluation.Registry,
            context.Evaluation is null ? 0 : context.Evaluation.Depth + 1
        );
    }

    private static ConditionResult EvaluateCore(
        in ConditionContext context,
        Condition condition,
        ConditionHandlerRegistry registry,
        int depth
    )
    {
        ArgumentNullException.ThrowIfNull(condition);
        if (depth > ConditionLimits.MaxDepth || context.Actor.IsNone || !context.World.Entities.IsAlive(context.Actor))
        {
            return ConditionResult.Fail(condition, context.Content);
        }

        if (!registry.TryGet(condition.GetType(), out var handler))
        {
            return ConditionResult.Fail(condition, context.Content);
        }

        var evaluation = new ConditionEvaluation(registry, depth);
        var child = context.WithEvaluation(evaluation);
        if (handler.Evaluate(in child, condition).Passed)
        {
            return ConditionResult.Ok;
        }

        return evaluation.Result ?? ConditionResult.Fail(condition, context.Content);
    }
}
