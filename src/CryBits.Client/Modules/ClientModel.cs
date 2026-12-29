using System.Collections.Immutable;
using CryBits.Client.Events;
using CryBits.Client.Screens;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Client.Modules;

/// <summary>The frozen client part of a game. The interface and input layers look things up here by name.</summary>
public sealed class ClientModel
{
    private readonly Dictionary<string, NamedValue> _values;
    private readonly Dictionary<string, CommandBinding> _bindings;
    private readonly Dictionary<Type, ModuleEventHandler[]> _eventHandlers;
    private readonly Dictionary<string, EntityVisual> _visuals;
    private readonly Dictionary<string, ModuleEventSound> _eventSounds;
    private readonly Dictionary<Type, ModuleClientEventReader[]> _clientEventReaders;
    private readonly Dictionary<Type, ModuleEventCue[]> _eventCues;

    internal ClientModel(
        ImmutableArray<NamedValue> values,
        ImmutableArray<CommandBinding> bindings,
        ImmutableArray<ModuleEventHandler> eventHandlers,
        ImmutableArray<EntityVisual> visuals = default,
        ImmutableArray<ModuleEventSound> eventSounds = default,
        ImmutableArray<ModuleWindow> windows = default,
        ImmutableArray<ModuleState> states = default,
        ImmutableArray<ModuleAction> actions = default,
        ImmutableArray<ModuleClientEventReader> clientEventReaders = default,
        ImmutableArray<ModuleEventCue> eventCues = default,
        RefusalRegistry? refusals = null
    )
    {
        Values = values.IsDefault ? [] : values;
        Bindings = bindings.IsDefault ? [] : bindings;
        EventHandlers = eventHandlers.IsDefault ? [] : eventHandlers;
        Visuals = visuals.IsDefault ? [] : visuals;
        EventSounds = eventSounds.IsDefault ? [] : eventSounds;

        Windows = windows.IsDefault ? [] : windows;
        States = states.IsDefault ? [] : states;
        Actions = actions.IsDefault ? [] : actions;

        _values = Values.ToDictionary(v => v.Name, StringComparer.Ordinal);
        _bindings = Bindings.ToDictionary(b => b.Name, StringComparer.Ordinal);
        _eventHandlers = EventHandlers
            .GroupBy(handler => handler.EventType)
            .ToDictionary(group => group.Key, group => group.ToArray());
        _visuals = Visuals.ToDictionary(v => v.Name, StringComparer.Ordinal);
        _eventSounds = EventSounds.ToDictionary(s => s.Name, StringComparer.Ordinal);
        _clientEventReaders = (clientEventReaders.IsDefault ? [] : clientEventReaders)
            .GroupBy(reader => reader.EventType)
            .ToDictionary(group => group.Key, group => group.ToArray());
        EventCues = eventCues.IsDefault ? [] : eventCues;
        Refusals = refusals ?? RefusalRegistry.Empty;
        _eventCues = EventCues.GroupBy(cue => cue.EventType).ToDictionary(group => group.Key, group => group.ToArray());
    }

    /// <summary>Every value, in name order.</summary>
    public ImmutableArray<NamedValue> Values { get; }

    /// <summary>Every binding, in name order.</summary>
    public ImmutableArray<CommandBinding> Bindings { get; }

    /// <summary>Every event handler, in registration order.</summary>
    public ImmutableArray<ModuleEventHandler> EventHandlers { get; }

    /// <summary>Every entity visual, in name order.</summary>
    public ImmutableArray<EntityVisual> Visuals { get; }

    /// <summary>Every event-to-sound mapping, in name order.</summary>
    public ImmutableArray<ModuleEventSound> EventSounds { get; }

    /// <summary>Every client event-to-cue mapping, in name order.</summary>
    public ImmutableArray<ModuleEventCue> EventCues { get; }

    /// <summary>The refusal reasons declared by the game's modules.</summary>
    public RefusalRegistry Refusals { get; }

    /// <summary>Every window: the engine's first, then the modules', each in registration order.</summary>
    public ImmutableArray<ModuleWindow> Windows { get; }

    /// <summary>Every per-world state, in registration order.</summary>
    public ImmutableArray<ModuleState> States { get; }

    /// <summary>Every module input action, in registration order.</summary>
    public ImmutableArray<ModuleAction> Actions { get; }

    /// <summary>The value with a name, or <see langword="null"/>.</summary>
    public NamedValue? Value(string name) => _values.GetValueOrDefault(name);

    /// <summary>The binding of an action, or <see langword="null"/>.</summary>
    public CommandBinding? Binding(string action) => _bindings.GetValueOrDefault(action);

    /// <summary>The entity visual with a name, or <see langword="null"/>.</summary>
    public EntityVisual? Visual(string name) => _visuals.GetValueOrDefault(name);

    /// <summary>The event-sound mapping with a name, or <see langword="null"/>.</summary>
    public ModuleEventSound? EventSound(string name) => _eventSounds.GetValueOrDefault(name);

    /// <summary>The sound cue for a client event, or <see langword="null"/> when no mapping selects one.</summary>
    /// <param name="raised">What happened.</param>
    /// <param name="self">The local player's entity key.</param>
    public string? Cue(ClientEvent raised, EntityKey self)
    {
        ArgumentNullException.ThrowIfNull(raised);
        if (!_eventCues.TryGetValue(raised.GetType(), out var cues))
        {
            return null;
        }

        foreach (var cue in cues)
        {
            if (cue.Select(raised, self) is { } name)
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>Lets each feature registered for the event's type read it.</summary>
    /// <param name="raised">What happened.</param>
    /// <param name="context">What the readers can see.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public void ReadClientEvent(ClientEvent raised, ScreenContext context)
    {
        ArgumentNullException.ThrowIfNull(raised);
        ArgumentNullException.ThrowIfNull(context);
        if (!_clientEventReaders.TryGetValue(raised.GetType(), out var readers))
        {
            return;
        }

        foreach (var reader in readers)
        {
            reader.Read(raised, context);
        }
    }

    /// <summary>Runs every handler registered for the decoded event's type.</summary>
    /// <param name="value">The decoded module event.</param>
    /// <param name="sink">What a handler can do for the player.</param>
    /// <returns><see langword="true"/> when at least one handler ran.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public bool TryHandleEvent(object value, IClientEventSink sink)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(sink);
        if (!_eventHandlers.TryGetValue(value.GetType(), out var handlers))
        {
            return false;
        }

        var handled = false;
        foreach (var handler in handlers)
        {
            handled |= handler.TryHandle(value, sink);
        }

        return handled;
    }
}

/// <summary>Adds client parts to a game.</summary>
public static class ClientExtensions
{
    /// <summary>Adds the client part of a feature.</summary>
    public static GameBuilder AddClient<TModule>(this GameBuilder game)
        where TModule : IClientModule, new() => game.AddClient(new TModule());

    /// <summary>Adds the client part of a feature that was constructed with its settings.</summary>
    public static GameBuilder AddClient(this GameBuilder game, IClientModule module)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(module);
        var client = game.Part<ClientBuilder>();
        return game.Run(module.GetType(), () => module.Configure(client));
    }

    /// <summary>The client part of a built game.</summary>
    public static ClientModel Client(this GameModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.Part<ClientModel>();
    }
}
