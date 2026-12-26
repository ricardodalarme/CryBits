using CryBits.Contracts.Modules;
using System.Collections.Immutable;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Buffers;

namespace CryBits.Simulation.Modules;

/// <summary>The frozen server part of a game.</summary>
public sealed class ServerModel
{
    private readonly ImmutableArray<SystemRegistration> _systems;
    private readonly Dictionary<Type, object> _receivers;
    private readonly Dictionary<Type, IServerRegistry> _registries;
    private readonly ImmutableArray<Action<IEventDeliveryVisitor>> _deliveries;

    internal ServerModel(
        GameModel game,
        ImmutableArray<SystemRegistration> systems,
        Dictionary<Type, IServerRegistry> registries,
        Dictionary<Type, object> receivers,
        ImmutableArray<Action<IEventDeliveryVisitor>> deliveries) =>
        (Game, _systems, _registries, _receivers, _deliveries) =
            (game, systems, registries, receivers, deliveries);

    /// <summary>Appends a received command in the form its feature's system reads.</summary>
    /// <typeparam name="T">The command type.</typeparam>
    /// <param name="command">The decoded command.</param>
    /// <param name="destination">The zone's command buffer.</param>
    public void Receive<T>(in PlayerCommand<T> command, CommandBuffer destination)
        where T : struct
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (_receivers.TryGetValue(typeof(T), out var receiver))
        {
            ((Action<PlayerCommand<T>, CommandBuffer>)receiver)(command, destination);
        }
        else
        {
            destination.Add(command);
        }
    }

    /// <summary>Visits the events that have their own audience rules.</summary>
    public void VisitDeliveries(IEventDeliveryVisitor visitor)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        foreach (var delivery in _deliveries)
        {
            delivery(visitor);
        }
    }

    /// <summary>The game this belongs to.</summary>
    public GameModel Game { get; }

    /// <summary>What one feature collected; an empty registry when no module used it.</summary>
    /// <typeparam name="T">The registry type.</typeparam>
    public T Registry<T>()
        where T : class, IServerRegistry, new() =>
        _registries.TryGetValue(typeof(T), out var registry) ? (T)registry : new T();

    /// <summary>The registered system types, in canonical name order.</summary>
    public ImmutableArray<Type> SystemTypes => [.. _systems.Select(s => s.Type)];

    /// <summary>Returns <see langword="true"/> when this server model registers <typeparamref name="TSystem"/>.</summary>
    /// <typeparam name="TSystem">The system type to check for.</typeparam>
    public bool HasSystem<TSystem>()
        where TSystem : ISystem => _systems.Any(s => s.Type == typeof(TSystem));

    /// <summary>A new world with every component of the game.</summary>
    public World CreateWorld()
    {
        var world = new World();
        RegisterComponents(world);
        return world;
    }

    /// <summary>Registers every component of the game in an empty world.</summary>
    public void RegisterComponents(World world)
    {
        ArgumentNullException.ThrowIfNull(world);
        Game.VisitComponents(new Registrar(world.Components, Game.SavedComponents));
    }

    /// <summary>
    /// Fresh instances of the game's systems, one set per zone. They throw when they write a component they
    /// did not declare. A host can schedule them beside systems of its own.
    /// </summary>
    /// <param name="services">What systems registered with a service factory are built from.</param>
    public SystemDescriptor[] CreateDescriptors(IServiceProvider? services = null) =>
    [
        .. _systems.Select(s =>
        {
            ISystem instance = s.NeedsServices
                ? s.Create(services ?? throw new ModuleException(
                    $"{s.Module}: {s.Type.Name} needs zone services and none were given."))
                : s.Create(null!);
            return instance is IDescribedSystem described
                ? described.CreateDescriptor(enforceWrites: true, s.Name, s.Stage, s.After)
                : SystemDescriptor.FromInstance(instance, s.Name, s.Stage, enforceWrites: true, s.After);
        }),
    ];

    /// <summary>The systems of one zone, ordered and checked.</summary>
    /// <exception cref="ModuleException">The systems cannot be ordered.</exception>
    public SystemGraph CreateSystems(
        World world,
        IServiceProvider? services = null,
        ISystemPhaseBoundary? boundary = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        try
        {
            return SystemGraph.Build(world.Components, CreateDescriptors(services), boundary);
        }
        catch (SystemGraphException error)
        {
            var modules = _systems.Where(s => error.Participants.Contains(s.Type))
                .Select(s => s.Module).Distinct().Order(StringComparer.Ordinal);
            throw new ModuleException($"{string.Join(", ", modules)}: {error.Message}", error);
        }
    }

    private sealed class Registrar(ComponentRegistry registry, System.Collections.Immutable.ImmutableArray<ushort> saved)
        : IComponentVisitor
    {
        public void Component<T>(string name, ushort number)
            where T : unmanaged => registry.Register<T>(number, IsSaved(number) ? name : null);

        private bool IsSaved(ushort number)
        {
            for (var index = 0; index < saved.Length; index++)
            {
                if (saved[index] == number)
                {
                    return true;
                }
            }

            return false;
        }
    }
}

/// <summary>Adds server parts to a game.</summary>
public static class ServerExtensions
{
    /// <summary>Adds the server part of a feature.</summary>
    public static GameBuilder AddServer<TModule>(this GameBuilder game)
        where TModule : IServerModule, new() => game.AddServer(new TModule());

    /// <summary>Adds the server part of a feature that was constructed with its settings.</summary>
    public static GameBuilder AddServer(this GameBuilder game, IServerModule module)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(module);
        var server = game.Part<ServerBuilder>();
        return game.Run(module.GetType(), () => module.Configure(server));
    }

    /// <summary>
    /// Orders the systems of two modules that do not know each other: <paramref name="first"/> runs before
    /// <paramref name="then"/>.
    /// </summary>
    public static GameBuilder OrderSystems(this GameBuilder game, string first, string then)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.Part<ServerBuilder>().Order(first, then);
        return game;
    }

    /// <summary>The server part of a built game.</summary>
    public static ServerModel Server(this GameModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.Part<ServerModel>();
    }
}
