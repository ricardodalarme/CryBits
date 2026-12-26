using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using System.Collections.Immutable;
using System.Reflection;
using CryBits.Simulation.Effects;
using CryBits.Simulation.Scheduling;
using CryBits.Contracts.Modules.Wire;
using CryBits.Simulation.Buffers;

namespace CryBits.Simulation.Modules;

/// <summary>The server part of a feature: its systems. Client programs cannot reference it.</summary>
public interface IServerModule
{
    /// <summary>Registers the feature's systems.</summary>
    void Configure(ServerBuilder server);
}

/// <summary>Declares that a system reads a command, so startup can tell when nothing would ever arrive.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class HandlesAttribute(Type command) : Attribute
{
    /// <summary>The command struct.</summary>
    public Type Command => command;
}

/// <summary>Collects the systems of a game.</summary>
public sealed class ServerBuilder : GamePartBuilder
{
    private readonly List<SystemRegistration> _systems = [];
    private readonly List<EffectHandlerRegistration> _effectHandlers = [];
    private readonly List<(string First, string Then)> _orders = [];
    private readonly Dictionary<Type, (string Module, object Receive)> _receivers = [];
    private readonly List<(string Module, Type Sent, Action<IEventDeliveryVisitor> Visit)> _deliveries = [];

    /// <summary>
    /// Turns a command into the form a system reads, instead of <see cref="PlayerCommand{T}"/>. A
    /// <see cref="CryBits.Contracts.Common.CommandValidationException"/> or an argument error it throws
    /// refuses the command.
    /// </summary>
    /// <typeparam name="TWire">The registered command.</typeparam>
    /// <typeparam name="TCommand">What the system reads from the command buffer.</typeparam>
    public ServerBuilder ReceiveCommand<TWire, TCommand>(Func<PlayerCommand<TWire>, TCommand> receive)
        where TWire : struct
        where TCommand : struct
    {
        ArgumentNullException.ThrowIfNull(receive);
        Action<PlayerCommand<TWire>, CommandBuffer> append = (command, buffer) => buffer.Add(receive(command));
        var owner = Game.CurrentModule?.Name ?? "(program)";
        if (!_receivers.TryAdd(typeof(TWire), (owner, append)))
        {
            throw new ModuleException($"{owner}: {typeof(TWire).Name} already has a receiver.");
        }

        return this;
    }

    /// <summary>
    /// Sends a fact a system emits to the players a rule chooses: a party, the two sides of a trade, or
    /// anything else a <see cref="ToPlayer{T}"/> or <see cref="ToZone{T}"/> cannot say.
    /// </summary>
    /// <typeparam name="TFact">What systems emit.</typeparam>
    /// <typeparam name="TSent">The registered event clients receive.</typeparam>
    /// <param name="delivery">Chooses the players and what each receives.</param>
    /// <param name="maxPerTick">The most one player is sent in a tick.</param>
    public ServerBuilder SendEvent<TFact, TSent>(EventDelivery<TFact, TSent> delivery, int maxPerTick = int.MaxValue)
        where TFact : struct
        where TSent : struct, IWireContract<TSent>
    {
        ArgumentNullException.ThrowIfNull(delivery);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPerTick);
        _deliveries.Add((
            Game.CurrentModule?.Name ?? "(program)",
            typeof(TSent),
            visitor => visitor.Delivery(delivery, maxPerTick)));
        return this;
    }

    /// <summary>Sends a registered event, as it is, to the players a rule chooses.</summary>
    /// <typeparam name="TEvent">The registered event, which systems emit.</typeparam>
    /// <param name="audience">Whether one player is told.</param>
    public ServerBuilder SendEvent<TEvent>(EventAudience<TEvent> audience)
        where TEvent : struct, IWireContract<TEvent>
    {
        ArgumentNullException.ThrowIfNull(audience);
        return SendEvent((in TEvent fact, IEventViewer viewer, out TEvent sent) =>
        {
            sent = fact;
            return audience(in fact, viewer);
        });
    }

    /// <summary>
    /// Runs one system or stage before another. For a program that combines two modules which do not know
    /// each other.
    /// </summary>
    /// <param name="first">A system or stage name.</param>
    /// <param name="then">A system or stage name added by a module.</param>
    public ServerBuilder Order(string first, string then)
    {
        ArgumentException.ThrowIfNullOrEmpty(first);
        ArgumentException.ThrowIfNullOrEmpty(then);
        _orders.Add((first, then));
        return this;
    }

    /// <summary>Adds a system that needs nothing to be constructed.</summary>
    /// <param name="name">Overrides the name of the system's <c>[System]</c> attribute.</param>
    /// <param name="stage">Overrides the stage of the attribute.</param>
    public ServerBuilder AddSystem<TSystem>(string? name = null, string? stage = null)
        where TSystem : ISystem, new() => Add(typeof(TSystem), static _ => new TSystem(), false, name, stage);

    /// <summary>Adds a system constructed with its module's settings. Called once per zone.</summary>
    public ServerBuilder AddSystem<TSystem>(Func<TSystem> create, string? name = null, string? stage = null)
        where TSystem : ISystem => Add(typeof(TSystem), _ => create(), false, name, stage);

    /// <summary>Adds a system that needs services of the zone it runs in. Called once per zone.</summary>
    public ServerBuilder AddSystem<TSystem>(
        Func<IServiceProvider, TSystem> create,
        string? name = null,
        string? stage = null)
        where TSystem : ISystem => Add(typeof(TSystem), services => create(services), true, name, stage);

    /// <summary>Registers an effect handler and the components it reads and writes.</summary>
    /// <typeparam name="TEffect">The effect record type the handler applies.</typeparam>
    /// <param name="handler">The handler that applies the effect.</param>
    /// <param name="reads">The module or engine component types the handler reads, or <see langword="null"/> for none.</param>
    /// <param name="writes">The module or engine component types the handler writes, or <see langword="null"/> for none.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
    public ServerBuilder AddEffectHandler<TEffect>(
        IEffectHandler<TEffect> handler,
        Type[]? reads = null,
        Type[]? writes = null)
        where TEffect : Effect
    {
        ArgumentNullException.ThrowIfNull(handler);
        var module = Game.CurrentModule;
        var owner = module?.Name ?? "(program)";
        _effectHandlers.Add(new EffectHandlerRegistration(
            typeof(TEffect),
            owner,
            reads is null ? null : [.. reads],
            writes is null ? null : [.. writes],
            registry => registry.Register(handler, reads, writes)));
        return this;
    }

    /// <inheritdoc />
    public override object Complete(GameModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var handled = new HashSet<Type>();
        foreach (var system in _systems)
        {
            var attribute = system.Type.GetCustomAttribute<SystemAttribute>()!;
            foreach (var component in attribute.Reads.Concat(attribute.Writes))
            {
                if (!model.Components.Contains(component))
                {
                    throw new ModuleException(
                        $"{system.Module}: {system.Type.Name} uses {component.Name}, which no module registers with AddComponent. "
                        + "Engine components come from RpgShared.");
                }
            }

            foreach (var handles in system.Type.GetCustomAttributes<HandlesAttribute>())
            {
                if (!model.Commands.Contains(handles.Command))
                {
                    throw new ModuleException(
                        $"{system.Module}: {system.Type.Name} handles {handles.Command.Name}, which no module registers with AddCommand, so it would never receive one.");
                }

                handled.Add(handles.Command);
            }
        }

        foreach (var (first, then) in _orders)
        {
            if (!_systems.Exists(s => s.Name == then || s.Stage == then))
            {
                var known = _systems.SelectMany(s => new[] { s.Name, s.Stage }).OfType<string>()
                    .Distinct().Order(StringComparer.Ordinal);
                throw new ModuleException(
                    $"Cannot run '{then}' after '{first}': no module adds '{then}'. Known names: {string.Join(", ", known)}.");
            }
        }

        var effectHandlers = EffectHandlerRegistry.BuiltIn;
        foreach (var registration in _effectHandlers)
        {
            foreach (var component in (registration.Reads ?? []).Concat(registration.Writes ?? []))
            {
                if (!model.Components.Contains(component))
                {
                    throw new ModuleException(
                        $"{registration.Module}: the effect handler for {registration.EffectType.Name} uses {component.Name}, which no module registers with AddComponent.");
                }
            }

            if (effectHandlers.Contains(registration.EffectType))
            {
                throw new ModuleException(
                    $"{registration.Module}: the effect type {registration.EffectType.Name} already has a handler.");
            }

            effectHandlers = registration.Register(effectHandlers);
        }

        foreach (var name in model.Effects.Names)
        {
            if (model.Effects.TryGetType(name, out var type) && !effectHandlers.Contains(type))
            {
                model.Warn($"No server module adds a handler for the effect '{name}', so using it does nothing.");
            }
        }

        foreach (var (type, receiver) in _receivers)
        {
            if (!model.Commands.Contains(type))
            {
                throw new ModuleException(
                    $"{receiver.Module}: {type.Name} is received but no module registers it with AddCommand.");
            }
        }

        foreach (var delivery in _deliveries)
        {
            if (!model.Events.Contains(delivery.Sent))
            {
                throw new ModuleException(
                    $"{delivery.Module}: {delivery.Sent.Name} is sent but no module registers it with AddEvent.");
            }
        }

        var server = new ServerModel(
            model,
            [
                .. _systems
                    .Select(s => s with
                    {
                        After = [.. _orders.Where(o => o.Then == s.Name || o.Then == s.Stage)
                            .Select(o => o.First).Order(StringComparer.Ordinal)],
                    })
                    .OrderBy(s => s.Name, StringComparer.Ordinal),
            ],
            effectHandlers,
            _receivers.ToDictionary(r => r.Key, r => r.Value.Receive),
            [.. _deliveries.Select(d => d.Visit)]);

        // Fails at startup, not on the first zone. Systems that need services are checked with the first zone.
        if (!_systems.Exists(s => s.NeedsServices))
        {
            _ = server.CreateSystems(server.CreateWorld());
        }

        // The engine's own commands are handled by RpgServer, which a test world may leave out.
        foreach (var command in model.Commands.Names.Where(n => !n.StartsWith("rpg.", StringComparison.Ordinal)))
        {
            if (!handled.Any(type => model.Commands.NameOf(type) == command)
                && !_receivers.Keys.Any(type => model.Commands.NameOf(type) == command))
            {
                model.Warn($"No system declares [Handles] for the command '{command}', so sending it does nothing.");
            }
        }

        return server;
    }

    private ServerBuilder Add(
        Type type,
        Func<IServiceProvider, ISystem> create,
        bool needsServices,
        string? name,
        string? stage)
    {
        var module = Game.CurrentModule;
        var owner = module?.Name ?? "(program)";
        var attribute = type.GetCustomAttribute<SystemAttribute>()
            ?? throw new ModuleException($"{owner}: {type.Name} needs a [System] attribute.");
        var systemName = name ?? attribute.Name
            ?? throw new ModuleException($"{owner}: {type.Name} needs a name: [System(Name = \"mygame.thing\")].");
        ModuleNames.Check("system", systemName, module);

        if (_systems.Find(s => s.Type == type || s.Name == systemName) is { } other)
        {
            throw new ModuleException(
                $"{owner}: system '{systemName}' ({type.Name}) clashes with '{other.Name}' ({other.Type.Name}) added by {other.Module}.");
        }

        _systems.Add(new SystemRegistration(type, systemName, stage ?? attribute.Stage, owner, create, needsServices));
        return this;
    }
}

internal sealed record EffectHandlerRegistration(
    Type EffectType,
    string Module,
    Type[]? Reads,
    Type[]? Writes,
    Func<EffectHandlerRegistry, EffectHandlerRegistry> Register);

internal sealed record SystemRegistration(
    Type Type,
    string Name,
    string? Stage,
    string Module,
    Func<IServiceProvider, ISystem> Create,
    bool NeedsServices)
{
    /// <summary>Names the program asked this system to run after.</summary>
    public ImmutableArray<string> After { get; init; } = [];
}
