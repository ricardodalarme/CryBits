using System.Collections.Immutable;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CryBits.Simulation.Ecs;

namespace ModuleSpike.Api;

/// <summary>The shared part of a feature: definitions, components, commands and events.</summary>
public interface IGameModule
{
    void Configure(GameBuilder game);
}

[AttributeUsage(AttributeTargets.Struct)]
public sealed class ComponentAttribute(string name) : Attribute
{
    public string Name => name;
}

[AttributeUsage(AttributeTargets.Struct)]
public sealed class CommandAttribute(string name) : Attribute
{
    public string Name => name;
}

[AttributeUsage(AttributeTargets.Struct)]
public sealed class EventAttribute(string name) : Attribute
{
    public string Name => name;
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class DefinitionAttribute(string name) : Attribute
{
    public string Name => name;
}

/// <summary>A command a player sent. The engine fills the actor, so a module never trusts a client for it.</summary>
public readonly record struct PlayerCommand<T>(CryBits.Core.Ids.EntityHandle Actor, T Command)
    where T : struct;

/// <summary>A startup error. The message names the module.</summary>
public sealed class ModuleException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A server or client package's share of a game: collects registrations, then freezes them.</summary>
public abstract class GamePartBuilder
{
    public abstract object Complete(GameModel model);
}

public sealed partial class GameBuilder
{
    private readonly HashSet<Type> _modules = [];
    private readonly Registry _components = new("component");
    private readonly Registry _commands = new("command");
    private readonly Registry _events = new("event");
    private readonly Registry _definitions = new("definition");
    private readonly Dictionary<ushort, Action<ComponentRegistry, ushort>> _register = [];
    private readonly Dictionary<Type, GamePartBuilder> _parts = [];
    private readonly Dictionary<string, Action<ComponentRegistry, ushort>> _componentFactories = [];
    private bool _built;

    /// <summary>The module being configured, for error messages.</summary>
    public string CurrentModule { get; private set; } = "(program)";

    public GameBuilder Add<TModule>()
        where TModule : IGameModule, new() =>
        Configure(typeof(TModule), () => new TModule().Configure(this));

    /// <summary>Runs one module's registrations. Server and client packages build on this.</summary>
    public GameBuilder Configure(Type module, Action configure)
    {
        ThrowIfBuilt();
        if (!_modules.Add(module))
        {
            throw new ModuleException($"Module {module.Name} is added twice (second time by {CurrentModule}).");
        }

        var previous = CurrentModule;
        CurrentModule = module.Name;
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

    public GameBuilder AddComponent<T>()
        where T : unmanaged => AddComponent<T>(NameOf<T, ComponentAttribute>(a => a.Name));

    /// <summary>For types that cannot carry the attribute yet.</summary>
    public GameBuilder AddComponent<T>(string name)
        where T : unmanaged
    {
        Add(_components, name, typeof(T));
        _componentFactories.Add(name, static (registry, id) => registry.Register<T>(id));
        return this;
    }

    public GameBuilder AddCommand<T>()
        where T : struct => AddCommand<T>(NameOf<T, CommandAttribute>(a => a.Name));

    public GameBuilder AddCommand<T>(string name)
        where T : struct => Add(_commands, name, typeof(T));

    public GameBuilder AddEvent<T>()
        where T : struct => AddEvent<T>(NameOf<T, EventAttribute>(a => a.Name));

    public GameBuilder AddEvent<T>(string name)
        where T : struct => Add(_events, name, typeof(T));

    public GameBuilder AddDefinition<T>()
        where T : class => Add(_definitions, NameOf<T, DefinitionAttribute>(a => a.Name), typeof(T));

    public TPart Part<TPart>()
        where TPart : GamePartBuilder, new()
    {
        ThrowIfBuilt();
        if (!_parts.TryGetValue(typeof(TPart), out var part))
        {
            _parts.Add(typeof(TPart), part = new TPart());
        }

        return (TPart)part;
    }

    public GameModel Build()
    {
        ThrowIfBuilt();
        _built = true;

        var components = _components.Freeze();
        if (components.Names.Length > 255)
        {
            throw new ModuleException($"A game holds at most 255 components; this one has {components.Names.Length}.");
        }

        var model = new GameModel(
            components,
            _commands.Freeze(),
            _events.Freeze(),
            _definitions.Freeze(),
            [.. components.Names.Select(n => _componentFactories[n])]);

        // Name order, so a failure is the same whatever the registration order was.
        foreach (var part in _parts.OrderBy(p => p.Key.FullName, StringComparer.Ordinal))
        {
            model.Attach(part.Value.Complete(model));
        }

        return model;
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
                $"{CurrentModule}: {typeof(T).Name} needs a [{typeof(TAttribute).Name.Replace("Attribute", "")}(\"mygame.thing\")] attribute.");

    private void ThrowIfBuilt()
    {
        if (_built)
        {
            throw new InvalidOperationException("The game is already built; register everything before Build().");
        }
    }

    private sealed partial class Registry(string kind)
    {
        private readonly Dictionary<string, (Type Type, string Module)> _byName = new(StringComparer.Ordinal);
        private readonly Dictionary<Type, string> _byType = [];

        public void Add(string name, Type type, string module)
        {
            if (!NamePattern().IsMatch(name))
            {
                throw new ModuleException($"{module}: {kind} name '{name}' must look like 'mygame.thing', lowercase.");
            }

            if (_byName.TryGetValue(name, out var other))
            {
                throw new ModuleException($"{module}: {kind} name '{name}' is already used by {other.Module}.");
            }

            if (_byType.TryGetValue(type, out var existing))
            {
                throw new ModuleException(
                    $"{module}: {type.Name} is already registered as {kind} '{existing}' by {_byName[existing].Module}.");
            }

            _byName.Add(name, (type, module));
            _byType.Add(type, name);
        }

        public NameTable Freeze() => new(
            kind,
            [.. _byName.Keys.Order(StringComparer.Ordinal)],
            _byType.ToDictionary(p => p.Key, p => p.Value));

        [GeneratedRegex(@"^[a-z0-9_]+(\.[a-z0-9_]+)+$")]
        private static partial Regex NamePattern();
    }
}

/// <summary>Names sorted ordinally; the wire number is the position, starting at 1.</summary>
public sealed class NameTable
{
    private readonly Dictionary<Type, ushort> _numbers;
    private readonly string _kind;

    internal NameTable(string kind, ImmutableArray<string> names, Dictionary<Type, string> types)
    {
        _kind = kind;
        Names = names;
        _numbers = types.ToDictionary(p => p.Key, p => (ushort)(names.IndexOf(p.Value) + 1));
    }

    public ImmutableArray<string> Names { get; }

    public bool Contains(Type type) => _numbers.ContainsKey(type);

    public ushort NumberOf<T>() => _numbers.TryGetValue(typeof(T), out var number)
        ? number
        : throw new KeyNotFoundException($"{typeof(T).Name} is not a registered {_kind}.");
}

/// <summary>Everything a game is made of. Immutable, with no static state behind it.</summary>
public sealed class GameModel
{
    private readonly ImmutableArray<Action<ComponentRegistry, ushort>> _componentFactories;
    private readonly Dictionary<Type, object> _parts = [];

    internal GameModel(
        NameTable components,
        NameTable commands,
        NameTable events,
        NameTable definitions,
        ImmutableArray<Action<ComponentRegistry, ushort>> componentFactories)
    {
        (Components, Commands, Events, Definitions) = (components, commands, events, definitions);
        _componentFactories = componentFactories;

        var text = new StringBuilder();
        foreach (var table in new[] { components, commands, events, definitions })
        {
            text.AppendJoin('\n', table.Names).Append('\0');
        }

        ContractHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    public NameTable Components { get; }

    public NameTable Commands { get; }

    public NameTable Events { get; }

    public NameTable Definitions { get; }

    /// <summary>Compared in the handshake. The spike hashes names only.</summary>
    public string ContractHash { get; }

    /// <summary>A new world with every component of this game registered.</summary>
    public World CreateWorld()
    {
        var world = new World();
        for (var i = 0; i < _componentFactories.Length; i++)
        {
            _componentFactories[i](world.Components, (ushort)(i + 1));
        }

        return world;
    }

    public TPart Part<TPart>()
        where TPart : class => (TPart)_parts[typeof(TPart)];

    internal void Attach(object part) => _parts.Add(part.GetType(), part);
}
