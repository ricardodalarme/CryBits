using System.Text;
using CryBits.Content.Definitions;
using CryBits.Content.Formulas;
using CryBits.Contracts.Common;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Determinism;
using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Crafting;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Server.Spells;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Effects;

/// <summary>
/// The one deterministic system that applies content effects to entities.
/// </summary>
/// <remarks>
/// <para>
/// Producers append <see cref="EffectRequest"/> values to the tick's command buffer; the item use
/// path does so after consuming a consumable, and future spells and dialogue rewards use the same
/// seam. The system drains the requests in insertion order, resolves the registered handler for
/// each effect record, and lets a handler append follow-up requests through
/// <see cref="EffectContext.Enqueue(EntityHandle, Effect)"/>. Because every handler runs sequentially against the live
/// world in that fixed order, two effects never race and a replay applies the same sequence.
/// </para>
/// <para>
/// A request is ignored when its target is missing or dead, when a named source is missing or dead,
/// when the effect has no registered handler, or when the chain-depth or per-tick application limit
/// is reached. Those limits are what stop a self-enqueuing effect chain from looping forever; the
/// same effect applied at the same depth is deterministic on every host.
/// </para>
/// <para>
/// The system runs after the inventory and dialogue systems that produce its requests. A slot emptied by
/// consuming an item stays held until here (<see cref="ISlotHolds"/>), so nothing the systems between them
/// hand out can take the place of an item that is about to be given back.
/// </para>
/// <para>
/// <b>Ordering for producers.</b> Any system that adds <see cref="EffectRequest"/> values in
/// <see cref="SystemPhase.Simulation"/> must be explicitly ordered before this system, either with
/// <c>RunsBefore = ["rpg.effects"]</c> or by the graph's declared ordering path. Effects added by a
/// later system wait the tick and apply with the next tick's requests. Module handlers that write module
/// components declare those writes in <see cref="EffectHandlerRegistry.Register{TEffect}"/>, and
/// <see cref="CreateDescriptor"/> merges them into the system's declared writes before the graph
/// validates.
/// </para>
/// <para>
/// Every effect may name its recipients (<see cref="Effect.Target"/>), a percentage chance, conditions and
/// an amount formula; the system resolves them before the handler runs, so module effects get them too.
/// </para>
/// <para>
/// Built-in handlers only write <see cref="Position"/>,
/// <see cref="ProgressionState"/>,
/// <see cref="VitalPools"/>, <see cref="AttackState"/>, and
/// <see cref="InventoryState"/>;
/// module components come from the handler registry declarations.
/// </para>
/// </remarks>
[System(
    Name = "rpg.effects",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(Position),
        typeof(VitalPools),
        typeof(InventoryState),
        typeof(ProgressionState),
        typeof(AttackState),
        typeof(PlayerProfile),
        typeof(DialogueSession),
        typeof(ShopSession),
        typeof(EquipmentState),
        typeof(NpcState),
        typeof(ActiveStatuses),
        typeof(StatusImmunity),
        typeof(PendingLevelReward),
        typeof(Appearance),
        typeof(Spellbook),
        typeof(RecipeBook),
        typeof(EventViews),
    ],
    Writes = [
        typeof(ZoneTransfer),
        typeof(PlayerProfile),
        typeof(Appearance),
        typeof(Position),
        typeof(VitalPools),
        typeof(InventoryState),
        typeof(AttackState),
        typeof(ProgressionState),
        typeof(ActiveStatuses),
        typeof(StatusImmunity),
        typeof(PendingLevelReward),
        typeof(Spellbook),
        typeof(RecipeBook),
    ],
    RunsAfter = ["rpg.dialogue"],
    RunsBefore = ["rpg.chat"],
    Cadence = 1
)]
public sealed class EffectSystem : IDescribedSystem
{
    /// <summary>The default maximum zero-based chain depth one root request may reach.</summary>
    public const int DefaultMaxChainDepth = EffectLimits.MaxChainDepth;

    /// <summary>The default maximum number of effect requests applied in one tick.</summary>
    public const int DefaultMaxApplicationsPerTick = EffectLimits.MaxApplicationsPerTick;

    /// <summary>The maximum number of pending delayed or repeating effects held per zone.</summary>
    public const int MaxScheduledEffects = 2048;

    private readonly IInventoryReservationQuery? _reservations;
    private readonly ItemChanges _items;
    private readonly IPartyQuery? _parties;
    private readonly EffectHandlerRegistry _handlers;
    private readonly EffectDispatch _dispatch;
    private readonly VariableStore? _variables;
    private readonly IGameDay? _day;
    private readonly List<EntityHandle> _recipients = [];
    private readonly Dictionary<string, Formula?> _formulas = [with(StringComparer.Ordinal)];
    private DeterministicRandom _random;
    private int _applications;
    private readonly List<(EntityHandle Actor, ConsumedItem Consumed)> _spent = [];
    private readonly HashSet<(EntityHandle Actor, ConsumedItem Consumed)> _applied = [];
    private readonly Dictionary<(EntityHandle Actor, ConsumedItem Consumed), CommandRejectionReason> _refused = [];
    private readonly List<Planned> _planned = [];
    private readonly Dictionary<EntityHandle, InventoryState> _bags = [];
    private readonly List<ScheduledEffect> _scheduled = [];
    private readonly List<ScheduledEffect> _due = [];
    private readonly HashSet<int> _repeated = [];
    private long _nextScheduleSequence;

    /// <summary>Initializes the effect system.</summary>
    /// <param name="reservations">
    /// The trade reservation seam used when an effect adds or removes items, or <see langword="null"/>
    /// when no trade domain reserves slots. The composition root must pass the same instance used by
    /// the inventory, equipment, and shop systems.
    /// </param>
    /// <param name="handlers">
    /// The effect handler registry, or <see langword="null"/> for <see cref="EffectHandlerRegistry.BuiltIn"/>.
    /// </param>
    /// <param name="maxChainDepth">
    /// The maximum zero-based depth a follow-up chain may reach; must not be negative.
    /// </param>
    /// <param name="maxApplicationsPerTick">
    /// The maximum requests, and the maximum recipients, applied in one tick; must be positive.
    /// </param>
    /// <param name="variables">The store variable effects write, or <see langword="null"/> to refuse them.</param>
    /// <param name="parties">The parties: who a party-wide effect reaches and who may not be hurt.</param>
    /// <param name="day">Optional game day provider for daily formulas.</param>
    /// <param name="history">The item history port, or <see langword="null"/> when history is off.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="maxChainDepth"/> is negative or <paramref name="maxApplicationsPerTick"/> is not positive.
    /// </exception>
    public EffectSystem(
        IInventoryReservationQuery? reservations = null,
        EffectHandlerRegistry? handlers = null,
        int maxChainDepth = DefaultMaxChainDepth,
        int maxApplicationsPerTick = DefaultMaxApplicationsPerTick,
        VariableStore? variables = null,
        IPartyQuery? parties = null,
        IGameDay? day = null,
        IItemHistoryJournal? history = null
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxChainDepth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxApplicationsPerTick);

        _reservations = reservations;
        _items = new ItemChanges(reservations, history);
        _variables = variables;
        _parties = parties;
        _day = day;
        _handlers = handlers ?? EffectHandlerRegistry.BuiltIn;
        _dispatch = new EffectDispatch(maxChainDepth, maxApplicationsPerTick);
    }

    /// <summary>The maximum zero-based chain depth this system allows.</summary>
    public int MaxChainDepth => _dispatch.MaxChainDepth;

    /// <summary>The maximum number of applications this system performs in one tick.</summary>
    public int MaxApplicationsPerTick => _dispatch.MaxApplications;

    /// <summary>The component types the registered handlers declare they read.</summary>
    public IReadOnlyList<Type> HandlerReads => _handlers.Reads;

    /// <summary>The component types the registered handlers declare they write.</summary>
    public IReadOnlyList<Type> HandlerWrites => _handlers.Writes;

    /// <summary>Builds the scheduler descriptor with every handler's declared component access.</summary>
    /// <param name="enforceWrites">
    /// Whether the scheduler refuses a write to a component outside the declared access.
    /// </param>
    /// <param name="name">Optional system name override.</param>
    /// <param name="stage">Optional stage name override.</param>
    /// <param name="afterNames">Optional system or stage names this system runs after.</param>
    /// <returns>The descriptor carrying the fixed engine access plus the handler declarations.</returns>
    public SystemDescriptor CreateDescriptor(
        bool enforceWrites = false,
        string? name = null,
        string? stage = null,
        IReadOnlyList<string>? afterNames = null
    ) =>
        SystemDescriptor
            .FromInstance(this, name, stage, enforceWrites, afterNames)
            .WithAdditionalAccess(_handlers.Reads, _handlers.Writes);

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        _dispatch.Reset();
        _applications = 0;
        _random = context.Random.For(context.Tick.Tick, RandomStream.Effects);

        DrainScheduled(context);

        if (context.Commands is { } commands)
        {
            var roots = commands.Get<EffectRequest>();
            for (var index = 0; index < roots.Length; index++)
            {
                _ = _dispatch.TryEnqueue(roots[index]);
            }
        }

        // Follow-ups are appended behind the roots and carry no action or consumed item.
        _spent.Clear();
        _applied.Clear();
        _refused.Clear();
        for (var first = 0; first < _dispatch.Count; )
        {
            var action = _dispatch[first].Action;
            var end = first + 1;
            while (action is not null && end < _dispatch.Count && ReferenceEquals(_dispatch[end].Action, action))
            {
                end++;
            }

            Run(context, first, end);
            first = end;
        }

        (_reservations as ISlotHolds)?.ReleaseHeld();
        foreach (var (actor, consumed) in _spent)
        {
            if (!_applied.Contains((actor, consumed)))
            {
                GiveBack(context, actor, consumed);
            }
        }
    }

    // One request, or every request of one action: decide them all, then apply all or none.
    private void Run(in SystemContext context, int first, int end)
    {
        var request = _dispatch[first];
        var use = (request.Source, request.Consumed);
        if (!request.Consumed.Item.IsEmpty && !_spent.Contains(use))
        {
            _spent.Add(use);
        }

        if (request.Action is { } action && !GateHolds(context, action.Actor ?? request.Source, action))
        {
            Refuse(context, request, CommandRejectionReason.InvalidState);
            return;
        }

        _planned.Clear();
        var used = false;
        for (var index = first; index < end; index++)
        {
            if (_dispatch[index].Effect is { DelayTicks: > 0 })
            {
                continue;
            }

            used |= Plan(context, _dispatch[index], index);
        }

        if (request.Action is not null && (ItemsDoNotMove(context) ?? NothingIsLearned(context)) is { } reason)
        {
            Refuse(context, request, reason);
            return;
        }

        for (var index = first; index < end; index++)
        {
            var item = _dispatch[index];
            if (item.Effect is { DelayTicks: > 0 } delayed)
            {
                if (Schedule(context, item, delayed.DelayTicks, delayed.RepeatCount))
                {
                    used = true;
                }
            }
        }

        _repeated.Clear();
        foreach (var planned in _planned)
        {
            if (Apply(context, planned))
            {
                used = true;
                var eff = planned.Request.Effect;
                if (eff is { RepeatCount: > 0, RepeatIntervalTicks: > 0 } && _repeated.Add(planned.RequestIndex))
                {
                    Schedule(context, planned.Request, eff.RepeatIntervalTicks, eff.RepeatCount - 1);
                }
            }
        }

        if (used && !request.Consumed.Item.IsEmpty)
        {
            _applied.Add(use);
        }
    }

    private void DrainScheduled(in SystemContext context)
    {
        if (_scheduled.Count == 0)
        {
            return;
        }

        var now = context.Tick.Tick.Value;
        _due.Clear();
        for (var i = _scheduled.Count - 1; i >= 0; i--)
        {
            var entry = _scheduled[i];
            if (entry.ExecuteTick <= now)
            {
                _due.Add(entry);
                _scheduled.RemoveAt(i);
            }
        }

        if (_due.Count == 0)
        {
            return;
        }

        _due.Sort(
            static (a, b) =>
            {
                var tickCmp = a.ExecuteTick.CompareTo(b.ExecuteTick);
                return tickCmp != 0 ? tickCmp : a.Sequence.CompareTo(b.Sequence);
            }
        );

        var world = context.World;
        foreach (var entry in _due)
        {
            if (
                !entry.Request.Source.IsNone
                && (
                    !world.Entities.IsAlive(entry.Request.Source)
                    || world.Entities.Key(entry.Request.Source) != entry.SourceKey
                )
            )
            {
                continue;
            }

            if (
                !entry.Request.Target.IsNone
                && (
                    !world.Entities.IsAlive(entry.Request.Target)
                    || world.Entities.Key(entry.Request.Target) != entry.TargetKey
                )
            )
            {
                continue;
            }

            _ = _dispatch.TryEnqueue(entry.Request);
        }
    }

    private bool Schedule(in SystemContext context, in EffectRequest request, int delayTicks, int remainingRepeats)
    {
        if (request.Effect is null || delayTicks <= 0 || _scheduled.Count >= MaxScheduledEffects)
        {
            return false;
        }

        var world = context.World;
        var sourceKey =
            !request.Source.IsNone && world.Entities.IsAlive(request.Source)
                ? world.Entities.Key(request.Source)
                : default;
        var targetKey =
            !request.Target.IsNone && world.Entities.IsAlive(request.Target)
                ? world.Entities.Key(request.Target)
                : default;

        var nextEffect = request.Effect with { DelayTicks = 0, RepeatCount = Math.Max(0, remainingRepeats) };
        var nextRequest = new EffectRequest(request.Source, request.Target, nextEffect, request.Depth);

        _scheduled.Add(
            new ScheduledEffect(
                context.Tick.Tick.Value + delayTicks,
                ++_nextScheduleSequence,
                nextRequest,
                sourceKey,
                targetKey
            )
        );
        return true;
    }

    private void Refuse(in SystemContext context, in EffectRequest request, CommandRejectionReason reason)
    {
        request.Action?.OnRefused?.Invoke();

        if (!request.Consumed.Item.IsEmpty)
        {
            // Giving the item back tells the player.
            _refused[(request.Source, request.Consumed)] = reason;
            return;
        }

        context.Events?.Emit(
            new CommandRejectedEvent(
                request.Action!.Actor ?? request.Source,
                request.Action.Sequence,
                reason,
                context.Tick.Tick
            )
        );
    }

    private bool GateHolds(in SystemContext context, EntityHandle actor, EffectAction action)
    {
        if (action.Gate.IsDefaultOrEmpty)
        {
            return true;
        }

        if (!context.World.Entities.IsAlive(actor))
        {
            return false;
        }

        var conditions = new ConditionContext(
            context.World,
            context.Content,
            actor,
            variables: _variables,
            parties: _parties,
            random: DeterministicRandom.Create(action.GateSeed),
            tick: context.Tick,
            day: _day
        );
        return ConditionEvaluator.EvaluateAll(in conditions, action.Gate).Passed;
    }

    // Why the planned item moves cannot all happen, or null when they can.
    private CommandRejectionReason? ItemsDoNotMove(in SystemContext context)
    {
        var world = context.World;
        _bags.Clear();
        foreach (var planned in _planned)
        {
            var recipient = planned.Recipient;
            // A refused class change must keep the items the same action would take.
            if (
                planned.Effect is ChangeClassEffect change
                && !Progression.ClassChange.Allows(world, context.Content, recipient, change.ClassId)
            )
            {
                return CommandRejectionReason.RequirementNotMet;
            }

            // Nor may a paid reset take the price when there is nothing to give back.
            if (
                planned.Effect is ResetStatsEffect
                && world.Has<ProgressionState>(recipient)
                && Progression.ClassChange.Refund(world.Read<ProgressionState>(recipient)).StatPoints
                    == world.Read<ProgressionState>(recipient).StatPoints
            )
            {
                return CommandRejectionReason.InvalidState;
            }

            var (item, amount) = planned.Effect switch
            {
                GiveItemEffect give => (give.Item, give.Amount),
                TakeItemEffect take => (take.Item, take.Amount),
                _ => (default, 0),
            };
            if (
                amount <= 0
                || !world.Has<InventoryState>(recipient)
                || !context.Content.Definitions.Items.TryGet(item, out _)
            )
            {
                continue;
            }

            if (!_bags.TryGetValue(recipient, out var bag))
            {
                bag = world.Read<InventoryState>(recipient);
            }

            var owner = world.Entities.Key(recipient);
            InventoryState next;
            if (planned.Effect is GiveItemEffect)
            {
                if (
                    InventoryOperations.TryAdd(context.Content, bag, item, amount, _reservations, owner, out next)
                    != InventoryFailure.None
                )
                {
                    return CommandRejectionReason.InventoryFull;
                }
            }
            else if (
                InventoryOperations.TryRemove(context.Content, bag, item, amount, _reservations, owner, out next)
                != InventoryFailure.None
            )
            {
                return CommandRejectionReason.InvalidState;
            }

            _bags[recipient] = next;
        }

        return null;
    }

    // A lesson that teaches nothing is not paid for: the whole action is refused.
    private CommandRejectionReason? NothingIsLearned(in SystemContext context)
    {
        var world = context.World;
        foreach (var planned in _planned)
        {
            if (
                planned.Effect is LearnRecipeEffect taught
                && world.Has<RecipeBook>(planned.Recipient)
                && !RecipeRules.CanTeach(world, context.Content, planned.Recipient, taught.Recipe)
            )
            {
                return world.Read<RecipeBook>(planned.Recipient).Knows(taught.Recipe)
                    ? CommandRejectionReason.AlreadyKnown
                    : CommandRejectionReason.RequirementNotMet;
            }

            if (
                planned.Effect is LearnSpellEffect learn
                && world.Has<Spellbook>(planned.Recipient)
                && (
                    SpellRules.ByKey(context.Content, learn.Spell) is not { } spell
                    || !SpellRules.CanTeach(world, planned.Recipient, spell)
                )
            )
            {
                return
                    SpellRules.ByKey(context.Content, learn.Spell) is { } known
                    && world.Read<Spellbook>(planned.Recipient).IndexOf(known.Id) >= 0
                    ? CommandRejectionReason.AlreadyKnown
                    : CommandRejectionReason.RequirementNotMet;
            }
        }

        return null;
    }

    private void GiveBack(in SystemContext context, EntityHandle actor, in ConsumedItem consumed)
    {
        var world = context.World;
        if (!world.Entities.IsAlive(actor) || !world.Has<InventoryState>(actor))
        {
            return;
        }

        // Back into the slot it came from; elsewhere only if an earlier effect this tick filled that slot.
        var changeContext = new ItemChangeContext(in context);
        var change = _items.Begin(changeContext, actor);
        var stack = change.Before.GetSlot(consumed.Slot);
        if (stack.IsEmpty || stack.Item == consumed.Item)
        {
            if (!change.SetSlot(consumed.Slot, new ItemStack(consumed.Item, stack.IsEmpty ? 1 : stack.Amount + 1)))
            {
                return;
            }
        }
        else if (!change.Give(consumed.Item, 1))
        {
            return;
        }

        _ = _items.Commit(changeContext, in change, ItemHistoryReasons.Use, ItemHistoryKind.Created, consumed.Item, 1);

        context.Events?.Emit(
            new CommandRejectedEvent(
                actor,
                consumed.Sequence,
                _refused.GetValueOrDefault((actor, consumed), CommandRejectionReason.InvalidState),
                context.Tick.Tick
            )
        );
    }

    // Decides who one request reaches. True when a chance was rolled and missed: the request still did its part.
    private bool Plan(in SystemContext context, in EffectRequest request, int requestIndex)
    {
        var world = context.World;

        if (
            request.Effect is null
            || (
                !request.Source.IsNone
                && (
                    !world.Entities.IsAlive(request.Source)
                    || (request.Effect is not ReviveEffect && IsDead(world, request.Source))
                )
            )
            || !_handlers.TryGet(request.Effect.GetType(), out var handler)
            // EffectAppliedEvent stores the discriminator inline in FixedString64. The registry refuses a
            // longer registered name; an oversized custom discriminator is rejected, not truncated.
            || Encoding.UTF8.GetByteCount(request.Effect.Type) > FixedString64.Capacity
        )
        {
            return false;
        }

        EffectResolution.Recipients(world, context.Content.Maps, _parties, request, _recipients);
        var missed = false;
        foreach (var recipient in _recipients)
        {
            // Only a revive reaches the dead.
            if (IsDead(world, recipient) != request.Effect is ReviveEffect)
            {
                continue;
            }

            if (!ConditionsHold(context, request, recipient))
            {
                continue;
            }

            if (request.Effect.ChancePercent < 100 && _random.NextInt32(100) >= request.Effect.ChancePercent)
            {
                missed = true;
                continue;
            }

            var effect = Resolve(context, request, recipient);
            _planned.Add(new Planned(request, handler, effect, recipient, _random.NextUInt64(), requestIndex));
        }

        return missed;
    }

    private bool Apply(in SystemContext context, in Planned planned)
    {
        var (request, handler, effect, recipient, seed, _) = planned;
        // An earlier effect of the same action may have killed the recipient.
        if (
            _applications >= _dispatch.MaxApplications
            || IsDead(context.World, recipient) != request.Effect is ReviveEffect
        )
        {
            return false;
        }

        var effectContext = new EffectContext(
            context.World,
            context.Content,
            context.Tick,
            context.Spatial,
            context.Events,
            context.Commands,
            _reservations,
            _items,
            _dispatch,
            request.Source,
            recipient,
            request.Depth,
            _parties,
            _variables,
            seed,
            _day
        );

        if (!handler.Apply(effectContext, effect))
        {
            return false;
        }

        _applications++;
        context.Events?.Emit(
            new EffectAppliedEvent(
                request.Source,
                recipient,
                FixedString64.From(effect.Type),
                AmountOf(effect),
                request.Depth,
                context.Tick.Tick
            )
        );
        return true;
    }

    private static bool IsDead(World world, EntityHandle entity) =>
        world.Has<VitalPools>(entity) && world.Read<VitalPools>(entity).IsDead;

    // Conditions describe who receives the effect; the user is the condition's target.
    private bool ConditionsHold(in SystemContext context, in EffectRequest request, EntityHandle recipient)
    {
        if (request.Effect.Conditions.IsDefaultOrEmpty)
        {
            return true;
        }

        var conditions = new ConditionContext(
            context.World,
            context.Content,
            recipient,
            request.Source,
            _variables,
            _parties,
            DeterministicRandom.Create(_random.NextUInt64()),
            context.Tick,
            _day
        );
        return ConditionEvaluator.EvaluateAll(in conditions, request.Effect.Conditions).Passed;
    }

    private Effect Resolve(in SystemContext context, in EffectRequest request, EntityHandle recipient)
    {
        var text = request.Effect.AmountFormula;
        if (string.IsNullOrWhiteSpace(text))
        {
            return request.Effect;
        }

        if (!_formulas.TryGetValue(text, out var formula))
        {
            _ = Formula.TryParse(text, out formula, out _);
            _formulas[text] = formula;
        }

        if (formula is null)
        {
            return request.Effect;
        }

        var user = request.Source.IsNone ? recipient : request.Source;
        var variables = _variables?.CreateFormulaResolver(context.World.Entities.Key(user));
        var value = SimulationFormulaContext
            .Evaluate(
                formula,
                context.World,
                context.Content,
                user,
                recipient,
                ref _random,
                _parties,
                variables,
                context.Tick,
                _day
            )
            .Value;
        return EffectResolution.WithAmount(request.Effect, value);
    }

    private static long AmountOf(Effect effect) =>
        effect switch
        {
            DamageEffect damage => damage.Amount,
            HealEffect heal => heal.Amount,
            ChangeVitalEffect change => change.Amount,
            GiveItemEffect give => give.Amount,
            TakeItemEffect take => take.Amount,
            GiveExperienceEffect experience => experience.Amount,
            DrainEffect drain => drain.Amount,
            GiveStatPointsEffect points => points.Amount,
            ApplyStatusEffect apply => apply.DurationTicks,
            _ => 0,
        };

    private readonly record struct Planned(
        EffectRequest Request,
        EffectHandler Handler,
        Effect Effect,
        EntityHandle Recipient,
        ulong Seed,
        int RequestIndex
    );

    private readonly record struct ScheduledEffect(
        long ExecuteTick,
        long Sequence,
        EffectRequest Request,
        EntityKey SourceKey,
        EntityKey TargetKey
    );
}
