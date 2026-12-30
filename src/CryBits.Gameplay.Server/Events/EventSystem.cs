using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Maps;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Collections;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Cutscenes;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Cutscenes;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Events;

/// <summary>
/// Runs map events: decides which page of each event a player sees, starts pages on their triggers and
/// runs their commands for that player while everyone else keeps playing.
/// </summary>
/// <remarks>
/// A running event is a position in a list of commands, kept in the character's variables. Each command
/// is run by a handler, which may wait with a small saved state. Effects are appended for the
/// <see cref="Effects.EffectSystem"/>, which applies them later in the same tick; if it refuses them, the
/// event steps back and can be used again. A player runs one event at a time.
/// </remarks>
[System(
    Name = "rpg.events",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(EventViews),
        typeof(Position),
        typeof(PlayerProfile),
        typeof(VitalPools),
        typeof(ProgressionState),
        typeof(InventoryState),
        typeof(EquipmentState),
        typeof(QuestLog),
        typeof(ActiveStatuses),
        typeof(ZoneTransfer),
        typeof(NpcState),
        typeof(MovementState),
        typeof(Appearance),
        typeof(NameStyle),
        typeof(TextValues),
        typeof(CutsceneWatch),
    ],
    Writes = [
        typeof(EventViews),
        typeof(Position),
        typeof(HiddenNpcs),
        typeof(QuestLog),
        typeof(InventoryState),
        typeof(Appearance),
        typeof(NameStyle),
        typeof(TextValues),
        typeof(CutsceneWatch),
    ],
    RunsAfter = ["rpg.map_area", "rpg.dialogue", "rpg.combat", "rpg.custom_vitals", "rpg.level_rewards"],
    RunsBefore = ["rpg.effects"],
    Cadence = 1
)]
public sealed class EventSystem : IDescribedSystem
{
    /// <summary>How close to an event a player must be to use it, in world units.</summary>
    public const int InteractionRange = WorldUnits.PerTile + (WorldUnits.PerTile / 2);

    /// <summary>
    /// How long an event that repeats may keep a player still without asking them anything, in ticks. Past
    /// that it is ended, so a mistake in it cannot lock a character up.
    /// </summary>
    public const int MaxHeldTicks = 120 * TickRate.DefaultHertz;

    // How often the pages a player sees are looked at again when nothing of theirs changed.
    private const int ViewCadence = 6;

    // The most steps one event takes in a tick, and without stopping for its player or the clock.
    private const int StepsPerTick = 64;
    private const int StepsWithoutPause = 1000;

    // What joining or changing zone starts waits this long, until the player's program can show it.
    internal const int SettleTicks = TickRate.DefaultHertz;

    private readonly VariableStore _variables;
    private readonly EventStateStore _state;
    private readonly CutsceneHistoryStore? _cutscenes;
    private readonly QuestHistoryStore? _questHistory;
    private readonly IPartyQuery? _parties;
    private readonly EventStage _stage;
    private readonly PressurePlates _plates;
    private readonly EventCommandHandlers _commands;
    private readonly PlaceRegistry _places;
    private readonly Dictionary<EntityKey, EventSession> _sessions = [];
    private readonly Dictionary<EventPage, ImmutableArray<EventStep>> _programs =
    [
        with(ReferenceEqualityComparer.Instance),
    ];
    private readonly List<EntityKey> _gone = [];
    private ContentSnapshot? _content;
    private readonly IInventoryReservationQuery? _reservations;
    private readonly ItemChanges _items;
    private readonly IGameDay? _day;

    /// <summary>Initializes the system.</summary>
    /// <param name="variables">Where game maker switches and variables are kept.</param>
    /// <param name="parties">Optional party query for conditions.</param>
    /// <param name="stage">What other systems read to walk characters and keep shops open for events.</param>
    /// <param name="reservations">The trade reservations, so finishing a quest cannot take an offered item.</param>
    /// <param name="history">The item history port, or <see langword="null"/> when history is off.</param>
    /// <param name="day">Optional game day provider for daily event conditions.</param>
    /// <param name="copy">The map this zone is a private or party copy of, or <see langword="null"/> for a shared zone.</param>
    /// <param name="commands">The handlers of the game's event commands, or <see langword="null"/> for the built-in ones.</param>
    /// <param name="places">The registered places a command can open, or <see langword="null"/> for none.</param>
    /// <param name="state">Where running/parked events, trigger queues, and chat command cooldowns are kept.</param>
    /// <param name="cutscenes">Where cutscenes remember who has seen them and which one is unfinished.</param>
    /// <param name="questHistory">Where completed and repeatable quest history is kept.</param>
    public EventSystem(
        VariableStore? variables = null,
        IPartyQuery? parties = null,
        EventStage? stage = null,
        IInventoryReservationQuery? reservations = null,
        IItemHistoryJournal? history = null,
        IGameDay? day = null,
        Simulation.Zones.ZoneCopy? copy = null,
        EventCommandHandlers? commands = null,
        PlaceRegistry? places = null,
        EventStateStore? state = null,
        CutsceneHistoryStore? cutscenes = null,
        QuestHistoryStore? questHistory = null
    )
    {
        _variables = variables ?? new VariableStore();
        _state = state ?? new EventStateStore();
        _cutscenes = cutscenes;
        _questHistory = questHistory;
        _parties = parties;
        _stage = stage ?? new EventStage();
        _reservations = reservations;
        _items = new ItemChanges(reservations, history);
        _day = day;
        _commands = commands ?? EventCommandHandlers.BuiltIn;
        _places = places ?? PlaceRegistry.Empty;
        Pages = new EventPages(_variables, _state, _parties, _day, _questHistory);
        _plates = new PressurePlates(_variables, copy);
    }

    internal EventPages Pages { get; }

    /// <inheritdoc />
    public SystemDescriptor CreateDescriptor(
        bool enforceWrites = false,
        string? name = null,
        string? stage = null,
        IReadOnlyList<string>? afterNames = null
    ) =>
        SystemDescriptor
            .FromInstance(this, name, stage, enforceWrites, afterNames)
            .WithAdditionalAccess(
                alsoReads: _places.SessionComponents,
                alsoWrites: [.. _commands.Writes, .. _places.SessionComponents]
            );

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        if (!ReferenceEquals(_content, context.Content))
        {
            _content = context.Content;
            _programs.Clear();
            Pages.Reset();
            _plates.Reset();
        }

        var tick = context.Tick.Tick.Value;
        foreach (var actor in world.Query<EventViews>())
        {
            if (
                !world.Has<Position>(actor)
                || !context.Content.Maps.TryGet(world.Read<Position>(actor).Map, out var content)
            )
            {
                continue;
            }

            var key = world.Entities.Key(actor);
            if (!_sessions.TryGetValue(key, out var session))
            {
                _sessions[key] = session = new EventSession { Entered = tick };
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

        _plates.Release(context, _sessions);
    }

    private void Play(
        in SystemContext context,
        EntityHandle actor,
        EntityKey key,
        MapDefinition map,
        EventSession session
    )
    {
        var world = context.World;
        var views = world.Read<EventViews>(actor);
        var position = world.Read<Position>(actor);
        var arrived = session.Map != map.Id;
        var dead = world.Has<VitalPools>(actor) && world.Read<VitalPools>(actor).IsDead;

        // A player who is back to a character that stayed in the world has just joined too.
        if (_state.GetSwitch(key.Value, EventTriggers.Fresh))
        {
            session.Entered = context.Tick.Tick.Value;
            _state.SetSwitch(key.Value, EventTriggers.Fresh, false);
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

        if (
            map.Events.IsEmpty
            && views.Count == 0
            && !views.Prompt.IsOpen
            && !HasRun(key)
            && !EventTriggers.TryPeek(_state, key, out _)
            && (context.Commands is not { } typed || typed.Get<PlayerCommand<SendChat>>().IsEmpty)
        )
        {
            return;
        }

        if (
            arrived
            || views.Map != map.Id
            || session.Dirty
            || (context.Tick.Tick.Value + actor.Index) % ViewCadence == 0
        )
        {
            session.Dirty = false;
            views = Pages.Refresh(context, actor, map, views);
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
            var interactions = commands.Get<PlayerCommand<UseEvent>>();
            for (var index = 0; index < interactions.Length; index++)
            {
                if (interactions[index].Actor == actor)
                {
                    Interact(context, interactions[index], key, map, views, session);
                }
            }

            var answers = commands.Get<PlayerCommand<AnswerEvent>>();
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
            var lines = chat.Get<PlayerCommand<SendChat>>();
            var admitted = 0;
            for (var index = 0; index < lines.Length; index++)
            {
                if (lines[index].Actor == actor && lines[index].Command.Channel != ChatChannel.System)
                {
                    // The chat's limit holds for commands too.
                    if (
                        !ChatSystem.TrySanitize(FixedString256.From(lines[index].Command.Message), out var line)
                        || !SlashLine.IsCommand(context.Content, line.ToString() ?? string.Empty)
                    )
                    {
                        continue;
                    }

                    if (++admitted > ChatSystem.MaxMessagesPerTick)
                    {
                        Reject(context, actor, lines[index].Sequence, CommandRejectionReason.RateLimited);
                        continue;
                    }

                    EventChatCommands.Typed(context, lines[index], key, _state, _variables, Pages);
                }
            }
        }

        Triggers(context, actor, key, map, views, position, session, arrived);
        Advance(context, actor, key, session, views);
    }

    private void Interact(
        in SystemContext context,
        in PlayerCommand<UseEvent> command,
        EntityKey key,
        MapDefinition map,
        EventViews views,
        EventSession session
    )
    {
        var actor = command.Actor;
        var page = views.PageOf(command.Command.Placement);
        if (page < 0 || command.Command.Placement >= map.Events.Length)
        {
            Reject(context, actor, command.Sequence, CommandRejectionReason.UnknownTarget);
            return;
        }

        var placement = map.Events[command.Command.Placement];
        if (
            !context.Content.Definitions.Events.TryGet(placement.Event, out var definition)
            || page >= definition.Pages.Length
            || (
                definition.Pages[page].Trigger != EventTrigger.Talk
                && !Pages.TryParked(key, placement, definition, out _)
            )
            || views.Prompt.IsOpen
        )
        {
            Reject(context, actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var position = context.World.Read<Position>(actor);
        var from = position.World;
        var area = EventTargets.Area(placement);
        var dx = Math.Max(0, Math.Max(area.X - (long)from.X, from.X - (area.Right - 1)));
        var dy = Math.Max(0, Math.Max(area.Y - (long)from.Y, from.Y - (area.Bottom - 1)));
        // Events stand on the ground, out of reach of whoever is on a bridge.
        if (
            position.Floor != Floors.Ground
            || (dx * dx) + (dy * dy) > (long)InteractionRange * InteractionRange
            || !TalkFacing.Faces(from, position.Facing, area)
        )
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
        EventSession session,
        out CommandRejectionReason reason
    )
    {
        reason = CommandRejectionReason.InvalidState;
        var parked = Pages.TryParked(key, placement, definition, out var stopped);
        if (HasRun(key) || (!parked && definition.Pages[page].Commands.IsEmpty))
        {
            return false;
        }

        // The page seen is up to a few ticks old: someone else may have changed the world since.
        if (
            !parked
            && !Pages.Holds(
                in context,
                actor,
                EventPages.Gate(definition, page, placement.Key),
                DeterministicRandom.Create(EventPages.Seed(in context, actor, placement.Key))
            )
        )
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
            _state.Remove(key.Value, EventRun.ParkedKey(placement.Key));
        }

        return _state.SetText(key.Value, EventRun.Key, run.Write());
    }

    // Starts the oldest thing waiting for this player that still has a page for it.
    private bool TryNext(in SystemContext context, EntityHandle actor, EntityKey key, out EventRun run)
    {
        run = default;
        while (EventTriggers.TryPeek(_state, key, out var entry))
        {
            EventTriggers.Pop(_state, key);
            var found = false;
            if (!EventTriggers.TryReadOccurrence(entry, out var id, out var trigger, out var about))
            {
                // A run that was refused earlier goes on from where it stopped, unless it had given
                // nothing yet and its page no longer holds.
                found =
                    EventRun.TryRead(entry, out run)
                    && context.Content.Definitions.Events.TryGet(
                        new ContentId<EventDefinition>(run.Event),
                        out var held
                    )
                    && run.Page < held.Pages.Length
                    && (
                        run.Applied
                        || Pages.Holds(
                            in context,
                            actor,
                            EventPages.Gate(held, run.Page, run.Placement),
                            DeterministicRandom.Create(EventPages.Seed(in context, actor, run.Placement))
                        )
                    );
            }
            else if (context.Content.Definitions.Events.TryGet(new ContentId<EventDefinition>(id), out var definition))
            {
                // The last page that holds is the one, also when it has nothing to do: that is how an
                // event says "already taken".
                for (var page = definition.Pages.Length - 1; page >= 0; page--)
                {
                    if (
                        definition.Pages[page].Matches(trigger, about)
                        && Pages.PageHolds(in context, actor, id, definition.Pages[page])
                    )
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
            return TryPage(context, run, out _, out var page) && page.Trigger == EventTrigger.Death;
        }

        return EventTriggers.TryPeek(_state, key, out var entry)
            && EventTriggers.TryReadOccurrence(entry, out _, out var trigger, out _)
            && trigger == EventTrigger.Death;
    }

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
        in PlayerCommand<AnswerEvent> command,
        EntityKey key,
        EventSession session,
        ref EventViews views
    )
    {
        var actor = command.Actor;
        if (
            !views.Prompt.IsOpen
            || command.Command.Step != views.Prompt.Step
            || !TryRun(key, out var run)
            || !TryProgram(context, run, out var program)
            || run.Step != command.Command.Step
            || run.Step >= program.Length
            || !TryPage(context, run, out var definition, out var page)
            || program[run.Step].Command is not { } answered
        )
        {
            Reject(context, actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var commandContext = new EventCommandContext(
            in context,
            actor,
            key,
            definition,
            _variables,
            _state,
            _parties,
            _stage,
            _day,
            _reservations,
            _items,
            run,
            page,
            answered,
            program[run.Step],
            views,
            this,
            session,
            _places,
            _cutscenes,
            _questHistory
        );
        if (!_commands.TryAnswer(in commandContext, answered, command.Command, out var next))
        {
            Reject(context, actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        Save(key, run with { Step = next, State = string.Empty });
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
        EventSession session,
        bool arrived
    )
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
            if (
                welcoming
                && views.PageOf(index) is >= 0 and var seen
                && context.Content.Definitions.Events.TryGet(placement.Event, out var welcome)
                && seen < welcome.Pages.Length
                && welcome.Pages[seen].Trigger == EventTrigger.Arrive
            )
            {
                // One event runs at a time: a second one here waits for the next arrival.
                Start(context, actor, key, placement, welcome, seen, session, out _);
            }

            var inside = position.Floor == Floors.Ground && EventTargets.Area(placement).Contains(position.World);
            var was = session.Standing.Contains(placement.Key);
            if (inside == was)
            {
                continue;
            }

            if (inside)
            {
                session.Standing.Add(placement.Key);
                var plateSwitches = _plates.PlateSwitches(context.Content, placement);
                if (!plateSwitches.IsEmpty && (!arrived || _plates.AnySwitchActive(plateSwitches)))
                {
                    _plates.Hold(placement.Key, plateSwitches);
                }
            }
            else
            {
                session.Standing.Remove(placement.Key);
            }

            // Arriving on an event does not set it off: only walking onto or off it does. What a release
            // page does is not this player's to do: it happens when the last one is gone.
            if (
                (!inside && !_plates.PlateSwitches(context.Content, placement).IsEmpty)
                || arrived
                || views.PageOf(index) is not (>= 0 and var page)
                || !context.Content.Definitions.Events.TryGet(placement.Event, out var definition)
                || page >= definition.Pages.Length
                || definition.Pages[page].Trigger != (inside ? EventTrigger.Enter : EventTrigger.Leave)
            )
            {
                continue;
            }

            Start(context, actor, key, placement, definition, page, session, out _);
        }
    }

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

    private static string HiddenKey(ContentId<NpcDefinition> npc) =>
        string.Create(CultureInfo.InvariantCulture, $"npc_hidden.{npc.Value:N}");

    private void Advance(
        in SystemContext context,
        EntityHandle actor,
        EntityKey key,
        EventSession session,
        EventViews views
    )
    {
        if (
            !TryRun(key, out var run)
            && !(session.IsSettled(context.Tick.Tick.Value) && TryNext(context, actor, key, out run))
        )
        {
            if (views.Prompt.IsOpen)
            {
                Write(context.World, actor, views.WithPrompt(default));
            }

            return;
        }

        if (!TryProgram(context, run, out var program) || !TryPage(context, run, out var definition, out var page))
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
            if (step.Command is not { } command)
            {
                // Only the end of a repeat jumps back.
                session.Looped |= step.Jump <= run.Step;
                run = run with { Step = step.Jump, State = string.Empty };
                continue;
            }

            var commandContext = new EventCommandContext(
                in context,
                actor,
                key,
                definition,
                _variables,
                _state,
                _parties,
                _stage,
                _day,
                _reservations,
                _items,
                run,
                page,
                command,
                step,
                views,
                this,
                session,
                _places,
                _cutscenes,
                _questHistory
            );
            if (!_commands.TryRun(in commandContext, command, out var result))
            {
                End(key, session);
                return;
            }

            if (page.Trigger == EventTrigger.ChatCommand && result.MarksShown)
            {
                Remember(key, marksShown: true);
            }

            if (result.Action == EventCommandAction.End)
            {
                End(key, session);
                return;
            }

            if (result.Action == EventCommandAction.Continue)
            {
                run = run with
                {
                    Step = result.NextStep ?? run.Step + 1,
                    State = string.Empty,
                    Applied = run.Applied || result.Applied,
                };
                continue;
            }

            if (result.Pauses && result.PauseBeforeAdvance)
            {
                Pause(context, actor, session, run, result.HoldsPlayer, views);
            }

            var next = run with
            {
                Step = result.NextStep ?? (result.Advance ? run.Step + 1 : run.Step),
                State = result.State,
                Applied = run.Applied || result.Applied,
            };
            run = next;
            if (result.PromptChoices >= 0)
            {
                ShownValues.Refresh(context, actor, TextCodes.Keys(command), _variables);
                Ask(context, actor, run, result.PromptChoices, views);
                session.HeldSince = -1;
                session.Looped = false;
            }
            else if (result.Pauses && !result.PauseBeforeAdvance)
            {
                Pause(context, actor, session, run, result.HoldsPlayer, views);
            }

            Save(key, run);
            session.Taken = 0;
            return;
        }

        Pause(context, actor, session, run, page.HoldsPlayer, views);
        Save(key, run);
    }

    // An open prompt is what makes a player stand still; one without text shows nothing.
    private static void Pause(
        in SystemContext context,
        EntityHandle actor,
        EventSession session,
        in EventRun run,
        bool hold,
        EventViews views
    )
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

        Write(
            context.World,
            actor,
            views.WithPrompt(
                hold ? new EventPrompt(new ContentId<EventDefinition>(run.Event), run.Page, run.Step, 0) : default
            )
        );
    }

    private static void Ask(
        in SystemContext context,
        EntityHandle actor,
        in EventRun run,
        int offered,
        EventViews views
    )
    {
        var prompt = new EventPrompt(new ContentId<EventDefinition>(run.Event), run.Page, run.Step, offered);
        if (views.Prompt != prompt)
        {
            Write(context.World, actor, views.WithPrompt(prompt));
        }
    }

    private static bool TryPage(
        in SystemContext context,
        in EventRun run,
        [NotNullWhen(true)] out EventDefinition? definition,
        [NotNullWhen(true)] out EventPage? page
    )
    {
        page = null;
        if (
            !context.Content.Definitions.Events.TryGet(new ContentId<EventDefinition>(run.Event), out definition)
            || run.Page < 0
            || run.Page >= definition.Pages.Length
        )
        {
            return false;
        }

        page = definition.Pages[run.Page];
        return true;
    }

    private bool TryProgram(in SystemContext context, in EventRun run, out ImmutableArray<EventStep> program)
    {
        program = [];
        if (!TryPage(context, run, out _, out var page))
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
        return _state.TryGet(key.Value, EventRun.Key, out var value) && EventRun.TryRead(value.TextValue, out run);
    }

    private void Save(EntityKey key, in EventRun run) => _state.SetText(key.Value, EventRun.Key, run.Write());

    private void Remember(EntityKey key, bool marksShown)
    {
        if (marksShown)
        {
            _state.SetSwitch(key.Value, ChatCommands.Shown, true);
        }
    }

    private void End(EntityKey key, EventSession session)
    {
        _stage.Release(key);
        session.WalkStep = -1;
        session.TakenSince = -1;
        session.HeldSince = -1;
        session.Looped = false;
        _state.Remove(key.Value, EventRun.Key);
        session.Taken = 0;
        session.SceneStep = -1;
        session.Dirty = true;
    }

    internal void EndRun(EntityKey key, EventSession session) => End(key, session);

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

    private static void Reject(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason
    ) => context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
