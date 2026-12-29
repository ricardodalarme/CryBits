using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Maps;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Events;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Events;

/// <summary>Decides which page of an event each player sees and what it takes for that page to hold.</summary>
internal sealed class EventPages
{
    private readonly VariableStore _variables;
    private readonly EventStateStore _state;
    private readonly IPartyQuery? _parties;
    private readonly IGameDay? _day;
    private readonly QuestHistoryStore? _questHistory;
    private readonly Dictionary<(Guid Placement, EventPage Page), ImmutableArray<Condition>> _conditions = [];
    private readonly List<EventView> _views = [];

    internal EventPages(
        VariableStore variables,
        EventStateStore state,
        IPartyQuery? parties,
        IGameDay? day,
        QuestHistoryStore? questHistory = null
    )
    {
        _variables = variables;
        _state = state;
        _parties = parties;
        _day = day;
        _questHistory = questHistory;
    }

    internal void Reset() => _conditions.Clear();

    // The pages the player sees now, written only when they change.
    internal EventViews Refresh(in SystemContext context, EntityHandle actor, MapDefinition map, EventViews current)
    {
        var key = context.World.Entities.Key(actor);
        _views.Clear();
        for (var index = 0; index < map.Events.Length && index < EventViews.Capacity; index++)
        {
            var placement = map.Events[index];
            if (!context.Content.Definitions.Events.TryGet(placement.Event, out var definition))
            {
                continue;
            }

            // What a refusal stopped halfway stays in reach, whatever the pages say now.
            if (TryParked(key, placement, definition, out var parked))
            {
                _views.Add(new EventView(index, parked.Page));
                continue;
            }

            for (var page = definition.Pages.Length - 1; page >= 0; page--)
            {
                if (PageHolds(in context, actor, placement.Key, definition.Pages[page]))
                {
                    _views.Add(new EventView(index, page));
                    break;
                }
            }
        }

        var next = EventViews.Create(
            map.Id,
            current.Prompt,
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_views)
        );
        Write(context.World, actor, next);
        return next;
    }

    // A run that something happening to a player started has no place; the event itself stands in for one.
    internal bool PageHolds(in SystemContext context, EntityHandle actor, Guid copy, EventPage page)
    {
        if (page.Conditions.IsDefaultOrEmpty)
        {
            return true;
        }

        if (!_conditions.TryGetValue((copy, page), out var bound))
        {
            _conditions[(copy, page)] = bound = EventSelf.Bind(page.Conditions, copy);
        }

        return Holds(in context, actor, bound, DeterministicRandom.Create(Seed(in context, actor, copy)));
    }

    // What must still be true for a page to be the one that runs: its own conditions, and no later page
    // holding. A later page is how an event says "already taken". One that rolls a chance says nothing
    // of the kind and could refuse at random, so it does not count.
    internal static ImmutableArray<Condition> Gate(EventDefinition definition, int page, Guid placement)
    {
        var gate = ImmutableArray.CreateBuilder<Condition>();
        if (!definition.Pages[page].Conditions.IsDefaultOrEmpty)
        {
            gate.AddRange(EventSelf.Bind(definition.Pages[page].Conditions, placement));
        }

        var own = definition.Pages[page];
        for (var later = page + 1; later < definition.Pages.Length; later++)
        {
            // For something that happens to a player, only a later page about the same thing takes over.
            var other = definition.Pages[later];
            if (
                own.Trigger.IsPlaceless()
                && (other.Trigger != own.Trigger || (other.About.Length > 0 && other.About != own.About))
            )
            {
                continue;
            }

            var conditions = definition.Pages[later].Conditions;
            conditions = conditions.IsDefaultOrEmpty ? [] : EventSelf.Bind(conditions, placement);
            if (!conditions.Any(static condition => condition is ChanceCondition))
            {
                gate.Add(new NoneCondition([new AllCondition(conditions)]));
            }
        }

        return gate.ToImmutable();
    }

    // A page seen must not flicker, so a chance condition rolls the same for one player and copy.
    internal static ulong Seed(in SystemContext context, EntityHandle actor, Guid placement) =>
        (ulong)context.World.Entities.Key(actor).Value.GetHashCode() ^ (ulong)placement.GetHashCode();

    internal bool Holds(
        in SystemContext context,
        EntityHandle actor,
        ImmutableArray<Condition> conditions,
        DeterministicRandom random
    )
    {
        if (conditions.IsDefaultOrEmpty)
        {
            return true;
        }

        var condition = new ConditionContext(
            context.World,
            context.Content,
            actor,
            variables: _variables,
            parties: _parties,
            random: random,
            tick: context.Tick,
            day: _day,
            questHistory: _questHistory
        );
        return ConditionEvaluator.EvaluateAll(in condition, conditions).Passed;
    }

    internal bool TryParked(EntityKey key, EventPlacement placement, EventDefinition definition, out EventRun run) =>
        EventRun.TryRead(_state.GetText(key.Value, EventRun.ParkedKey(placement.Key)), out run)
        && run.Event == definition.Id.Value
        && run.Page < definition.Pages.Length;

    private static void Write(World world, EntityHandle actor, EventViews views)
    {
        if (world.Read<EventViews>(actor) != views)
        {
            using var write = world.Write<EventViews>(actor);
            write.Value = views;
        }
    }
}
