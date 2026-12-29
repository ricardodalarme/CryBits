using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Npcs;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Cutscenes;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Events;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Events;

/// <summary>
/// What one event command handler reads and changes for the player whose event runs. It lives for one
/// command of one tick and cannot leave it.
/// </summary>
public readonly ref struct EventCommandContext
{
    private readonly SystemContext _system;

    internal EventCommandContext(
        in SystemContext system,
        EntityHandle actor,
        EntityKey key,
        EventDefinition definition,
        VariableStore variables,
        EventStateStore state,
        IPartyQuery? parties,
        EventStage stage,
        IGameDay? day,
        IInventoryReservationQuery? reservations,
        ItemChanges items,
        EventRun run,
        EventPage page,
        EventCommand? command,
        EventStep step,
        EventViews views,
        EventSystem owner,
        EventSession session,
        PlaceRegistry places,
        CutsceneHistoryStore? cutscenes = null,
        QuestHistoryStore? questHistory = null
    )
    {
        _system = system;
        Definition = definition;
        Variables = variables;
        EventState = state;
        Parties = parties;
        Stage = stage;
        Day = day;
        Reservations = reservations;
        Items = items;
        Actor = actor;
        Key = key;
        Run = run;
        Page = page;
        Command = command;
        Step = step;
        Views = views;
        Owner = owner;
        Session = session;
        Places = places;
        Cutscenes = cutscenes;
        QuestHistory = questHistory;
    }

    internal SystemContext SystemContext => _system;

    /// <summary>The registered places a command can open (shops, banks, crafting and game places).</summary>
    public PlaceRegistry Places { get; }

    /// <summary>Where cutscenes remember who has seen them and which one is unfinished.</summary>
    public CutsceneHistoryStore? Cutscenes { get; }

    /// <summary>Where completed and repeatable quest history is kept.</summary>
    public QuestHistoryStore? QuestHistory { get; }

    /// <summary>Where running/parked events, trigger queues, and chat command cooldowns are kept.</summary>
    public EventStateStore EventState { get; }

    /// <summary>The world the event changes.</summary>
    public World World => _system.World;

    /// <summary>The content pinned for this tick.</summary>
    public ContentSnapshot Content => _system.Content;

    /// <summary>The tick the event runs in.</summary>
    public TickContext Tick => _system.Tick;

    /// <summary>The zone spatial index, which handlers keep in step after a position write.</summary>
    public ZoneSpatialIndex Spatial => _system.Spatial;

    /// <summary>The deterministic random streams of the zone.</summary>
    public ZoneRandomStreams Random => _system.Random;

    /// <summary>The tick's command buffer, or <see langword="null"/> when the graph has none.</summary>
    public CommandBuffer? Commands => _system.Commands;

    /// <summary>The tick's event buffer, or <see langword="null"/> when the graph has none.</summary>
    public EventBuffer? Events => _system.Events;

    /// <summary>The player whose event runs.</summary>
    public EntityHandle Actor { get; }

    /// <summary>The variable store that keeps switches, variables and the running event.</summary>
    public VariableStore Variables { get; }

    /// <summary>The parties, or <see langword="null"/> when the host has none.</summary>
    public IPartyQuery? Parties { get; }

    /// <summary>What other systems read to walk characters and keep counters open for events.</summary>
    public EventStage Stage { get; }

    /// <summary>The game day, or <see langword="null"/> when the host has none.</summary>
    public IGameDay? Day { get; }

    /// <summary>The trade reservations, so a reward cannot take an offered item.</summary>
    public IInventoryReservationQuery? Reservations { get; }

    /// <summary>The item owner effects and commands use to give, take and move items.</summary>
    public ItemChanges Items { get; }

    /// <summary>The running event.</summary>
    public ContentId<EventDefinition> Event => new(Run.Event);

    /// <summary>The page that runs.</summary>
    public int PageIndex => Run.Page;

    /// <summary>The step the command is at.</summary>
    public int StepIndex => Run.Step;

    /// <summary>The small state a waiting command saved for itself, or empty.</summary>
    public string State => Run.State;

    /// <summary>What starts the page.</summary>
    public EventTrigger Trigger => Page.Trigger;

    /// <summary>Whether the page keeps the player still while it waits.</summary>
    public bool HoldsPlayer => Page.HoldsPlayer;

    /// <summary>The definition of the running event.</summary>
    public EventDefinition Definition { get; }

    internal SystemContext System => _system;

    internal EventSystem Owner { get; }

    internal EventSession Session { get; }

    internal EntityKey Key { get; }

    internal EventRun Run { get; }

    internal EventPage Page { get; }

    internal EventCommand? Command { get; }

    internal EventStep Step { get; }

    internal EventViews Views { get; }

    /// <summary>Where the command jumps when it takes its other way, as an if does.</summary>
    internal int Jump => Step.Jump;

    /// <summary>Where each answer of a question starts.</summary>
    internal ImmutableArray<int> Targets => Step.Targets;

    internal Guid Placement => Run.Placement;

    internal bool TryCentre(MapId map, Guid placement, out WorldPosition centre) =>
        EventTargets.TryCentre(in _system, map, placement, out centre);

    internal bool TryCast(ContentId<NpcDefinition> npc, out EntityHandle cast) =>
        EventTargets.TryCast(in _system, Actor, npc, out cast);

    internal ulong Seed(Guid placement) => EventPages.Seed(in _system, Actor, placement);

    internal int Hour => WorldTime.Hour(in _system);

    internal bool Holds(ImmutableArray<Condition> conditions, DeterministicRandom random) =>
        Owner.Pages.Holds(in _system, Actor, EventSelf.Bind(conditions, Run.Placement), random);

    internal DeterministicRandom RandomFor(uint salt) => ConditionRandom.For(in _system, Actor, salt);

    internal ImmutableArray<Condition> Gate() =>
        Run.Page >= 0 && Run.Page < Definition.Pages.Length ? EventPages.Gate(Definition, Run.Page, Run.Placement) : [];

    internal void MarkDirty() => Session.Dirty = true;

    internal void EndRun() => Owner.EndRun(Key, Session);

    internal void Park(string run) => EventState.SetText(Key.Value, EventRun.ParkedKey(Placement), run);

    internal void ClearCooldown(Guid definition) => EventState.Remove(Key.Value, ChatCommands.CooldownKey(definition));

    internal bool Shown => EventState.GetSwitch(Key.Value, ChatCommands.Shown);
}
