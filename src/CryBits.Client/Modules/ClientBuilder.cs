using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Localization;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Client.Modules;

/// <summary>The client part of a feature: the values its screens show and the keys it binds.</summary>
public interface IClientModule
{
    /// <summary>Registers the feature's values and bindings.</summary>
    void Configure(ClientBuilder client);
}

/// <summary>Where named values are read from: the client's copy of one entity.</summary>
public interface IComponentSource
{
    /// <summary>Reads a component the entity has.</summary>
    bool TryGet<T>(out T component)
        where T : unmanaged;
}

/// <summary>Where a binding sends the command it made.</summary>
public interface ICommandSink
{
    /// <summary>Sends one command to the server.</summary>
    void Send<T>(in T command)
        where T : struct;
}

/// <summary>What a client module's event handler can do for the player.</summary>
public interface IClientEventSink
{
    /// <summary>Shows one line to the player.</summary>
    /// <param name="message">The text to show.</param>
    void Log(string message);

    /// <summary>The client's key of an entity an event names, or an empty key when it names none.</summary>
    /// <param name="entity">A handle from the event.</param>
    EntityKey KeyOf(EntityHandle entity);

    /// <summary>Tells the screens, sounds and effects that something happened.</summary>
    /// <param name="raised">What happened.</param>
    void Publish(ClientEvent raised);

    /// <summary>The game's text for a key, so a module's messages can be translated.</summary>
    /// <param name="key">The localization key.</param>
    /// <returns>The translated text, or the key when the game has none.</returns>
    string Text(LocalizationKey key);

    /// <summary>The translated name of a definition, including the types modules add.</summary>
    /// <typeparam name="T">The definition type.</typeparam>
    /// <param name="id">The definition.</param>
    /// <returns>Its name, or the id when the game holds no such definition.</returns>
    string NameOf<T>(ContentId<T> id)
        where T : Definition<T>;
}

/// <summary>What a binding can see when its key is pressed.</summary>
/// <param name="Target">The entity the player is aiming at, or <see cref="EntityHandle.None"/>.</param>
/// <param name="TargetKind">What kind of entity <paramref name="Target"/> is, when one was found.</param>
/// <param name="TargetNpc">
/// The definition of the aimed non-player character, when the target is one. A module uses it to decide
/// whether its key applies to this target or should let the built-in action handle it.
/// </param>
public readonly record struct InputContext(
    EntityHandle Target,
    EntityKind? TargetKind = null,
    ContentId<NpcDefinition>? TargetNpc = null
);

/// <summary>A value the interface shows by name, such as <c>mining.level</c>.</summary>
public abstract class NamedValue
{
    private protected NamedValue(string name, string module)
    {
        (Name, Module) = (name, module);
    }

    /// <summary>The name a label refers to.</summary>
    public string Name { get; }

    /// <summary>The module that added it.</summary>
    public string Module { get; }

    /// <summary>The component the value comes from.</summary>
    public abstract Type ComponentType { get; }

    /// <summary>The type of the value.</summary>
    public abstract Type ValueType { get; }

    /// <summary>The value as text, or <see langword="null"/> when the entity has no such component.</summary>
    public abstract string? Text(IComponentSource source);
}

/// <summary>A <see cref="NamedValue"/> whose types the caller knows.</summary>
public sealed class NamedValue<TComponent, TValue> : NamedValue
    where TComponent : unmanaged
{
    private readonly Func<TComponent, TValue> _read;

    internal NamedValue(string name, string module, Func<TComponent, TValue> read)
        : base(name, module)
    {
        _read = read;
    }

    /// <inheritdoc />
    public override Type ComponentType => typeof(TComponent);

    /// <inheritdoc />
    public override Type ValueType => typeof(TValue);

    /// <summary>Reads the value from a component.</summary>
    public TValue Read(in TComponent component) => _read(component);

    /// <inheritdoc />
    public override string? Text(IComponentSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.TryGet<TComponent>(out var component)
            ? Convert.ToString(_read(component), System.Globalization.CultureInfo.InvariantCulture)
            : null;
    }
}

/// <summary>A named action on a key that sends a command.</summary>
public abstract class CommandBinding
{
    private protected CommandBinding(string name, string module, InputControl key)
    {
        (Name, Module, Key) = (name, module, key);
    }

    /// <summary>The action's name.</summary>
    public string Name { get; }

    /// <summary>The module that added it.</summary>
    public string Module { get; }

    /// <summary>The key or button it is bound to unless the player changes it.</summary>
    public InputControl Key { get; }

    /// <summary>The command it sends.</summary>
    public abstract Type CommandType { get; }

    /// <summary>Whether this binding applies to the current target, so a built-in key can still run.</summary>
    /// <param name="input">What the binding can see.</param>
    /// <returns><see langword="true"/> when the key should run this binding.</returns>
    public virtual bool CanRun(in InputContext input) => true;

    /// <summary>Makes the command and sends it.</summary>
    public abstract void Run(in InputContext input, ICommandSink sink);

    /// <summary>Runs the binding only when it applies to the target.</summary>
    /// <param name="input">What the binding can see.</param>
    /// <param name="sink">Where the command is sent.</param>
    /// <returns><see langword="true"/> when the binding ran and consumed the key.</returns>
    public bool TryRun(in InputContext input, ICommandSink sink)
    {
        if (!CanRun(in input))
        {
            return false;
        }

        Run(in input, sink);
        return true;
    }
}

internal sealed class CommandBinding<TCommand>(
    string name,
    string module,
    InputControl key,
    Func<InputContext, TCommand> create,
    Func<InputContext, bool>? when
) : CommandBinding(name, module, key)
    where TCommand : struct
{
    public override Type CommandType => typeof(TCommand);

    public override bool CanRun(in InputContext input) => when is null || when(input);

    public override void Run(in InputContext input, ICommandSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        sink.Send(create(input));
    }
}

/// <summary>A client module's reaction to one server event.</summary>
public abstract class ModuleEventHandler
{
    private protected ModuleEventHandler(string module)
    {
        Module = module;
    }

    /// <summary>The module that added the handler.</summary>
    public string Module { get; }

    /// <summary>The event type the handler reacts to.</summary>
    public abstract Type EventType { get; }

    /// <summary>Runs the handler when the value has the handler's event type.</summary>
    /// <param name="value">The decoded module event.</param>
    /// <param name="sink">What the handler can do for the player.</param>
    /// <returns><see langword="true"/> when the handler ran.</returns>
    public abstract bool TryHandle(object value, IClientEventSink sink);
}

internal sealed class ModuleEventHandler<TEvent>(string module, Action<TEvent, IClientEventSink> handle)
    : ModuleEventHandler(module)
    where TEvent : struct
{
    public override Type EventType => typeof(TEvent);

    public override bool TryHandle(object value, IClientEventSink sink)
    {
        if (value is not TEvent typed)
        {
            return false;
        }

        handle(typed, sink);
        return true;
    }
}

/// <summary>One feature's reading of a client event, registered with <see cref="ClientBuilder.HandleClientEvent{TEvent}"/>.</summary>
internal abstract class ModuleClientEventReader(string module)
{
    /// <summary>The module that added the reader.</summary>
    public string Module { get; } = module;

    /// <summary>The client event type the reader handles.</summary>
    public abstract Type EventType { get; }

    /// <summary>Runs the reader when the event has its type.</summary>
    /// <param name="raised">What happened.</param>
    /// <param name="context">What the reader can see.</param>
    public abstract void Read(ClientEvent raised, ScreenContext context);
}

internal sealed class ModuleClientEventReader<TEvent>(string module, Action<TEvent, ScreenContext> read)
    : ModuleClientEventReader(module)
    where TEvent : ClientEvent
{
    public override Type EventType => typeof(TEvent);

    public override void Read(ClientEvent raised, ScreenContext context)
    {
        if (raised is TEvent typed)
        {
            read(typed, context);
        }
    }
}

/// <summary>Maps a client event to a named sound cue file.</summary>
public abstract class ModuleEventCue(string name, string module)
{
    /// <summary>The cue mapping's namespaced name.</summary>
    public string Name { get; } = name;

    /// <summary>The module that added the cue mapping.</summary>
    public string Module { get; } = module;

    /// <summary>The client event type this mapping listens to.</summary>
    public abstract Type EventType { get; }

    /// <summary>Returns the sound cue name for the event, or <see langword="null"/> for silence.</summary>
    /// <param name="raised">The raised client event.</param>
    /// <param name="self">The local player's entity key.</param>
    public abstract string? Select(ClientEvent raised, EntityKey self);
}

internal sealed class ModuleEventCue<TEvent>(string name, string module, Func<TEvent, EntityKey, string?> select)
    : ModuleEventCue(name, module)
    where TEvent : ClientEvent
{
    public override Type EventType => typeof(TEvent);

    public override string? Select(ClientEvent raised, EntityKey self) =>
        raised is TEvent typed ? select(typed, self) : null;
}

/// <summary>Collects the values and bindings of a game.</summary>
public sealed class ClientBuilder : GamePartBuilder
{
    private readonly Dictionary<string, NamedValue> _values = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, CommandBinding> _bindings = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, EntityVisual> _visuals = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, ModuleEventSound> _eventSounds = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, ModuleEventCue> _eventCues = [with(StringComparer.Ordinal)];
    private readonly List<ModuleEventHandler> _eventHandlers = [];
    private readonly List<ModuleClientEventReader> _clientEventReaders = [];
    private readonly List<ModuleWindow> _windows = [];
    private readonly List<ModuleState> _states = [];
    private readonly List<ModuleAction> _actions = [];

    private string Module => Game.CurrentModule?.Name ?? "(program)";

    /// <summary>Adds a value the interface can show, read from one component.</summary>
    public ClientBuilder AddValue<TComponent, TValue>(string name, Func<TComponent, TValue> read)
        where TComponent : unmanaged
    {
        ModuleNames.Check("value", name, Game.CurrentModule);
        if (!_values.TryAdd(name, new NamedValue<TComponent, TValue>(name, Module, read)))
        {
            throw new ModuleException($"{Module}: value '{name}' is already added by {_values[name].Module}.");
        }

        return this;
    }

    /// <summary>Adds an action that sends a command when its key is pressed.</summary>
    /// <param name="action">The action name.</param>
    /// <param name="key">The default key.</param>
    /// <param name="create">Makes the command from the input context.</param>
    /// <param name="when">
    /// Optional target filter. When it returns <see langword="false"/> the key is left for the built-in
    /// action or another binding instead of sending a command that would be refused.
    /// </param>
    public ClientBuilder BindCommand<TCommand>(
        string action,
        InputControl key,
        Func<InputContext, TCommand> create,
        Func<InputContext, bool>? when = null
    )
        where TCommand : struct
    {
        ModuleNames.Check("action", action, Game.CurrentModule);
        if (!_bindings.TryAdd(action, new CommandBinding<TCommand>(action, Module, key, create, when)))
        {
            throw new ModuleException($"{Module}: action '{action}' is already added by {_bindings[action].Module}.");
        }

        return this;
    }

    /// <summary>Adds a reaction to a server event the module's shared part declares.</summary>
    /// <typeparam name="TEvent">The event type the module registered with <c>AddEvent</c>.</typeparam>
    /// <param name="handle">What the client does when the event arrives.</param>
    public ClientBuilder HandleEvent<TEvent>(Action<TEvent, IClientEventSink> handle)
        where TEvent : struct
    {
        ArgumentNullException.ThrowIfNull(handle);
        _eventHandlers.Add(new ModuleEventHandler<TEvent>(Module, handle));
        return this;
    }

    /// <summary>Registers what the feature does when a client event it owns arrives.</summary>
    /// <typeparam name="TEvent">The client event record.</typeparam>
    /// <param name="read">Reads the event and updates the feature's state or window.</param>
    public ClientBuilder HandleClientEvent<TEvent>(Action<TEvent, ScreenContext> read)
        where TEvent : ClientEvent
    {
        ArgumentNullException.ThrowIfNull(read);
        _clientEventReaders.Add(new ModuleClientEventReader<TEvent>(Module, read));
        return this;
    }

    /// <summary>Adds an entity visual rendered for any replicated entity carrying <typeparamref name="TComponent"/>.</summary>
    /// <typeparam name="TComponent">A replicated component registered with <c>AddComponent</c>.</typeparam>
    /// <param name="name">The visual's namespaced name.</param>
    /// <param name="draw">Emits draw items for the entity without exposing replica internals.</param>
    public ClientBuilder AddEntityVisual<TComponent>(string name, Action<TComponent, EntityVisualContext> draw)
        where TComponent : unmanaged
    {
        ArgumentNullException.ThrowIfNull(draw);
        ModuleNames.Check("visual", name, Game.CurrentModule);
        if (!_visuals.TryAdd(name, new EntityVisual<TComponent>(name, Module, draw)))
        {
            throw new ModuleException($"{Module}: visual '{name}' is already added by {_visuals[name].Module}.");
        }

        return this;
    }

    /// <summary>Maps a replicated server event to a sound asset played when the event arrives.</summary>
    /// <typeparam name="TEvent">An event registered with <c>AddEvent</c>.</typeparam>
    /// <param name="name">The event-sound mapping's namespaced name.</param>
    /// <param name="select">Returns the sound asset to play, or <see langword="null"/> to play nothing.</param>
    public ClientBuilder AddEventSound<TEvent>(string name, Func<TEvent, AssetId?> select)
        where TEvent : struct
    {
        ArgumentNullException.ThrowIfNull(select);
        ModuleNames.Check("sound", name, Game.CurrentModule);
        if (!_eventSounds.TryAdd(name, new ModuleEventSound<TEvent>(name, Module, select)))
        {
            throw new ModuleException($"{Module}: sound '{name}' is already added by {_eventSounds[name].Module}.");
        }

        return this;
    }

    /// <summary>Maps a client event to a named sound cue file.</summary>
    /// <typeparam name="TEvent">The client event type.</typeparam>
    /// <param name="name">The cue mapping's namespaced name.</param>
    /// <param name="select">Returns the sound cue name to play, or <see langword="null"/> for silence.</param>
    public ClientBuilder AddEventSound<TEvent>(string name, Func<TEvent, EntityKey, string?> select)
        where TEvent : ClientEvent
    {
        ArgumentNullException.ThrowIfNull(select);
        ModuleNames.Check("sound", name, Game.CurrentModule);
        if (!_eventCues.TryAdd(name, new ModuleEventCue<TEvent>(name, Module, select)))
        {
            throw new ModuleException($"{Module}: sound '{name}' is already added by {_eventCues[name].Module}.");
        }

        return this;
    }

    /// <summary>
    /// Adds a window: a class with its own state, the names its screen file binds, and its keys. The
    /// built-in windows are added the same way.
    /// </summary>
    /// <param name="name">The window's namespaced name (e.g. <c>mining.window</c>).</param>
    /// <param name="create">Makes the window for one client.</param>
    public ClientBuilder AddWindow(string name, Func<ScreenContext, ClientWindow> create)
    {
        ArgumentNullException.ThrowIfNull(create);
        ModuleNames.Check("window", name, Game.CurrentModule);
        if (_windows.Find(window => window.Name == name) is { } existing)
        {
            throw new ModuleException($"{Module}: window '{name}' is already added by {existing.Module}.");
        }

        var builtIn = Game.CurrentModule?.Assembly == typeof(ClientBuilder).Assembly;
        _windows.Add(new ModuleWindow(name, Module, builtIn, create));
        return this;
    }

    /// <summary>Adds a named input action with a default key, which the player can rebind in settings.</summary>
    /// <param name="action">The action name.</param>
    /// <param name="key">The default key or button.</param>
    public ClientBuilder AddInputAction(string action, InputControl key)
    {
        ModuleNames.Check("action", action, Game.CurrentModule);
        if (_bindings.ContainsKey(action) || _actions.Exists(existing => existing.Name == action))
        {
            throw new ModuleException($"{Module}: action '{action}' is already added.");
        }

        _actions.Add(new ModuleAction(action, key, Module));
        return this;
    }

    /// <summary>
    /// Adds a state the feature's windows read: a <see cref="ScreenPart"/> or plain class made fresh on entering
    /// the world and thrown away on leaving, so nothing has to be cleared by hand. A window reaches it with
    /// <see cref="ScreenContext.State{TState}"/>.
    /// </summary>
    /// <typeparam name="TState">The state's class.</typeparam>
    /// <param name="create">Makes the state for one client and world.</param>
    public ClientBuilder AddState<TState>(Func<ScreenContext, TState> create)
        where TState : class
    {
        ArgumentNullException.ThrowIfNull(create);
        if (_states.Find(state => state.StateType == typeof(TState)) is { } existing)
        {
            throw new ModuleException(
                $"{Module}: state '{typeof(TState).Name}' is already added by {existing.Module}."
            );
        }

        _states.Add(new ModuleState(typeof(TState), Module, context => create(context)));
        return this;
    }

    /// <summary>
    /// Adds a state made fresh on entering the world, for a state that needs nothing of the client.
    /// </summary>
    /// <typeparam name="TState">The state's class.</typeparam>
    /// <param name="create">Makes the state for one client and world.</param>
    public ClientBuilder AddState<TState>(Func<TState> create)
        where TState : class
    {
        ArgumentNullException.ThrowIfNull(create);
        return AddState(_ => create());
    }

    /// <inheritdoc />
    public override object Complete(GameModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var client = new ClientModel(
            [.. _values.Values.OrderBy(v => v.Name, StringComparer.Ordinal)],
            [.. _bindings.Values.OrderBy(b => b.Name, StringComparer.Ordinal)],
            [.. _eventHandlers],
            [.. _visuals.Values.OrderBy(v => v.Name, StringComparer.Ordinal)],
            [.. _eventSounds.Values.OrderBy(s => s.Name, StringComparer.Ordinal)],
            [.. _windows.OrderByDescending(w => w.BuiltIn)],
            [.. _states],
            [.. _actions],
            [.. _clientEventReaders],
            [.. _eventCues.Values.OrderBy(s => s.Name, StringComparer.Ordinal)],
            model.Refusals
        );

        foreach (var value in client.Values)
        {
            if (!model.Components.Contains(value.ComponentType))
            {
                throw new ModuleException(
                    $"{value.Module}: '{value.Name}' uses {value.ComponentType.Name}, which no module registers with AddComponent."
                );
            }
        }

        foreach (var visual in client.Visuals)
        {
            if (!model.Components.Contains(visual.ComponentType))
            {
                throw new ModuleException(
                    $"{visual.Module}: '{visual.Name}' uses {visual.ComponentType.Name}, which no module registers with AddComponent."
                );
            }
        }

        foreach (var binding in client.Bindings)
        {
            if (!model.Commands.Contains(binding.CommandType))
            {
                throw new ModuleException(
                    $"{binding.Module}: '{binding.Name}' uses {binding.CommandType.Name}, which no module registers with AddCommand."
                );
            }
        }

        foreach (var handler in client.EventHandlers)
        {
            if (!model.Events.Contains(handler.EventType))
            {
                throw new ModuleException(
                    $"{handler.Module}: an event handler uses {handler.EventType.Name}, which no module registers with AddEvent."
                );
            }
        }

        foreach (var sound in client.EventSounds)
        {
            if (!model.Events.Contains(sound.EventType))
            {
                throw new ModuleException(
                    $"{sound.Module}: '{sound.Name}' uses {sound.EventType.Name}, which no module registers with AddEvent."
                );
            }
        }

        foreach (var clash in client.Bindings.GroupBy(b => b.Key).Where(g => g.Count() > 1))
        {
            model.Warn(
                $"The key {clash.Key} is bound to more than one action: "
                    + string.Join(", ", clash.Select(b => $"'{b.Name}' ({b.Module})"))
                    + "."
            );
        }

        return client;
    }
}
