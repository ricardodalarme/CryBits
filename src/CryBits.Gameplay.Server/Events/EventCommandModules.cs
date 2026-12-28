using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Events;

/// <summary>Runs one kind of event command a game added with <c>AddEventCommand</c>.</summary>
/// <typeparam name="TCommand">The command record type.</typeparam>
public interface IEventCommandHandler<in TCommand>
    where TCommand : EventCommand
{
    /// <summary>Runs the command for the player the event plays for; the event then goes on.</summary>
    /// <param name="context">The tick the event system is running in.</param>
    /// <param name="actor">The player.</param>
    /// <param name="command">The command as the content wrote it.</param>
    void Run(in SystemContext context, EntityHandle actor, TCommand command);
}

/// <summary>The handlers of the event commands a game added.</summary>
public sealed class EventCommandHandlers
{
    internal delegate void Handler(in SystemContext context, EntityHandle actor, EventCommand command);

    private readonly Dictionary<Type, Handler> _handlers = [];
    private readonly List<Type> _writes = [];

    internal IReadOnlyList<Type> Writes => _writes;

    internal void Add(Type type, Handler handler, Type[] writes)
    {
        _handlers.Add(type, handler);
        _writes.AddRange(writes);
    }

    internal bool Contains(Type type) => _handlers.ContainsKey(type);

    internal bool TryRun(in SystemContext context, EntityHandle actor, EventCommand command)
    {
        if (!_handlers.TryGetValue(command.GetType(), out var handler))
        {
            return false;
        }

        handler(in context, actor, command);
        return true;
    }
}

/// <summary>Adds the server handlers of a game's event commands.</summary>
public static class EventCommandModules
{
    extension(ServerBuilder server)
    {
        /// <summary>Adds the handler of an event command.</summary>
        /// <typeparam name="TCommand">The command record type.</typeparam>
        /// <param name="handler">What runs it.</param>
        /// <param name="writes">The components the handler writes.</param>
        public ServerBuilder AddEventCommandHandler<TCommand>(
            IEventCommandHandler<TCommand> handler,
            params Type[] writes
        )
            where TCommand : EventCommand
        {
            ArgumentNullException.ThrowIfNull(handler);
            server
                .Registry<EventCommandRegistrations>()
                .Add(
                    server.Game.CurrentModule?.Name ?? "(program)",
                    typeof(TCommand),
                    (in context, actor, command) => handler.Run(in context, actor, (TCommand)command),
                    writes
                );
            return server;
        }
    }

    extension(ServerModel server)
    {
        /// <summary>The handlers of the game's own event commands, for its event systems.</summary>
        public EventCommandHandlers EventCommandHandlers => server.Registry<EventCommandRegistrations>().Handlers;
    }
}

internal sealed class EventCommandRegistrations : IServerRegistry
{
    private readonly List<(string Module, Type Type, EventCommandHandlers.Handler Run, Type[] Writes)> _added = [];

    public EventCommandHandlers Handlers { get; } = new();

    public void Add(string module, Type type, EventCommandHandlers.Handler run, Type[] writes) =>
        _added.Add((module, type, run, writes));

    public bool Handles(Type type) => Handlers.Contains(type);

    public void Complete(GameModel game)
    {
        foreach (var (module, type, run, writes) in _added)
        {
            foreach (var component in writes)
            {
                if (!game.Components.Contains(component))
                {
                    throw new ModuleException(
                        $"{module}: the event command handler for {type.Name} uses {component.Name}, which no module registers with AddComponent."
                    );
                }
            }

            if (Handlers.Contains(type))
            {
                throw new ModuleException($"{module}: the event command {type.Name} already has a handler.");
            }

            Handlers.Add(type, run, writes);
        }
    }
}
