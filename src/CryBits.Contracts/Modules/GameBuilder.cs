using System.Reflection;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Contracts.Modules.Wire;
using CryBits.Core.Collections;
using CryBits.Core.Ids;

namespace CryBits.Contracts.Modules;

/// <summary>
/// Collects what the modules of a game add, then freezes it into a <see cref="GameModel"/>. Nothing is kept
/// in static state, so one process can build several games.
/// </summary>
/// <remarks>Registration order has no effect on the result.</remarks>
public sealed class GameBuilder
{
    private readonly HashSet<Type> _modules = [];
    private readonly Registry _components = new("component");
    private readonly Registry _commands = new("command");
    private readonly Registry _events = new("event");
    private readonly Registry _definitions = new("definition");
    private readonly Dictionary<Type, Action<IComponentVisitor, string, ushort>> _visitors = [];
    private readonly Dictionary<Type, GamePartBuilder> _parts = [];
    private readonly Dictionary<Type, Action<DefinitionLoad, string>> _loaders = [];
    private readonly Dictionary<Type, Action<IContractVisitor, string, ushort>> _contracts = [];
    private readonly List<EntityKindRegistration> _entityKinds = [];
    private readonly Dictionary<string, (string TextKey, string Fallback, ushort? Fixed, string Owner)> _refusals =
    [
        with(StringComparer.Ordinal),
    ];
    private ContentVocabulary _vocabulary = ContentVocabulary.BuiltIn;
    private bool _built;

    private sealed record EntityKindRegistration(string Owner, EntityKind Kind, Type Marker, Type[] Required);

    /// <summary>The module being configured, or <see langword="null"/> when the program registers directly.</summary>
    public Type? CurrentModule { get; private set; }

    /// <summary>Adds the shared part of a feature.</summary>
    public GameBuilder Add<TModule>()
        where TModule : IGameModule, new() => Add(new TModule());

    /// <summary>Adds the shared part of a feature that was constructed with its settings.</summary>
    public GameBuilder Add(IGameModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return Run(module.GetType(), () => module.Configure(this));
    }

    /// <summary>Runs one module's registrations. The server and client packages build on this.</summary>
    public GameBuilder Run(Type module, Action configure)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(configure);
        ThrowIfBuilt();
        if (!_modules.Add(module))
        {
            throw new ModuleException(
                $"Module {module.Name} is added twice (second time by {CurrentModule?.Name ?? "(program)"})."
            );
        }

        var previous = CurrentModule;
        CurrentModule = module;
        try
        {
            configure();
        }
        finally
        {
            CurrentModule = previous;
        }

        return this;
    }

    /// <summary>Adds a refusal reason with its localization key and English fallback text.</summary>
    /// <param name="name">The lowercase namespaced refusal name (for example <c>mining.too_hard</c>).</param>
    /// <param name="textKey">The localization key shown to the player.</param>
    /// <param name="fallbackText">The English fallback text when the key is missing.</param>
    public GameBuilder AddRefusal(string name, string textKey, string fallbackText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(textKey);
        ArgumentNullException.ThrowIfNull(fallbackText);
        ThrowIfBuilt();
        ModuleNames.Check("refusal", name, CurrentModule);
        var owner = CurrentModule?.Name ?? "(program)";
        if (!_refusals.TryAdd(name, (textKey, fallbackText, null, owner)))
        {
            throw new ModuleException($"{owner}: refusal '{name}' is already added by {_refusals[name].Owner}.");
        }

        return this;
    }

    /// <summary>Registers a refusal with a fixed engine wire code. Only engine assemblies may call this.</summary>
    /// <param name="name">The lowercase namespaced refusal name.</param>
    /// <param name="code">The fixed wire code.</param>
    /// <param name="textKey">The localization key shown to the player.</param>
    /// <param name="fallbackText">The English fallback text when the key is missing.</param>
    public GameBuilder AddEngineRefusal(string name, ushort code, string textKey, string fallbackText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(textKey);
        ArgumentNullException.ThrowIfNull(fallbackText);
        ThrowIfBuilt();
        if (!Registry.IsEngine(CurrentModule))
        {
            throw new ModuleException(
                $"{CurrentModule?.Name ?? "(program)"}: refusal '{name}' asks for code {code}, which belongs to the engine."
            );
        }

        var owner = CurrentModule?.Name ?? "(program)";
        if (!_refusals.TryAdd(name, (textKey, fallbackText, code, owner)))
        {
            throw new ModuleException($"{owner}: refusal '{name}' is already added by {_refusals[name].Owner}.");
        }

        return this;
    }

    /// <summary>Adds a component named by its <see cref="ComponentAttribute"/>.</summary>
    public GameBuilder AddComponent<T>()
        where T : unmanaged => AddComponent<T>(NameOf<T, ComponentAttribute>(a => a.Name));

    /// <summary>Adds a component that cannot carry the attribute.</summary>
    public GameBuilder AddComponent<T>(string name)
        where T : unmanaged => AddComponentCore<T>(name, null);

    /// <summary>Adds a component whose number is already published in saves and on the wire.</summary>
    public GameBuilder AddComponent<T>(string name, ushort number)
        where T : unmanaged => AddComponentCore<T>(name, number);

    /// <summary>
    /// Says which component marks an entity kind and which components its spawn must carry.
    /// </summary>
    /// <typeparam name="TMarker">The component present on an entity of this kind.</typeparam>
    /// <param name="kind">The entity kind.</param>
    /// <param name="required">The components a spawn of this kind must carry.</param>
    /// <remarks>
    /// A marker that another kind also requires as a spawn component is checked after the kinds whose marker
    /// is their own, so an entity carrying both takes the more specific kind.
    /// </remarks>
    /// <exception cref="ModuleException">The kind is not a declared <see cref="EntityKind"/>.</exception>
    public GameBuilder AddEntityKind<TMarker>(EntityKind kind, params Type[] required)
        where TMarker : unmanaged
    {
        ThrowIfBuilt();
        ArgumentNullException.ThrowIfNull(required);
        if (!Enum.IsDefined(kind))
        {
            throw new ModuleException($"{CurrentModule?.Name ?? "(program)"}: entity kind {kind} does not exist.");
        }

        _entityKinds.Add(
            new EntityKindRegistration(CurrentModule?.Name ?? "(program)", kind, typeof(TMarker), [.. required])
        );
        return this;
    }

    /// <summary>Adds a command named by its <see cref="CommandAttribute"/>.</summary>
    public GameBuilder AddCommand<T>()
        where T : struct, IWireContract<T> => AddCommand<T>(NameOf<T, CommandAttribute>(a => a.Name));

    /// <summary>Adds a command that cannot carry the attribute.</summary>
    public GameBuilder AddCommand<T>(string name)
        where T : struct, IWireContract<T> => AddContract<T>(_commands, name);

    /// <summary>Adds an event named by its <see cref="EventAttribute"/>.</summary>
    public GameBuilder AddEvent<T>()
        where T : struct, IWireContract<T> => AddEvent<T>(NameOf<T, EventAttribute>(a => a.Name));

    /// <summary>Adds an event that cannot carry the attribute.</summary>
    public GameBuilder AddEvent<T>(string name)
        where T : struct, IWireContract<T> => AddContract<T>(_events, name);

    /// <summary>Adds a content definition named by its <see cref="DefinitionAttribute"/>.</summary>
    public GameBuilder AddDefinition<T>()
        where T : Definition<T>
    {
        Add(_definitions, NameOf<T, DefinitionAttribute>(a => a.Name), typeof(T));
        _loaders.Add(typeof(T), static (load, name) => load.Read<T>(name));
        return this;
    }

    /// <summary>
    /// Adds an effect kind that content files can name. Register it in the shared part: the content build,
    /// the editor, the server and the client all read it. The server part adds the handler with
    /// <c>AddEffectHandler</c>.
    /// </summary>
    /// <typeparam name="TEffect">The effect record type.</typeparam>
    /// <param name="name">The <c>type</c> content files write, such as <c>mygame.knockback</c>.</param>
    /// <remarks>
    /// The record is the format: content files and the built game hold its constructor parameters and public
    /// <c>init</c> properties, in camel case, and anything else is not kept.
    /// </remarks>
    public GameBuilder AddEffect<TEffect>(string name)
        where TEffect : Effect => AddKind<TEffect>("effect", name);

    /// <summary>
    /// Adds a condition kind that content files can name. Register it in the shared part; the server part adds
    /// the handler with <c>AddConditionHandler</c>.
    /// </summary>
    /// <typeparam name="TCondition">The condition record type.</typeparam>
    /// <param name="name">The <c>type</c> content files write, such as <c>mygame.skill</c>.</param>
    public GameBuilder AddCondition<TCondition>(string name)
        where TCondition : Condition => AddKind<TCondition>("condition", name);

    /// <summary>
    /// Adds an event command that event pages can name. Register it in the shared part; the server part adds
    /// the handler with <c>AddEventCommandHandler</c>.
    /// </summary>
    /// <typeparam name="TCommand">The command record type.</typeparam>
    /// <param name="name">The <c>do</c> content files write, such as <c>mygame.train</c>.</param>
    public GameBuilder AddEventCommand<TCommand>(string name)
        where TCommand : EventCommand => AddKind<TCommand>("event command", name);

    /// <summary>
    /// Lets screen files show a value the client part adds with <c>AddValue</c> under the same name.
    /// </summary>
    /// <param name="name">The <c>ValueName</c> screen files write.</param>
    public GameBuilder AddWindowValue(string name) => AddWindowName("values", "ValueName", name);

    /// <summary>Lets screen files show a percent the client part adds under the same name.</summary>
    /// <param name="name">The <c>ValueName</c> screen files write, filled from 0 to 100.</param>
    public GameBuilder AddWindowPercent(string name) => AddWindowName("percents", "ValueName", name);

    /// <summary>Lets screen files read a visibility flag the client part adds under the same name.</summary>
    /// <param name="name">The <c>VisibleName</c> screen files write.</param>
    public GameBuilder AddWindowFlag(string name) => AddWindowName("visible", "VisibleName", name);

    /// <summary>
    /// Lets screen files run an action the client part adds with <c>BindCommand</c> under the same name.
    /// </summary>
    /// <param name="name">The <c>ActionName</c> screen files write.</param>
    public GameBuilder AddWindowAction(string name) => AddWindowName("actions", "ActionName", name);

    /// <summary>Lets screen files fill a list the client part's window adds under the same name.</summary>
    /// <param name="name">The <c>ListName</c> screen files write.</param>
    public GameBuilder AddWindowList(string name) => AddWindowName("lists", "ListName", name);

    private GameBuilder AddWindowName(string kind, string variable, string name)
    {
        ThrowIfBuilt();
        ModuleNames.Check("window name", name, CurrentModule);
        _ = variable;
        _vocabulary = _vocabulary.WithWindowName(kind, name);
        return this;
    }

    private GameBuilder AddKind<T>(string word, string name)
    {
        ThrowIfBuilt();
        ModuleNames.Check(word, name, CurrentModule);
        try
        {
            _vocabulary = _vocabulary.Register<T>(name);
        }
        catch (ArgumentException exception)
        {
            throw new ModuleException($"{CurrentModule?.Name ?? "(program)"}: {exception.Message}", exception);
        }

        return this;
    }

    /// <summary>The server or client share of this builder, created on first use.</summary>
    public TPart Part<TPart>()
        where TPart : GamePartBuilder, new()
    {
        ThrowIfBuilt();
        if (!_parts.TryGetValue(typeof(TPart), out var part))
        {
            _parts.Add(typeof(TPart), part = new TPart());
            part.Game = this;
        }

        return (TPart)part;
    }

    /// <summary>Checks every registration and freezes the game.</summary>
    /// <exception cref="ModuleException">A registration is wrong.</exception>
    public GameModel Build()
    {
        ThrowIfBuilt();
        _built = true;

        var components = _components.Freeze(ComponentId.Movement);
        if (components.Length > 0 && components[^1].Number > 255)
        {
            throw new ModuleException($"A game holds at most 255 components; this one needs {components[^1].Number}.");
        }

        foreach (var component in components)
        {
            if (
                component.Type.GetCustomAttribute<ComponentAttribute>() is { Saved: true, Version: not 1 } saved
                && (
                    saved.Version < 1
                    || !component
                        .Type.GetInterfaces()
                        .Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ISaveUpgrade<>))
                )
            )
            {
                throw new ModuleException(
                    $"Component '{component.Name}' is saved at version {saved.Version} and needs ISaveUpgrade to load older saves."
                );
            }
        }

        foreach (var component in components)
        {
            if (
                component.Type.GetCustomAttribute<ComponentAttribute>() is { SeenBy: not Audience.Nobody }
                && HoldsHandle(component.Type)
                && !component
                    .Type.GetInterfaces()
                    .Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IClientForm<>))
            )
            {
                throw new ModuleException(
                    $"Component '{component.Name}' is seen by clients and holds an entity handle, which is the server's own. Implement IClientForm<{component.Type.Name}> and clear it there."
                );
            }
        }

        var model = new GameModel(
            components,
            _commands.Freeze(),
            _events.Freeze(),
            _definitions.Freeze(),
            [.. components.Select(c => (c.Name, c.Number, _visitors[c.Type]))],
            _loaders,
            _contracts,
            _vocabulary,
            [.. BuildEntityKinds(components)],
            [
                .. components
                    .Where(c => c.Type.GetCustomAttribute<ComponentAttribute>() is { Saved: true })
                    .Select(c => c.Number),
            ],
            [
                .. components
                    .Where(c => c.Type.GetCustomAttribute<ComponentAttribute>() is { SeenBy: Audience.Owner })
                    .Select(c => c.Number),
            ],
            [
                .. components
                    .Where(c => c.Type.GetCustomAttribute<ComponentAttribute>() is { SeenBy: Audience.Everyone })
                    .Select(c => c.Number),
            ],
            BuildRefusals()
        );

        // Name order, so a failure is the same whatever the registration order was.
        foreach (var part in _parts.OrderBy(p => p.Key.FullName, StringComparer.Ordinal))
        {
            model.Attach(part.Value.Complete(model));
        }

        return model;
    }

    private RefusalRegistry BuildRefusals()
    {
        if (_refusals.Count == 0)
        {
            return RefusalRegistry.Empty;
        }

        var next = Math.Max(256, _refusals.Values.Select(v => (int)(v.Fixed ?? 0)).DefaultIfEmpty(0).Max());

        return new RefusalRegistry([
            .. _refusals
                .OrderBy(pair => pair.Key.StartsWith("rpg.", StringComparison.Ordinal) ? 0 : 1)
                .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new RefusalEntry(
                    pair.Key,
                    pair.Value.Fixed ?? checked((ushort)++next),
                    pair.Value.TextKey,
                    pair.Value.Fallback
                ))
                .OrderBy(entry => entry.Code),
        ]);
    }

    private EntityKindRule[] BuildEntityKinds((string Name, Type Type, ushort Number)[] components)
    {
        var numbers = components.ToDictionary(c => c.Type, c => c.Number);
        var rules = new List<(string Owner, EntityKind Kind, ushort Marker, BitSet256 Required)>();
        foreach (var registration in _entityKinds)
        {
            if (!numbers.TryGetValue(registration.Marker, out var marker))
            {
                throw new ModuleException(
                    $"{registration.Owner}: entity kind {registration.Kind} is marked by {registration.Marker.Name}, which is not a registered component."
                );
            }

            if (rules.Any(rule => rule.Kind == registration.Kind))
            {
                throw new ModuleException(
                    $"{registration.Owner}: entity kind {registration.Kind} is already registered by {rules.First(rule => rule.Kind == registration.Kind).Owner}."
                );
            }

            if (rules.Any(rule => rule.Marker == marker))
            {
                throw new ModuleException(
                    $"{registration.Owner}: component {registration.Marker.Name} already marks entity kind {rules.First(rule => rule.Marker == marker).Kind}."
                );
            }

            var required = default(BitSet256);
            foreach (var type in registration.Required)
            {
                if (!numbers.TryGetValue(type, out var number))
                {
                    throw new ModuleException(
                        $"{registration.Owner}: entity kind {registration.Kind} requires {type.Name}, which is not a registered component."
                    );
                }

                required.Set(number);
            }

            rules.Add((registration.Owner, registration.Kind, marker, required));
        }

        // A marker another kind also requires is a fallback, so it is checked after the specific markers.
        return
        [
            .. rules
                .OrderBy(rule => rules.Any(other => other.Kind != rule.Kind && other.Required.Has(rule.Marker)) ? 1 : 0)
                .ThenBy(rule => rule.Kind)
                .Select(rule => new EntityKindRule(rule.Kind, rule.Marker, rule.Required)),
        ];
    }

    // Looks through every field, so a handle inside a nested struct or an inline array counts.
    private static bool HoldsHandle(Type type) =>
        type == typeof(EntityHandle)
        || (
            type.IsValueType
            && !type.IsPrimitive
            && !type.IsEnum
            && type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Any(field => field.FieldType != type && HoldsHandle(field.FieldType))
        );

    private GameBuilder AddComponentCore<T>(string name, ushort? number)
        where T : unmanaged
    {
        ThrowIfBuilt();
        if (number is not null && !Registry.IsEngine(CurrentModule))
        {
            throw new ModuleException(
                $"{CurrentModule?.Name ?? "(program)"}: component '{name}' asks for number {number}, which belongs to the engine."
            );
        }

        _components.Add(name, typeof(T), CurrentModule, number);
        _visitors.Add(typeof(T), static (visitor, n, id) => visitor.Component<T>(n, id));
        return this;
    }

    private GameBuilder AddContract<T>(Registry registry, string name)
        where T : struct, IWireContract<T>
    {
        Add(registry, name, typeof(T));
        _contracts.TryAdd(typeof(T), static (visitor, n, id) => visitor.Contract<T>(n, id));
        return this;
    }

    private GameBuilder Add(Registry registry, string name, Type type)
    {
        ThrowIfBuilt();
        registry.Add(name, type, CurrentModule);
        return this;
    }

    private string NameOf<T, TAttribute>(Func<TAttribute, string> name)
        where TAttribute : Attribute =>
        typeof(T).GetCustomAttribute<TAttribute>() is { } attribute
            ? name(attribute)
            : throw new ModuleException(
                $"{CurrentModule?.Name ?? "(program)"}: {typeof(T).Name} needs a [{typeof(TAttribute).Name.Replace("Attribute", "", StringComparison.Ordinal)}(\"mygame.thing\")] attribute."
            );

    private void ThrowIfBuilt()
    {
        if (_built)
        {
            throw new InvalidOperationException("The game is already built; register everything before Build().");
        }
    }
}

/// <summary>A server or client package's share of a game: collects registrations, then freezes them.</summary>
public abstract class GamePartBuilder
{
    /// <summary>The builder this part belongs to.</summary>
    public GameBuilder Game
    {
        get => field ?? throw new InvalidOperationException("Part is not attached to a GameBuilder.");
        internal set;
    }

    /// <summary>Checks the registrations against the frozen game and returns the frozen part.</summary>
    public abstract object Complete(GameModel model);
}
