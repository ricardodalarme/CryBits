using CryBits.Contracts.Modules;
using System.Collections.Immutable;

namespace CryBits.Client.Modules;

/// <summary>The frozen client part of a game. The interface and input layers look things up here by name.</summary>
public sealed class ClientModel
{
    private readonly Dictionary<string, NamedValue> _values;
    private readonly Dictionary<string, CommandBinding> _bindings;
    private readonly Dictionary<Type, ModuleEventHandler[]> _eventHandlers;
    private readonly Dictionary<string, ModuleWidget> _widgets;
    private readonly Dictionary<string, EntityVisual> _visuals;
    private readonly Dictionary<string, ModuleSound> _sounds;
    private readonly Dictionary<string, ModuleEventSound> _eventSounds;
    private readonly Dictionary<string, ModuleScreen> _screens;

    internal ClientModel(
        ImmutableArray<NamedValue> values,
        ImmutableArray<CommandBinding> bindings,
        ImmutableArray<ModuleEventHandler> eventHandlers,
        ImmutableArray<ModuleWidget> widgets = default,
        ImmutableArray<EntityVisual> visuals = default,
        ImmutableArray<ModuleSound> sounds = default,
        ImmutableArray<ModuleEventSound> eventSounds = default,
        ImmutableArray<ModuleScreen> screens = default,
        ImmutableArray<ModuleWindow> windows = default)
    {
        Values = values.IsDefault ? [] : values;
        Bindings = bindings.IsDefault ? [] : bindings;
        EventHandlers = eventHandlers.IsDefault ? [] : eventHandlers;
        Widgets = widgets.IsDefault ? [] : widgets;
        Visuals = visuals.IsDefault ? [] : visuals;
        Sounds = sounds.IsDefault ? [] : sounds;
        EventSounds = eventSounds.IsDefault ? [] : eventSounds;
        Screens = screens.IsDefault ? [] : screens;

        Windows = windows.IsDefault ? [] : windows;

        _values = Values.ToDictionary(v => v.Name, StringComparer.Ordinal);
        _bindings = Bindings.ToDictionary(b => b.Name, StringComparer.Ordinal);
        _eventHandlers = EventHandlers
            .GroupBy(handler => handler.EventType)
            .ToDictionary(group => group.Key, group => group.ToArray());
        _widgets = Widgets.ToDictionary(w => w.Name, StringComparer.Ordinal);
        _visuals = Visuals.ToDictionary(v => v.Name, StringComparer.Ordinal);
        _sounds = Sounds.ToDictionary(s => s.Name, StringComparer.Ordinal);
        _eventSounds = EventSounds.ToDictionary(s => s.Name, StringComparer.Ordinal);
        _screens = Screens.ToDictionary(s => s.Name, StringComparer.Ordinal);
    }

    /// <summary>Every value, in name order.</summary>
    public ImmutableArray<NamedValue> Values { get; }

    /// <summary>Every binding, in name order.</summary>
    public ImmutableArray<CommandBinding> Bindings { get; }

    /// <summary>Every event handler, in registration order.</summary>
    public ImmutableArray<ModuleEventHandler> EventHandlers { get; }

    /// <summary>Every custom widget factory, in name order.</summary>
    public ImmutableArray<ModuleWidget> Widgets { get; }

    /// <summary>Every entity visual, in name order.</summary>
    public ImmutableArray<EntityVisual> Visuals { get; }

    /// <summary>Every named sound asset, in name order.</summary>
    public ImmutableArray<ModuleSound> Sounds { get; }

    /// <summary>Every event-to-sound mapping, in name order.</summary>
    public ImmutableArray<ModuleEventSound> EventSounds { get; }

    /// <summary>Every default module screen, in name order.</summary>
    public ImmutableArray<ModuleScreen> Screens { get; }

    /// <summary>Every window: the engine's first, then the modules', each in registration order.</summary>
    public ImmutableArray<ModuleWindow> Windows { get; }

    /// <summary>The value with a name, or <see langword="null"/>.</summary>
    public NamedValue? Value(string name) => _values.GetValueOrDefault(name);

    /// <summary>The binding of an action, or <see langword="null"/>.</summary>
    public CommandBinding? Binding(string action) => _bindings.GetValueOrDefault(action);

    /// <summary>The widget factory with a name, or <see langword="null"/>.</summary>
    public ModuleWidget? Widget(string name) => _widgets.GetValueOrDefault(name);

    /// <summary>The entity visual with a name, or <see langword="null"/>.</summary>
    public EntityVisual? Visual(string name) => _visuals.GetValueOrDefault(name);

    /// <summary>The sound asset with a name, or <see langword="null"/>.</summary>
    public ModuleSound? Sound(string name) => _sounds.GetValueOrDefault(name);

    /// <summary>The event-sound mapping with a name, or <see langword="null"/>.</summary>
    public ModuleEventSound? EventSound(string name) => _eventSounds.GetValueOrDefault(name);

    /// <summary>The default screen with a name, or <see langword="null"/>.</summary>
    public ModuleScreen? Screen(string name) => _screens.GetValueOrDefault(name);

    /// <summary>Runs every handler registered for the decoded event's type.</summary>
    /// <param name="value">The decoded module event.</param>
    /// <param name="sink">What a handler can do for the player.</param>
    /// <returns><see langword="true"/> when at least one handler ran.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public bool TryHandleEvent(object value, IClientEventSink sink)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(sink);
        if (!_eventHandlers.TryGetValue(value.GetType(), out ModuleEventHandler[]? handlers))
        {
            return false;
        }

        var handled = false;
        foreach (ModuleEventHandler handler in handlers)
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
