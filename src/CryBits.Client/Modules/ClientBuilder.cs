using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Contracts.Events;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using Gum.Wireframe;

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
    ContentId<NpcDefinition>? TargetNpc = null);

/// <summary>A value the interface shows by name, such as <c>mining.level</c>.</summary>
public abstract class NamedValue
{
    private protected NamedValue(string name, string module) => (Name, Module) = (name, module);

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
        : base(name, module) => _read = read;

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
    private protected CommandBinding(string name, string module, InputControl key) =>
        (Name, Module, Key) = (name, module, key);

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
    Func<InputContext, bool>? when) : CommandBinding(name, module, key)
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
    private protected ModuleEventHandler(string module) => Module = module;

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

internal sealed class ModuleEventHandler<TEvent>(
    string module,
    Action<TEvent, IClientEventSink> handle) : ModuleEventHandler(module)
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

/// <summary>Collects the values and bindings of a game.</summary>
public sealed class ClientBuilder : GamePartBuilder
{
    private readonly Dictionary<string, NamedValue> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CommandBinding> _bindings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModuleWidget> _widgets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EntityVisual> _visuals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModuleSound> _sounds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModuleEventSound> _eventSounds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModuleScreen> _screens = new(StringComparer.Ordinal);
    private readonly List<ModuleEventHandler> _eventHandlers = [];
    private readonly List<ModuleWindow> _windows = [];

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
        Func<InputContext, bool>? when = null)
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

    /// <summary>Adds a custom Gum widget factory that screens can instantiate by name.</summary>
    /// <param name="name">The widget's namespaced name (e.g. <c>mining.progress_bar</c>).</param>
    /// <param name="create">Builds the widget instance from the current context.</param>
    public ClientBuilder AddWidget(string name, Func<ModuleWidgetContext, GraphicalUiElement> create)
    {
        ArgumentNullException.ThrowIfNull(create);
        ModuleNames.Check("widget", name, Game.CurrentModule);
        if (!_widgets.TryAdd(name, new ModuleWidget(name, Module, create)))
        {
            throw new ModuleException($"{Module}: widget '{name}' is already added by {_widgets[name].Module}.");
        }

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

    /// <summary>Adds a named sound asset that the module or screens can play.</summary>
    /// <param name="name">The sound's namespaced name.</param>
    /// <param name="sound">The sound asset identifier.</param>
    public ClientBuilder AddSound(string name, AssetId sound)
    {
        ModuleNames.Check("sound", name, Game.CurrentModule);
        if (_eventSounds.TryGetValue(name, out var existingEventSound))
        {
            throw new ModuleException($"{Module}: sound '{name}' is already added by {existingEventSound.Module}.");
        }

        if (!_sounds.TryAdd(name, new ModuleSound(name, Module, sound)))
        {
            throw new ModuleException($"{Module}: sound '{name}' is already added by {_sounds[name].Module}.");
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
        if (_sounds.TryGetValue(name, out var existingSound))
        {
            throw new ModuleException($"{Module}: sound '{name}' is already added by {existingSound.Module}.");
        }

        if (!_eventSounds.TryAdd(name, new ModuleEventSound<TEvent>(name, Module, select)))
        {
            throw new ModuleException($"{Module}: sound '{name}' is already added by {_eventSounds[name].Module}.");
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

        bool builtIn = Game.CurrentModule?.Assembly == typeof(ClientBuilder).Assembly;
        _windows.Add(new ModuleWindow(name, Module, builtIn, create));
        return this;
    }

    /// <summary>Registers a default screen file that games can copy into their <c>ui</c> folder and customize.</summary>
    /// <param name="name">The screen's namespaced name (e.g. <c>mining.window</c>).</param>
    /// <param name="relativePath">Relative path inside the game's <c>ui</c> folder.</param>
    /// <param name="readContent">Returns the default screen markup.</param>
    public ClientBuilder AddScreen(string name, string relativePath, Func<string> readContent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        ArgumentNullException.ThrowIfNull(readContent);
        ModuleNames.Check("screen", name, Game.CurrentModule);
        if (!_screens.TryAdd(name, new ModuleScreen(name, Module, relativePath, readContent)))
        {
            throw new ModuleException($"{Module}: screen '{name}' is already added by {_screens[name].Module}.");
        }

        return this;
    }

    /// <summary>Registers a default screen file from inline markup.</summary>
    public ClientBuilder AddScreen(string name, string relativePath, string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return AddScreen(name, relativePath, () => content);
    }

    /// <inheritdoc />
    public override object Complete(GameModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var client = new ClientModel(
            [.. _values.Values.OrderBy(v => v.Name, StringComparer.Ordinal)],
            [.. _bindings.Values.OrderBy(b => b.Name, StringComparer.Ordinal)],
            [.. _eventHandlers],
            [.. _widgets.Values.OrderBy(w => w.Name, StringComparer.Ordinal)],
            [.. _visuals.Values.OrderBy(v => v.Name, StringComparer.Ordinal)],
            [.. _sounds.Values.OrderBy(s => s.Name, StringComparer.Ordinal)],
            [.. _eventSounds.Values.OrderBy(s => s.Name, StringComparer.Ordinal)],
            [.. _screens.Values.OrderBy(s => s.Name, StringComparer.Ordinal)],
            [.. _windows.OrderByDescending(w => w.BuiltIn)]);

        foreach (var value in client.Values)
        {
            if (!model.Components.Contains(value.ComponentType))
            {
                throw new ModuleException(
                    $"{value.Module}: '{value.Name}' uses {value.ComponentType.Name}, which no module registers with AddComponent.");
            }
        }

        foreach (var visual in client.Visuals)
        {
            if (!model.Components.Contains(visual.ComponentType))
            {
                throw new ModuleException(
                    $"{visual.Module}: '{visual.Name}' uses {visual.ComponentType.Name}, which no module registers with AddComponent.");
            }
        }

        foreach (var binding in client.Bindings)
        {
            if (!model.Commands.Contains(binding.CommandType))
            {
                throw new ModuleException(
                    $"{binding.Module}: '{binding.Name}' uses {binding.CommandType.Name}, which no module registers with AddCommand.");
            }
        }

        foreach (var handler in client.EventHandlers)
        {
            if (!model.Events.Contains(handler.EventType))
            {
                throw new ModuleException(
                    $"{handler.Module}: an event handler uses {handler.EventType.Name}, which no module registers with AddEvent.");
            }
        }

        foreach (var sound in client.EventSounds)
        {
            if (!model.Events.Contains(sound.EventType))
            {
                throw new ModuleException(
                    $"{sound.Module}: '{sound.Name}' uses {sound.EventType.Name}, which no module registers with AddEvent.");
            }
        }

        foreach (var clash in client.Bindings.GroupBy(b => b.Key).Where(g => g.Count() > 1))
        {
            model.Warn(
                $"The key {clash.Key} is bound to more than one action: "
                + string.Join(", ", clash.Select(b => $"'{b.Name}' ({b.Module})")) + ".");
        }

        return client;
    }
}
