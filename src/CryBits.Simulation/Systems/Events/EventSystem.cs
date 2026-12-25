using CryBits.Contracts.Movement.Free;
using CryBits.Core.Collections;
using CryBits.Simulation.Systems.Quests;
using CryBits.Simulation.Systems.Inventory;
using CryBits.Simulation.Domain.History;
using CryBits.Core.History;
using CryBits.Simulation.Systems.Chat;
using CryBits.Content.Localization;
using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Conditions;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Effects;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Combat;
using CryBits.Simulation.Systems.Common;
using CryBits.Simulation.Systems.Dialogues;
using CryBits.Simulation.Systems.Progression;
using CryBits.Simulation.Systems.Shops;
using CryBits.Simulation.Systems.Vitals;
using CryBits.Simulation.Systems.Movement;
using CryBits.Simulation.Variables;
using ProgressionComponent = CryBits.Contracts.Components.Progression;
using VitalsComponent = CryBits.Contracts.Components.Vitals;
using MovementComponent = CryBits.Contracts.Components.Movement;

namespace CryBits.Simulation.Systems.Events;

/// <summary>
/// Runs map events: decides which page of each event a player sees, starts pages on their triggers and
/// runs their commands for that player while everyone else keeps playing.
/// </summary>
/// <remarks>
/// A running event is a position in a list of commands, kept in the character's variables. Effects are
/// appended for the <see cref="EffectSystem"/>, which applies them later in the same tick; if it refuses
/// them, the event steps back and can be used again. A player runs one event at a time.
/// </remarks>
[System(
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(EventViews),
        typeof(Position),
        typeof(PlayerProfile),
        typeof(VitalsComponent),
        typeof(ProgressionComponent),
        typeof(InventoryState),
        typeof(EquipmentState),
        typeof(QuestLog),
        typeof(ActiveStatuses),
        typeof(ZoneTransfer),
        typeof(NpcState),
        typeof(MovementComponent),
        typeof(ShopSession),
        typeof(Appearance),
        typeof(NameStyle),
        typeof(TextValues),
    ],
    Writes = [
        typeof(EventViews), typeof(Position), typeof(ShopSession), typeof(HiddenNpcs), typeof(QuestLog),
        typeof(InventoryState), typeof(Appearance), typeof(NameStyle), typeof(TextValues),
    ],
    After = [typeof(MapAreaSystem), typeof(DialogueSystem), typeof(CombatSystem), typeof(CustomVitalsSystem), typeof(LevelRewardSystem)],
    Before = [typeof(EffectSystem)],
    Cadence = 1)]
public sealed partial class EventSystem : ISystem
{
    /// <summary>How close to an event a player must be to use it, in world units.</summary>
    public const int InteractionRange = WorldUnits.PerTile + (WorldUnits.PerTile / 2);

    /// <summary>
    /// How long an event that repeats may keep a player still without asking them anything, in ticks. Past
    /// that it is ended, so a mistake in it cannot lock a character up.
    /// </summary>
    public const int MaxHeldTicks = 30 * 120;

    // How often the pages a player sees are looked at again when nothing of theirs changed.
    private const int ViewCadence = 6;

    // The most steps one event takes in a tick, and without stopping for its player or the clock.
    private const int StepsPerTick = 64;
    private const int StepsWithoutPause = 1000;

    // How long a scene waits for an NPC another player's scene has, before it goes on without moving it.
    private const int TakenWaitTicks = 30 * 20;

    // What joining or changing zone starts waits this long, until the player's program can show it.
    private const int SettleTicks = 30;

    private readonly VariableStore _variables;
    private readonly IPartyQuery? _parties;
    private readonly EventStage _stage;
    private readonly Dictionary<EntityKey, Session> _sessions = [];
    private readonly Dictionary<EventPage, ImmutableArray<EventStep>> _programs = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(Guid Placement, EventPage Page), ImmutableArray<Condition>> _pageConditions = [];
    private readonly List<EventView> _views = [];
    private readonly List<EntityKey> _gone = [];
    private readonly Dictionary<Guid, EventPage> _held = [];
    private readonly HashSet<MapId> _looked = [];
    private readonly List<Guid> _released = [];
    private ContentSnapshot? _content;

    private readonly IInventoryReservationQuery? _reservations;
    private readonly IItemHistoryJournal? _history;
    private readonly IGameDay? _day;

    /// <summary>Initializes the system.</summary>
    /// <param name="variables">Where switches, variables and running events are kept.</param>
    /// <param name="parties">Optional party query for conditions.</param>
    /// <param name="stage">What other systems read to walk characters and keep shops open for events.</param>
    /// <param name="reservations">The trade reservations, so finishing a quest cannot take an offered item.</param>
    /// <param name="history">The item history port, or <see langword="null"/> when history is off.</param>
    /// <param name="day">Optional game day provider for daily event conditions.</param>
    public EventSystem(
        VariableStore? variables = null,
        IPartyQuery? parties = null,
        EventStage? stage = null,
        IInventoryReservationQuery? reservations = null,
        IItemHistoryJournal? history = null,
        IGameDay? day = null)
    {
        _reservations = reservations;
        _history = history;
        _day = day;
        _stage = stage ?? new EventStage();
        _variables = variables ?? new VariableStore();
        _parties = parties;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        if (!ReferenceEquals(_content, context.Content))
        {
            _content = context.Content;
            _programs.Clear();
            _pageConditions.Clear();
            _held.Clear();
            _looked.Clear();
        }

        var tick = context.Tick.Tick.Value;
        foreach (var actor in world.Query<EventViews>())
        {
            if (!world.Has<Position>(actor) || !context.Content.Maps.TryGet(world.Read<Position>(actor).Map, out var content))
            {
                continue;
            }

            var key = world.Entities.Key(actor);
            if (!_sessions.TryGetValue(key, out var session))
            {
                _sessions[key] = session = new Session { Entered = tick };
            }

            session.Seen = tick;
            Play(context, actor, key, content.Definition, session);
        }

        _gone.Clear();
        foreach (var (key, session) in _sessions)
        {
            if (session.Seen != tick)
            {
                _gone.Add(key);
            }
        }

        foreach (var key in _gone)
        {
            _sessions.Remove(key);
            _stage.Release(key);
        }

        Release(context);
    }

    private void Play(in SystemContext context, EntityHandle actor, EntityKey key, MapDefinition map, Session session)
    {
        var world = context.World;
        var views = world.Read<EventViews>(actor);
        var position = world.Read<Position>(actor);
        var arrived = session.Map != map.Id;
        var dead = world.Has<VitalsComponent>(actor) && world.Read<VitalsComponent>(actor).IsDead;

        // A player who is back to a character that stayed in the world has just joined too.
        if (_variables.GetSwitch(VariableScope.Character, key.Value, EventTriggers.Fresh))
        {
            session.Entered = context.Tick.Tick.Value;
            _variables.SetSwitch(VariableScope.Character, key.Value, EventTriggers.Fresh, false);
        }

        if (session.Sighted != actor)
        {
            session.Sighted = actor;
            LoadHidden(context, actor, key);
        }

        if (!dead)
        {
            // Arriving dead is still arriving: it counts once the player is up.
            session.Map = map.Id;
            session.Arriving |= arrived;
        }

        if (map.Events.IsEmpty && views.Count == 0 && !views.Prompt.IsOpen && !HasRun(key)
            && !EventTriggers.TryPeek(_variables, key, out _)
            && (context.Commands is not { } typed || typed.Get<ChatCommand>().IsEmpty))
        {
            return;
        }

        if (arrived
            || views.Map != map.Id
            || session.Dirty
            || (context.Tick.Tick.Value + actor.Index) % ViewCadence == 0)
        {
            session.Dirty = false;
            views = Refresh(context, actor, map, views);
        }

        if (dead)
        {
            // Only what was waiting for the death itself goes on.
            if (IsDying(context, key))
            {
                Advance(context, actor, key, session, views);
            }

            return;
        }

        if (context.Commands is { } commands)
        {
            var interactions = commands.Get<EventInteractCommand>();
            for (var index = 0; index < interactions.Length; index++)
            {
                if (interactions[index].Actor == actor)
                {
                    Interact(context, interactions[index], key, map, views, session);
                }
            }

            var answers = commands.Get<EventAnswerCommand>();
            for (var index = 0; index < answers.Length; index++)
            {
                if (answers[index].Actor == actor)
                {
                    Answer(context, answers[index], key, session, ref views);
                }
            }
        }

        if (context.Commands is { } chat)
        {
            var lines = chat.Get<ChatCommand>();
            var admitted = 0;
            for (var index = 0; index < lines.Length; index++)
            {
                if (lines[index].Actor == actor && lines[index].Channel != ChatChannel.System)
                {
                    // The chat's limit holds for commands too.
                    if (!ChatSystem.TrySanitize(lines[index].Message, out var line)
                        || !SlashLine.IsCommand(context.Content, line.ToString() ?? string.Empty))
                    {
                        continue;
                    }

                    if (++admitted > ChatSystem.MaxMessagesPerTick)
                    {
                        Reject(context, actor, lines[index].Sequence, CommandRejectionReason.RateLimited);
                        continue;
                    }

                    Typed(context, lines[index], key);
                }
            }
        }

        Triggers(context, actor, key, map, views, position, session, arrived);
        Advance(context, actor, key, session, views);
    }

    // The pages the player sees now, written only when they change.
    private EventViews Refresh(in SystemContext context, EntityHandle actor, MapDefinition map, EventViews current)
    {
        _views.Clear();
        for (var index = 0; index < map.Events.Length && index < EventViews.Capacity; index++)
        {
            var placement = map.Events[index];
            if (!context.Content.Definitions.Events.TryGet(placement.Event, out var definition))
            {
                continue;
            }

            // What a refusal stopped halfway stays in reach, whatever the pages say now.
            if (TryParked(context.World.Entities.Key(actor), placement, definition, out var parked))
            {
                _views.Add(new EventView(index, parked.Page));
                continue;
            }

            for (var page = definition.Pages.Length - 1; page >= 0; page--)
            {
                if (PageHolds(context, actor, placement.Key, definition.Pages[page]))
                {
                    _views.Add(new EventView(index, page));
                    break;
                }
            }
        }

        var next = EventViews.Create(map.Id, current.Prompt, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_views));
        Write(context.World, actor, next);
        return next;
    }

    // A run that something happening to a player started has no place; the event itself stands in for one.
    private bool PageHolds(in SystemContext context, EntityHandle actor, Guid copy, EventPage page)
    {
        if (page.Conditions.IsDefaultOrEmpty)
        {
            return true;
        }

        if (!_pageConditions.TryGetValue((copy, page), out var bound))
        {
            _pageConditions[(copy, page)] = bound = EventSelf.Bind(page.Conditions, copy);
        }

        return Holds(context, actor, bound, DeterministicRandom.Create(PageSeed(context, actor, copy)));
    }

    // What must still be true for a page to be the one that runs: its own conditions, and no later page
    // holding. A later page is how an event says "already taken". One that rolls a chance says nothing
    // of the kind and could refuse at random, so it does not count.
    private static ImmutableArray<Condition> PageGate(EventDefinition definition, int page, Guid placement)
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
            if (own.Trigger.IsPlaceless()
                && (other.Trigger != own.Trigger || (other.About.Length > 0 && other.About != own.About)))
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
    private static ulong PageSeed(in SystemContext context, EntityHandle actor, Guid placement) =>
        (ulong)context.World.Entities.Key(actor).Value.GetHashCode() ^ (ulong)placement.GetHashCode();

    private bool Holds(
        in SystemContext context,
        EntityHandle actor,
        ImmutableArray<Condition> conditions,
        DeterministicRandom random)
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
            day: _day);
        return ConditionEvaluator.EvaluateAll(in condition, conditions).Passed;
    }

    private void Interact(
        in SystemContext context,
        in EventInteractCommand command,
        EntityKey key,
        MapDefinition map,
        EventViews views,
        Session session)
    {
        var actor = command.Actor;
        var page = views.PageOf(command.Placement);
        if (page < 0 || command.Placement >= map.Events.Length)
        {
            Reject(context, actor, command.Sequence, CommandRejectionReason.UnknownTarget);
            return;
        }

        var placement = map.Events[command.Placement];
        if (!context.Content.Definitions.Events.TryGet(placement.Event, out var definition)
            || page >= definition.Pages.Length
            || (definition.Pages[page].Trigger != EventTrigger.Talk && !TryParked(key, placement, definition, out _))
            || views.Prompt.IsOpen)
        {
            Reject(context, actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var position = context.World.Read<Position>(actor);
        var from = position.World;
        var area = Area(placement);
        long dx = Math.Max(0, Math.Max(area.X - (long)from.X, from.X - (area.Right - 1)));
        long dy = Math.Max(0, Math.Max(area.Y - (long)from.Y, from.Y - (area.Bottom - 1)));
        if ((dx * dx) + (dy * dy) > (long)InteractionRange * InteractionRange
            || !TalkFacing.Faces(from, position.Facing, area))
        {
            Reject(context, actor, command.Sequence, CommandRejectionReason.OutOfRangeTarget);
            return;
        }

        if (!Start(context, actor, key, placement, definition, page, session, out var reason))
        {
            Reject(context, actor, command.Sequence, reason);
        }
    }

    private bool Start(
        in SystemContext context,
        EntityHandle actor,
        EntityKey key,
        EventPlacement placement,
        EventDefinition definition,
        int page,
        Session session,
        out CommandRejectionReason reason)
    {
        reason = CommandRejectionReason.InvalidState;
        var parked = TryParked(key, placement, definition, out var stopped);
        if (HasRun(key) || (!parked && definition.Pages[page].Commands.IsEmpty))
        {
            return false;
        }

        // The page seen is up to a few ticks old: someone else may have changed the world since.
        if (!parked
            && !Holds(
                context,
                actor,
                PageGate(definition, page, placement.Key),
                DeterministicRandom.Create(PageSeed(context, actor, placement.Key))))
        {
            session.Dirty = true;
            return false;
        }

        if (definition.OneAtATime && IsUsed(placement.Key))
        {
            reason = CommandRejectionReason.Busy;
            return false;
        }

        var run = new EventRun(definition.Id.Value, placement.Key, page, 0, Applied: false);
        if (parked)
        {
            run = stopped;
            _variables.SetText(VariableScope.Character, key.Value, EventRun.ParkedKey(placement.Key), string.Empty);
        }

        return _variables.SetText(VariableScope.Character, key.Value, EventRun.Key, run.Write());
    }

    private static bool OnlyGives(EffectsCommand command) =>
        command.Effects.Any(static effect => effect is GiveItemEffect)
        && !command.Effects.Any(static effect => effect
            is TakeItemEffect or DamageEffect or DrainEffect
            or ChangeVitalEffect { Amount: < 0 }
            or SetVariableEffect { Operation: VariableOperation.Subtract });

    // Starts the oldest thing waiting for this player that still has a page for it.
    private bool TryNext(in SystemContext context, EntityHandle actor, EntityKey key, out EventRun run)
    {
        run = default;
        while (EventTriggers.TryPeek(_variables, key, out var entry))
        {
            EventTriggers.Pop(_variables, key);
            var found = false;
            if (!EventTriggers.TryReadOccurrence(entry, out var id, out var trigger, out var about))
            {
                // A run that was refused earlier goes on from where it stopped, unless it had given
                // nothing yet and its page no longer holds.
                found = EventRun.TryRead(entry, out run)
                    && context.Content.Definitions.Events.TryGet(new ContentId<EventDefinition>(run.Event), out var held)
                    && run.Page < held.Pages.Length
                    && (run.Applied
                        || Holds(
                            context,
                            actor,
                            PageGate(held, run.Page, run.Placement),
                            DeterministicRandom.Create(PageSeed(context, actor, run.Placement))));
            }
            else if (context.Content.Definitions.Events.TryGet(new ContentId<EventDefinition>(id), out var definition))
            {
                // The last page that holds is the one, also when it has nothing to do: that is how an
                // event says "already taken".
                for (var page = definition.Pages.Length - 1; page >= 0; page--)
                {
                    if (definition.Pages[page].Matches(trigger, about)
                        && PageHolds(context, actor, id, definition.Pages[page]))
                    {
                        found = !definition.Pages[page].Commands.IsEmpty;
                        run = new EventRun(id, id, page, 0, Applied: false);
                        break;
                    }
                }
            }

            if (found)
            {
                Save(key, run);
                return true;
            }
        }

        return false;
    }

    private bool IsDying(in SystemContext context, EntityKey key)
    {
        if (TryRun(key, out var run))
        {
            return TryPage(context, run, out var page) && page.Trigger == EventTrigger.Death;
        }

        return EventTriggers.TryPeek(_variables, key, out var entry)
            && EventTriggers.TryReadOccurrence(entry, out _, out var trigger, out _)
            && trigger == EventTrigger.Death;
    }

    private bool TryParked(EntityKey key, EventPlacement placement, EventDefinition definition, out EventRun run) =>
        EventRun.TryRead(
            _variables.GetText(VariableScope.Character, key.Value, EventRun.ParkedKey(placement.Key)), out run)
        && run.Event == definition.Id.Value
        && run.Page < definition.Pages.Length;

    // Whether any player of this zone is running the copy.
    private bool IsUsed(Guid placement)
    {
        foreach (var other in _sessions.Keys)
        {
            if (TryRun(other, out var run) && run.Placement == placement)
            {
                return true;
            }
        }

        return false;
    }

    private void Answer(
        in SystemContext context,
        in EventAnswerCommand command,
        EntityKey key,
        Session session,
        ref EventViews views)
    {
        var actor = command.Actor;
        if (!views.Prompt.IsOpen
            || command.Step != views.Prompt.Step
            || !TryRun(key, out var run)
            || !TryProgram(context, run, out var program)
            || run.Step != command.Step
            || run.Step >= program.Length)
        {
            Reject(context, actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var step = program[run.Step];
        int next;
        switch (step.Command)
        {
            case SayCommand when command.Choice == EventAnswerCommand.Continue:
                next = run.Step + 1;
                break;
            case ChoicesCommand when (uint)command.Choice < (uint)step.Targets.Length
                && (views.Prompt.Choices & (1 << command.Choice)) != 0:
                next = step.Targets[command.Choice];
                break;
            default:
                Reject(context, actor, command.Sequence, CommandRejectionReason.InvalidState);
                return;
        }

        Save(key, run with { Step = next });
        session.Taken = 0;
        views = views.WithPrompt(default);
        Write(context.World, actor, views);
    }

    private void Triggers(
        in SystemContext context,
        EntityHandle actor,
        EntityKey key,
        MapDefinition map,
        EventViews views,
        in Position position,
        Session session,
        bool arrived)
    {
        if (arrived)
        {
            session.Standing.Clear();
        }

        var welcoming = session.Arriving && session.IsSettled(context.Tick.Tick.Value) && !HasRun(key);
        if (welcoming)
        {
            session.Arriving = false;
        }

        for (var index = 0; index < map.Events.Length; index++)
        {
            var placement = map.Events[index];
            if (welcoming
                && views.PageOf(index) is >= 0 and var seen
                && context.Content.Definitions.Events.TryGet(placement.Event, out var welcome)
                && seen < welcome.Pages.Length
                && welcome.Pages[seen].Trigger == EventTrigger.Arrive)
            {
                // One event runs at a time: a second one here waits for the next arrival.
                Start(context, actor, key, placement, welcome, seen, session, out _);
            }

            var inside = Area(placement).Contains(position.World);
            var was = session.Standing.Contains(placement.Key);
            if (inside == was)
            {
                continue;
            }

            if (inside)
            {
                session.Standing.Add(placement.Key);
            }
            else
            {
                session.Standing.Remove(placement.Key);
            }

            // Arriving on an event does not set it off: only walking onto or off it does. What a release
            // page does is not this player's to do: it happens when the last one is gone.
            if ((!inside
                    && context.Content.Definitions.Events.TryGet(placement.Event, out var left)
                    && ReleasePage(left) is not null)
                || arrived
                || views.PageOf(index) is not (>= 0 and var page)
                || !context.Content.Definitions.Events.TryGet(placement.Event, out var definition)
                || page >= definition.Pages.Length
                || definition.Pages[page].Trigger != (inside ? EventTrigger.Enter : EventTrigger.Leave))
            {
                continue;
            }

            Start(context, actor, key, placement, definition, page, session, out _);
        }
    }

    // A page run on leaving that only sets world switches, asking nothing but how those switches stand,
    // describes what holds while someone stands there.
    private static EventPage? ReleasePage(EventDefinition definition)
    {
        foreach (var page in definition.Pages)
        {
            if (page.Trigger == EventTrigger.Leave
                && !page.Commands.IsDefaultOrEmpty
                && page.Commands.All(static command => command is EffectsCommand effects
                    && effects.Effects.All(static effect => effect is SetVariableEffect
                    {
                        Scope: VariableScope.World,
                        Operation: VariableOperation.Set,
                        AmountFormula: null,
                    }))
                && page.Conditions.All(condition => condition is VariableCondition { Scope: VariableScope.World } check
                    && Writes(page, check.Key)))
            {
                return page;
            }
        }

        return null;
    }

    // Who is on a plate is looked at, not remembered from their steps, so that leaving by disconnect, warp
    // or death releases it too. A map is also looked at once when its first player arrives, which releases
    // what was held when the server or the zone stopped.
    private void Release(in SystemContext context)
    {
        foreach (var actor in context.World.Query<EventViews>())
        {
            if (!context.World.Has<Position>(actor)
                || !context.Content.Maps.TryGet(context.World.Read<Position>(actor).Map, out var content))
            {
                continue;
            }

            var map = content.Definition;
            var first = _looked.Add(map.Id);
            foreach (var placement in map.Events)
            {
                if (context.Content.Definitions.Events.TryGet(placement.Event, out var definition)
                    && ReleasePage(definition) is { } page
                    && (first || IsStoodOn(placement.Key)))
                {
                    _held[placement.Key] = page;
                }
            }
        }

        _released.Clear();
        foreach (var (placement, _) in _held)
        {
            if (!IsStoodOn(placement))
            {
                _released.Add(placement);
            }
        }

        foreach (var placement in _released)
        {
            var page = _held[placement];
            _held.Remove(placement);
            foreach (var command in page.Commands)
            {
                foreach (var effect in ((EffectsCommand)command).Effects)
                {
                    // Another plate of the same switch may still be stood on.
                    var set = (SetVariableEffect)effect;
                    if (!_held.Any(other => IsStoodOn(other.Key) && Writes(other.Value, set.Key)))
                    {
                        _ = _variables.SetNumber(VariableScope.World, Guid.Empty, set.Key, set.Value);
                    }
                }
            }
        }
    }

    private bool IsStoodOn(Guid placement)
    {
        foreach (var session in _sessions.Values)
        {
            if (session.Standing.Contains(placement))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Writes(EventPage page, string key) => page.Commands.Any(command =>
        ((EffectsCommand)command).Effects.Any(effect => ((SetVariableEffect)effect).Key == key));

    private void Advance(
        in SystemContext context,
        EntityHandle actor,
        EntityKey key,
        Session session,
        EventViews views)
    {
        if (!TryRun(key, out var run)
            && !(session.IsSettled(context.Tick.Tick.Value) && TryNext(context, actor, key, out run)))
        {
            if (views.Prompt.IsOpen)
            {
                Write(context.World, actor, views.WithPrompt(default));
            }

            return;
        }

        if (!TryProgram(context, run, out var program) || !TryPage(context, run, out var page))
        {
            End(key, session);
            Write(context.World, actor, views.WithPrompt(default));
            return;
        }

        if (session.HeldSince >= 0 && session.Looped && context.Tick.Tick.Value - session.HeldSince > MaxHeldTicks)
        {
            End(key, session);
            Write(context.World, actor, views.WithPrompt(default));
            Reject(context, actor, 0, CommandRejectionReason.RateLimited);
            return;
        }

        for (var taken = 0; taken < StepsPerTick; taken++)
        {
            if (run.Step >= program.Length)
            {
                End(key, session);
                return;
            }

            if (++session.Taken > StepsWithoutPause)
            {
                // A loop that never stops for its player or the clock is a mistake in the event.
                End(key, session);
                Reject(context, actor, 0, CommandRejectionReason.RateLimited);
                return;
            }

            var step = program[run.Step];
            if (page.Trigger == EventTrigger.ChatCommand && step.Command is { } shown)
            {
                Remember(key, shown);
            }

            switch (step.Command)
            {
                case null:
                    // Only the end of a repeat jumps back.
                    session.Looped |= step.Jump <= run.Step;
                    run = run with { Step = step.Jump };
                    break;
                case IfCommand branch:
                    var random = ConditionRandom.For(context, actor, (uint)run.Step);
                    run = run with
                    {
                        Step = Holds(context, actor, EventSelf.Bind(branch.Conditions, run.Placement), random)
                            ? run.Step + 1
                            : step.Jump,
                    };
                    break;
                case SayCommand:
                    ShownValues.Refresh(context, actor, TextCodes.Keys(step.Command), _variables);
                    Ask(context, actor, run, 0, views);
                    session.HeldSince = -1;
                    session.Looped = false;
                    Save(key, run);
                    session.Taken = 0;
                    return;
                case ChoicesCommand question:
                    var offered = 0;
                    for (var choice = 0; choice < question.Choices.Length; choice++)
                    {
                        var seed = ConditionRandom.For(context, actor, (uint)choice);
                        if (Holds(context, actor, EventSelf.Bind(question.Choices[choice].Conditions, run.Placement), seed))
                        {
                            offered |= 1 << choice;
                        }
                    }

                    if (offered == 0)
                    {
                        End(key, session);
                        return;
                    }

                    if (views.Prompt.Choices != 0 && views.Prompt.Step == run.Step)
                    {
                        offered = views.Prompt.Choices;
                    }

                    ShownValues.Refresh(context, actor, TextCodes.Keys(question), _variables);
                    Ask(context, actor, run, offered, views);
                    session.HeldSince = -1;
                    session.Looped = false;
                    Save(key, run);
                    session.Taken = 0;
                    return;
                case WaitCommand wait:
                    var now = context.Tick.Tick.Value;
                    if (session.WaitStep != run.Step)
                    {
                        session.WaitStep = run.Step;
                        session.ResumeAt = now + wait.Ticks;
                    }

                    if (now < session.ResumeAt)
                    {
                        Pause(context, actor, session, run, page.HoldsPlayer, views);
                        Save(key, run);
                        session.Taken = 0;
                        return;
                    }

                    session.WaitStep = -1;
                    run = run with { Step = run.Step + 1 };
                    break;
                case VisualCommand visual:
                    ShowVisual(context, actor, run.Placement, visual);
                    run = run with { Step = run.Step + 1 };
                    break;
                case NoticeCommand or SoundCommand or MusicCommand:
                    context.Events?.Emit(new EventCueEvent(
                        actor, new ContentId<EventDefinition>(run.Event),
                        run.Page,
                        run.Step,
                        context.Tick.Tick,
                        ShownValues.Of(context, actor, TextCodes.Keys(step.Command), _variables)));
                    run = run with { Step = run.Step + 1 };
                    break;
                case LookCommand look:
                    Dress(context, actor, look);
                    run = run with { Step = run.Step + 1 };
                    break;
                case TitleCommand title:
                    Rename(context, actor, key, title.Title, color: null);
                    run = run with { Step = run.Step + 1 };
                    break;
                case NameColorCommand named:
                    var packed = named.Color is { } tint
                        ? 0xFF000000u | ((uint)tint.R << 16) | ((uint)tint.G << 8) | tint.B
                        : 0u;
                    Rename(context, actor, key, title: null, packed);
                    run = run with { Step = run.Step + 1 };
                    break;
                case QuestCommand quest:
                    Quest(context, actor, quest);
                    run = run with { Step = run.Step + 1 };
                    break;
                case HideNpcCommand hide:
                    Hide(context, actor, key, hide);
                    run = run with { Step = run.Step + 1 };
                    break;
                case SpawnNpcCommand or RemoveNpcCommand:
                    AskNpcs(context, actor, run.Placement, step.Command);
                    run = run with { Step = run.Step + 1 };

                    // They come at the end of the tick, so a command about them waits for the next.
                    Pause(context, actor, session, run, page.HoldsPlayer, views);
                    Save(key, run);
                    return;
                case ShopCommand shop:
                    OpenShop(context, actor, shop);
                    run = run with { Step = run.Step + 1 };
                    break;
                case FaceCommand face:
                    if (WaitsFor(context, actor, key, session, face.Npc))
                    {
                        Pause(context, actor, session, run, page.HoldsPlayer, views);
                        Save(key, run);
                        session.Taken = 0;
                        return;
                    }

                    Face(context, actor, key, run.Placement, face);
                    run = run with { Step = run.Step + 1 };
                    break;
                case WalkCommand walk:
                    if (Walking(context, actor, key, session, run.Step, walk))
                    {
                        // A player being walked is held, or their own program would walk them elsewhere.
                        Pause(context, actor, session, run, walk.Npc.IsEmpty || page.HoldsPlayer, views);
                        Save(key, run);
                        session.Taken = 0;
                        return;
                    }

                    run = run with { Step = run.Step + 1 };
                    break;
                // Nothing reaches the dead, so what a death event gives waits until they are up.
                case EffectsCommand or QuestCommand when context.World.Has<VitalsComponent>(actor)
                    && context.World.Read<VitalsComponent>(actor).IsDead:
                    Save(key, run);
                    session.Taken = 0;
                    return;
                case EffectsCommand effects:
                    Pause(context, actor, session, run, page.HoldsPlayer, views);
                    Apply(context, actor, key, session, run, effects, context.World.Read<EventViews>(actor));
                    return;
                default:
                    End(key, session);
                    return;
            }
        }

        Pause(context, actor, session, run, page.HoldsPlayer, views);
        Save(key, run);
    }

    // An open prompt is what makes a player stand still; one without text shows nothing.
    private static void Pause(
        in SystemContext context, EntityHandle actor, Session session, in EventRun run, bool hold, EventViews views)
    {
        if (!hold)
        {
            session.HeldSince = -1;
            session.Looped = false;
        }
        else if (session.HeldSince < 0)
        {
            session.HeldSince = context.Tick.Tick.Value;
        }

        Write(context.World, actor, views.WithPrompt(
            hold ? new EventPrompt(new ContentId<EventDefinition>(run.Event), run.Page, run.Step, 0) : default));
    }

    private static string HiddenKey(ContentId<NpcDefinition> npc) =>
        string.Create(CultureInfo.InvariantCulture, $"npc_hidden.{npc.Value:N}");

    // What a character has hidden is kept with its variables; the component is what other systems read.
    private void LoadHidden(in SystemContext context, EntityHandle actor, EntityKey key)
    {
        if (!context.World.Components.TryGet<HiddenNpcs>(out _) || !context.World.Has<HiddenNpcs>(actor))
        {
            return;
        }

        var hidden = default(HiddenNpcs);
        foreach (var npc in context.Content.Definitions.Npcs.All)
        {
            if (_variables.GetSwitch(VariableScope.Character, key.Value, HiddenKey(npc.Id)))
            {
                hidden.TryHide(npc.Id);
            }
        }

        if (hidden.Count > 0 || context.World.Read<HiddenNpcs>(actor).Count > 0)
        {
            Write(context.World, actor, hidden);
        }
    }

    // A look of another class changes nothing.
    private static void Dress(in SystemContext context, EntityHandle actor, LookCommand command)
    {
        var world = context.World;
        if (world.Has<PlayerProfile>(actor)
            && world.Has<Appearance>(actor)
            && context.Content.Definitions.Classes.TryGet(world.Read<PlayerProfile>(actor).Class, out var owner)
            && owner.TryGetLook(command.Look.Value, out _)
            && world.Read<Appearance>(actor).Look != command.Look)
        {
            using var write = world.Write<Appearance>(actor);
            write.Value = write.Value with { Look = command.Look };
        }
    }

    // A null argument leaves that part as it is. Variables remember it with the character.
    private void Rename(
        in SystemContext context, EntityHandle actor, EntityKey key, LocalizationKey? title, uint? color)
    {
        var world = context.World;
        if (!world.Components.TryGet<NameStyle>(out _) || !world.Has<NameStyle>(actor))
        {
            return;
        }

        var next = world.Read<NameStyle>(actor);
        if (title is { } words
            && _variables.SetText(VariableScope.Character, key.Value, NameStyle.TitleVariable, words.Value ?? string.Empty))
        {
            next = next with { Title = FixedString64.From(words.Value ?? string.Empty) };
        }

        if (color is { } tint
            && _variables.SetNumber(VariableScope.Character, key.Value, NameStyle.ColorVariable, tint))
        {
            next = next with { Color = tint };
        }

        if (next != world.Read<NameStyle>(actor))
        {
            using var write = world.Write<NameStyle>(actor);
            write.Value = next;
        }
    }

    private void Quest(in SystemContext context, EntityHandle actor, QuestCommand command)
    {
        CommandRejectionReason reason;
        if (!command.Finish)
        {
            if (QuestHandIn.TryPrepareStart(context, actor, command.Quest, _variables, _parties, out var started, out reason, _day))
            {
                QuestHandIn.Commit(context, actor, null, started, 0, _history);
            }

            return;
        }

        if (QuestHandIn.TryPrepareFinish(
                context, actor, command.Quest, _reservations, _variables, _parties,
                out var inventory, out var log, out var experience, out reason, _day))
        {
            QuestHandIn.Commit(context, actor, inventory, log, experience, _history);
        }
        else if (reason is CommandRejectionReason.InventoryFull or CommandRejectionReason.ReservationConflict)
        {
            // Worth telling: making room lets the next use hand it in.
            Reject(context, actor, 0, reason);
        }
    }

    private void Hide(in SystemContext context, EntityHandle actor, EntityKey key, HideNpcCommand command)
    {
        if (!context.World.Components.TryGet<HiddenNpcs>(out _) || !context.World.Has<HiddenNpcs>(actor))
        {
            return;
        }

        var hidden = context.World.Read<HiddenNpcs>(actor);
        if (!command.Hidden)
        {
            hidden.Show(command.Npc);
        }
        else if (!hidden.TryHide(command.Npc))
        {
            Reject(context, actor, 0, CommandRejectionReason.RateLimited);
            return;
        }

        if (_variables.SetSwitch(VariableScope.Character, key.Value, HiddenKey(command.Npc), command.Hidden))
        {
            Write(context.World, actor, hidden);
        }
    }

    private void AskNpcs(in SystemContext context, EntityHandle actor, Guid placement, EventCommand command)
    {
        var map = context.World.Read<Position>(actor).Map;
        switch (command)
        {
            case SpawnNpcCommand spawn when TryCentre(context, map, placement, out var centre):
                _stage.Spawn(
                    placement, spawn.Npc, spawn.Count, map, new Position(map, centre, Direction.Down).Tile);
                break;
            case RemoveNpcCommand remove:
                _stage.Remove(map, remove.Npc);
                break;
        }
    }

    private void OpenShop(in SystemContext context, EntityHandle actor, ShopCommand command)
    {
        if (ShopSystem.TryOpenCounter(
                context.World,
                context.Content,
                actor,
                command.Shop,
                _stage,
                out var reason,
                WorldTime.Hour(context),
                _variables,
                _parties,
                context.Tick,
                _day))
        {
            context.Events?.Emit(new ShopOpenedEvent(actor, command.Shop, context.Tick.Tick));
        }
        else
        {
            Reject(context, actor, 0, reason);
        }
    }

    private static void ShowVisual(
        in SystemContext context, EntityHandle actor, Guid placement, VisualCommand command)
    {
        var world = context.World;
        if (context.Events is not { } events || !context.Content.Definitions.VisualEffects.TryGet(command.Visual, out _))
        {
            return;
        }

        var position = world.Read<Position>(actor);
        var entity = actor;
        var at = position.World;
        if (command.AtEvent)
        {
            if (!TryCentre(context, position.Map, placement, out at))
            {
                return;
            }

            entity = EntityHandle.None;
        }
        else if (!command.Npc.IsEmpty)
        {
            if (!TryCast(context, actor, command.Npc, out entity))
            {
                return;
            }

            at = world.Read<Position>(entity).World;
        }

        events.Emit(new VisualCueEvent(entity, command.Visual, position.Map, at, context.Tick.Tick));
    }

    // The middle of an event copy on a map.
    private static bool TryCentre(in SystemContext context, MapId map, Guid placement, out WorldPosition centre)
    {
        centre = default;
        if (!context.Content.Maps.TryGet(map, out var content)
            || content.Definition.Events.FirstOrDefault(one => one.Key == placement) is not { } place)
        {
            return false;
        }

        var area = Area(place);
        centre = new WorldPosition(area.X + (area.Width / 2), area.Y + (area.Height / 2));
        return true;
    }

    // Who a command moves: the player, or the closest living NPC of the kind on their map.
    private static bool TryCast(
        in SystemContext context, EntityHandle actor, ContentId<NpcDefinition> npc, out EntityHandle cast)
    {
        var world = context.World;
        cast = actor;
        if (npc.IsEmpty)
        {
            return true;
        }

        var from = world.Read<Position>(actor);
        cast = EntityHandle.None;
        var closest = long.MaxValue;
        foreach (var other in world.Query<NpcState>())
        {
            if (world.Read<NpcState>(other).Definition != npc
                || NpcSight.Apart(world, actor, other)
                || !world.Has<Position>(other)
                || (world.Has<VitalsComponent>(other) && world.Read<VitalsComponent>(other).IsDead))
            {
                continue;
            }

            var at = world.Read<Position>(other);
            var distance = at.World.DistanceSquared(from.World);
            if (at.Map == from.Map && distance < closest)
            {
                closest = distance;
                cast = other;
            }
        }

        return cast != EntityHandle.None;
    }

    // An NPC belongs to the first scene that moves it until that scene ends.
    private bool WaitsFor(
        in SystemContext context, EntityHandle actor, EntityKey key, Session session, ContentId<NpcDefinition> npc)
    {
        if (npc.IsEmpty || !TryCast(context, actor, npc, out var cast) || !_stage.IsTaken(cast, key))
        {
            session.TakenSince = -1;
            return false;
        }

        var now = context.Tick.Tick.Value;
        if (session.TakenSince < 0)
        {
            session.TakenSince = now;
        }

        return now - session.TakenSince < TakenWaitTicks;
    }

    private bool Walking(
        in SystemContext context, EntityHandle actor, EntityKey key, Session session, int step, WalkCommand command)
    {
        var world = context.World;
        var now = context.Tick.Tick.Value;
        if (session.WalkStep != step)
        {
            if (WaitsFor(context, actor, key, session, command.Npc))
            {
                return true;
            }

            // Still taken after the wait: the scene goes on without this walk.
            if (!TryCast(context, actor, command.Npc, out var cast)
                || _stage.IsTaken(cast, key)
                || !world.Has<MovementComponent>(cast))
            {
                return false;
            }

            var from = world.Read<Position>(cast);
            var length = command.Tiles * WorldUnits.PerTile;
            var target = command.Direction switch
            {
                Direction.Up => new WorldPosition(from.World.X, from.World.Y - length),
                Direction.Down => new WorldPosition(from.World.X, from.World.Y + length),
                Direction.Left => new WorldPosition(from.World.X - length, from.World.Y),
                _ => new WorldPosition(from.World.X + length, from.World.Y),
            };
            _stage.Walk(cast, key, from.Map, from.World, target, goesBack: cast != actor);
            session.WalkStep = step;
            session.Walker = cast;

            // Twice the time the way takes, so something that slows forever cannot hold the scene.
            session.ResumeAt = now + (2L * length / Math.Max(1, context.Content.Rules.Movement.WalkUnitsPerTick)) + 30;
            return true;
        }

        if (now < session.ResumeAt
            && _stage.TryGetWalk(session.Walker, out var walk)
            && walk.Owner == key
            && !walk.Arrived)
        {
            return true;
        }

        // Another scene may have the NPC by now, and its walk is not ours to end.
        if (_stage.TryGetWalk(session.Walker, out var ended) && ended.Owner == key)
        {
            _stage.Arrive(session.Walker, keep: session.Walker != actor);
        }

        session.WalkStep = -1;
        return false;
    }

    private void Face(
        in SystemContext context, EntityHandle actor, EntityKey key, Guid placement, FaceCommand command)
    {
        var world = context.World;
        if (!TryCast(context, actor, command.Npc, out var cast) || _stage.IsTaken(cast, key))
        {
            return;
        }

        var position = world.Read<Position>(cast);
        var facing = command.Direction;
        if (facing == Direction.None)
        {
            var other = world.Read<Position>(actor).World;
            if (cast == actor && !TryCentre(context, position.Map, placement, out other))
            {
                return;
            }

            var x = other.X - position.World.X;
            var y = other.Y - position.World.Y;
            facing = Math.Abs(x) > Math.Abs(y)
                ? (x < 0 ? Direction.Left : Direction.Right)
                : (y < 0 ? Direction.Up : Direction.Down);
        }

        if (cast != actor)
        {
            // Kept where it is, so it does not turn away while the scene goes on.
            _stage.Walk(cast, key, position.Map, position.World, position.World, goesBack: true);
            _stage.Arrive(cast, keep: true);
        }

        if (position.Facing != facing)
        {
            using var write = world.Write<Position>(cast);
            write.Value = position with { Facing = facing };
        }
    }

    private void Apply(
        in SystemContext context,
        EntityHandle actor,
        EntityKey key,
        Session session,
        EventRun run,
        EffectsCommand command,
        EventViews views)
    {
        if (context.Commands is not { } commands)
        {
            return;
        }

        var next = run with { Step = run.Step + 1, Applied = true };
        // Until the run has given something, it only may while its page still holds: another player, in
        // this same tick or while this one was away, may have taken what the page offers.
        var gate = ImmutableArray<Condition>.Empty;
        if (!run.Applied
            && context.Content.Definitions.Events.TryGet(new ContentId<EventDefinition>(run.Event), out var definition)
            && run.Page < definition.Pages.Length)
        {
            gate = PageGate(definition, run.Page, run.Placement);
        }

        var typedCommand = TryPage(context, run, out var own) && own.Trigger == EventTrigger.ChatCommand;
        var action = new EffectAction(0, gate, PageSeed(context, actor, run.Placement))
        {
            Actor = actor,

            // Nothing moved, so the event stays before this command. Had it already given something, it
            // is kept there for the next use; otherwise it simply starts over.
            OnRefused = () =>
            {
                if (typedCommand)
                {
                    // A command is not kept for later: the player types it again.
                    if (!run.Applied && !_variables.GetSwitch(VariableScope.Character, key.Value, Shown))
                    {
                        _variables.SetNumber(VariableScope.Character, key.Value, CooldownKey(run.Event), 0);
                    }
                }
                else if (run.Placement == run.Event)
                {
                    // Only a full bag is cured by waiting. Anything that costs is not kept: it would be
                    // charged long after what caused it.
                    if (OnlyGives(command))
                    {
                        EventTriggers.Hold(_variables, key, run.Write());
                    }
                    else
                    {
                        EventTriggers.Dropped(key, run.Write(), "it could not be applied");
                    }
                }
                else if (run.Applied)
                {
                    _variables.SetText(
                        VariableScope.Character, key.Value, EventRun.ParkedKey(run.Placement), run.Write());
                }

                End(key, session);
            },
        };

        Save(key, next);
        session.Dirty = true;
        foreach (var effect in command.Effects)
        {
            var source = effect is DamageEffect or DrainEffect ? EntityHandle.None : actor;
            commands.Add(new EffectRequest(source, actor, EventSelf.Bind(effect, run.Placement), Action: action));
        }
    }

    private void Ask(in SystemContext context, EntityHandle actor, in EventRun run, int offered, EventViews views)
    {
        var prompt = new EventPrompt(new ContentId<EventDefinition>(run.Event), run.Page, run.Step, offered);
        if (views.Prompt != prompt)
        {
            Write(context.World, actor, views.WithPrompt(prompt));
        }
    }

    private static bool TryPage(in SystemContext context, in EventRun run, out EventPage page)
    {
        page = null!;
        if (!context.Content.Definitions.Events.TryGet(new ContentId<EventDefinition>(run.Event), out var definition)
            || run.Page >= definition.Pages.Length)
        {
            return false;
        }

        page = definition.Pages[run.Page];
        return true;
    }

    private bool TryProgram(in SystemContext context, in EventRun run, out ImmutableArray<EventStep> program)
    {
        program = [];
        if (!TryPage(context, run, out var page))
        {
            return false;
        }

        if (!_programs.TryGetValue(page, out program))
        {
            _programs[page] = program = EventProgram.Compile(page.Commands, context.Content.Definitions.Events);
        }

        return true;
    }

    private bool HasRun(EntityKey key) => TryRun(key, out _);

    private bool TryRun(EntityKey key, out EventRun run)
    {
        run = default;
        return _variables.TryGet(VariableScope.Character, key.Value, EventRun.Key, out var value)
            && EventRun.TryRead(value.TextValue, out run);
    }

    private void Save(EntityKey key, in EventRun run) =>
        _variables.SetText(VariableScope.Character, key.Value, EventRun.Key, run.Write());

    private void End(EntityKey key, Session session)
    {
        _stage.Release(key);
        session.WalkStep = -1;
        session.TakenSince = -1;
        session.HeldSince = -1;
        session.Looped = false;
        _variables.SetText(VariableScope.Character, key.Value, EventRun.Key, string.Empty);
        session.Taken = 0;
        session.WaitStep = -1;
        session.Dirty = true;
    }

    private static WorldRect Area(EventPlacement placement) => new(
        placement.Position.X * WorldUnits.PerTile,
        placement.Position.Y * WorldUnits.PerTile,
        placement.Width * WorldUnits.PerTile,
        placement.Height * WorldUnits.PerTile);

    private static void Write(World world, EntityHandle actor, in HiddenNpcs hidden)
    {
        using var write = world.Write<HiddenNpcs>(actor);
        write.Value = hidden;
    }

    private static void Write(World world, EntityHandle actor, in EventViews views)
    {
        if (world.Read<EventViews>(actor) != views)
        {
            using var write = world.Write<EventViews>(actor);
            write.Value = views;
        }
    }

    private static void Reject(in SystemContext context, EntityHandle actor, uint sequence, CommandRejectionReason reason) =>
        context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));

    // What is not worth saving: it is rebuilt after a relog, and the event goes on from its saved step.
    private sealed class Session
    {
        public long Seen;
        public long Entered;
        public MapId Map;
        public bool Dirty;

        // Whose hidden NPCs were read from the variables; a player back in the zone is a new entity.
        public EntityHandle Sighted = EntityHandle.None;

        // Kept until no run is active: the door that brought the player may still be running.
        public bool Arriving { get; set; }
        public int Taken;
        public int WaitStep = -1;
        public int WalkStep = -1;
        public EntityHandle Walker;
        public long TakenSince = -1;
        public long HeldSince = -1;
        public bool Looped;
        public long ResumeAt;
        public readonly HashSet<Guid> Standing = [];

        public bool IsSettled(long tick) => tick - Entered >= SettleTicks;
    }
}
