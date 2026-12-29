using CryBits.Content.Definitions.Npcs;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Places;

/// <summary>
/// A place a player can open at an NPC or from an event command, such as a shop, bank, crafting station,
/// or a game's own counter.
/// </summary>
public interface IPlaceHandler
{
    /// <summary>The stable lowercase name of this place kind (for example <c>shop</c>, <c>bank</c>, <c>crafting</c>).</summary>
    string Name { get; }

    /// <summary>The session component type that records whether a player has this place open.</summary>
    Type SessionComponent { get; }

    /// <summary>Returns <see langword="true"/> when the player currently has this place open.</summary>
    /// <param name="world">The world to inspect.</param>
    /// <param name="actor">The player entity.</param>
    bool IsOpen(World world, EntityHandle actor);

    /// <summary>Opens this place when the player talks to an NPC, if that NPC offers it.</summary>
    /// <param name="context">The current tick context.</param>
    /// <param name="actor">The player entity.</param>
    /// <param name="npc">The NPC being talked to.</param>
    /// <param name="speaker">The NPC definition.</param>
    /// <param name="refusal">Why opening was refused, when the NPC offers this place but refused it.</param>
    /// <returns><see langword="true"/> when the place opened.</returns>
    bool TryOpenFromNpc(
        in SystemContext context,
        EntityHandle actor,
        EntityHandle npc,
        NpcDefinition speaker,
        out CommandRejectionReason refusal
    );

    /// <summary>Opens this place by definition identity (for example from an event command).</summary>
    /// <param name="context">The current tick context.</param>
    /// <param name="actor">The player entity.</param>
    /// <param name="targetId">The place definition identity.</param>
    /// <param name="source">The event or entity offering the place, or <see cref="EntityHandle.None"/>.</param>
    /// <param name="refusal">Why opening was refused.</param>
    /// <returns><see langword="true"/> when the place opened.</returns>
    bool TryOpen(
        in SystemContext context,
        EntityHandle actor,
        Guid targetId,
        EntityHandle source,
        out CommandRejectionReason refusal
    );

    /// <summary>Closes this place for the player if it is open.</summary>
    /// <param name="context">The current tick context.</param>
    /// <param name="actor">The player entity.</param>
    void Close(in SystemContext context, EntityHandle actor);
}

/// <summary>The registered places a player can open (shops, banks, crafting stations and game places).</summary>
public sealed class PlaceRegistry
{
    private readonly Dictionary<string, IPlaceHandler> _byName = [];
    private readonly List<IPlaceHandler> _handlers = [];
    private readonly List<Type> _components = [];

    /// <summary>An empty registry for callers or tests with no registered places.</summary>
    public static PlaceRegistry Empty { get; } = new();

    /// <summary>All registered session component types.</summary>
    public IReadOnlyList<Type> SessionComponents => _components;

    /// <summary>Registers a place handler.</summary>
    /// <param name="handler">The handler to add.</param>
    internal void Add(IPlaceHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentException.ThrowIfNullOrWhiteSpace(handler.Name);
        if (!_byName.TryAdd(handler.Name, handler))
        {
            throw new InvalidOperationException($"A place named '{handler.Name}' is already registered.");
        }

        _handlers.Add(handler);
        if (!_components.Contains(handler.SessionComponent))
        {
            _components.Add(handler.SessionComponent);
        }
    }

    /// <summary>Returns <see langword="true"/> when the player has any registered place open.</summary>
    /// <param name="world">The world to inspect.</param>
    /// <param name="actor">The player entity.</param>
    public bool HasOpenPlace(World world, EntityHandle actor)
    {
        ArgumentNullException.ThrowIfNull(world);
        for (var index = 0; index < _handlers.Count; index++)
        {
            if (_handlers[index].IsOpen(world, actor))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Tries to open every registered place offered by an NPC.</summary>
    /// <param name="context">The current tick context.</param>
    /// <param name="actor">The player entity.</param>
    /// <param name="npc">The NPC being talked to.</param>
    /// <param name="speaker">The NPC definition.</param>
    /// <param name="refusal">The first specific refusal returned, or <see cref="CommandRejectionReason.InvalidState"/>.</param>
    /// <returns><see langword="true"/> when at least one place opened.</returns>
    public bool TryOpenFromNpc(
        in SystemContext context,
        EntityHandle actor,
        EntityHandle npc,
        NpcDefinition speaker,
        out CommandRejectionReason refusal
    )
    {
        refusal = CommandRejectionReason.InvalidState;
        var opened = false;
        for (var index = 0; index < _handlers.Count; index++)
        {
            if (_handlers[index].TryOpenFromNpc(in context, actor, npc, speaker, out var reason))
            {
                opened = true;
            }
            else if (
                !opened
                && refusal == CommandRejectionReason.InvalidState
                && reason != CommandRejectionReason.InvalidState
            )
            {
                refusal = reason;
            }
        }

        return opened;
    }

    /// <summary>Opens a place by its registered name and definition identity.</summary>
    /// <param name="name">The registered place name.</param>
    /// <param name="context">The current tick context.</param>
    /// <param name="actor">The player entity.</param>
    /// <param name="targetId">The place definition identity.</param>
    /// <param name="source">The event or entity offering the place, or <see cref="EntityHandle.None"/>.</param>
    /// <param name="refusal">Why opening was refused.</param>
    /// <returns><see langword="true"/> when the place opened.</returns>
    public bool TryOpen(
        string name,
        in SystemContext context,
        EntityHandle actor,
        Guid targetId,
        EntityHandle source,
        out CommandRejectionReason refusal
    )
    {
        if (!_byName.TryGetValue(name, out var handler))
        {
            refusal = CommandRejectionReason.InvalidState;
            return false;
        }

        return handler.TryOpen(in context, actor, targetId, source, out refusal);
    }

    /// <summary>Closes every open registered place for the player.</summary>
    /// <param name="context">The current tick context.</param>
    /// <param name="actor">The player entity.</param>
    public void CloseAll(in SystemContext context, EntityHandle actor)
    {
        for (var index = 0; index < _handlers.Count; index++)
        {
            if (_handlers[index].IsOpen(context.World, actor))
            {
                _handlers[index].Close(in context, actor);
            }
        }
    }
}

/// <summary>Registers places that players can open from NPCs or events.</summary>
public static class PlaceModules
{
    extension(ServerBuilder server)
    {
        /// <summary>Registers a place handler.</summary>
        /// <param name="handler">The place handler to register.</param>
        public ServerBuilder AddPlace(IPlaceHandler handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            server.Registry<PlaceRegistrations>().Add(handler);
            return server;
        }

        /// <summary>Registers a place handler built from each zone's services.</summary>
        /// <param name="factory">Creates the place handler for one zone.</param>
        public ServerBuilder AddPlace(Func<IServiceProvider, IPlaceHandler> factory)
        {
            ArgumentNullException.ThrowIfNull(factory);
            server.Registry<PlaceRegistrations>().Add(factory);
            return server;
        }
    }

    extension(ServerModel server)
    {
        /// <summary>Builds the place registry for one zone from its services.</summary>
        /// <param name="services">The zone's service provider.</param>
        public PlaceRegistry ResolvePlaces(IServiceProvider services)
        {
            ArgumentNullException.ThrowIfNull(services);
            return server.Registry<PlaceRegistrations>().Resolve(services);
        }
    }
}

internal sealed class PlaceRegistrations : IServerRegistry
{
    private readonly List<Func<IServiceProvider, IPlaceHandler>> _factories = [];

    public void Add(IPlaceHandler handler) => _factories.Add(_ => handler);

    public void Add(Func<IServiceProvider, IPlaceHandler> factory) => _factories.Add(factory);

    public PlaceRegistry Resolve(IServiceProvider services)
    {
        var registry = new PlaceRegistry();
        foreach (var factory in _factories)
        {
            registry.Add(factory(services));
        }

        return registry;
    }

    public bool Handles(Type type) => false;

    public void Complete(GameModel game) { }
}
