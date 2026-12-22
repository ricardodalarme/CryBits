using System.Collections.Immutable;
using System.Reflection;
using CryBits.Simulation.Scheduling;

namespace CryBits.Modules.Server;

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

        var server = new ServerModel(model, [.. _systems.OrderBy(s => s.Name, StringComparer.Ordinal)]);

        // Fails at startup, not on the first zone. Systems that need services are checked with the first zone.
        if (!_systems.Exists(s => s.NeedsServices))
        {
            _ = server.CreateSystems(server.CreateWorld());
        }

        foreach (var command in model.Commands.Names)
        {
            if (!handled.Any(type => model.Commands.NameOf(type) == command))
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

internal sealed record SystemRegistration(
    Type Type,
    string Name,
    string? Stage,
    string Module,
    Func<IServiceProvider, ISystem> Create,
    bool NeedsServices);
