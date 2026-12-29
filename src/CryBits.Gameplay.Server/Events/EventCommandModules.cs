using CryBits.Content.Definitions.Events;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Events;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Events;

/// <summary>Runs one kind of event command a game added with <c>AddEventCommand</c>.</summary>
/// <typeparam name="TCommand">The command record type.</typeparam>
public interface IEventCommandHandler<in TCommand>
    where TCommand : EventCommand
{
    /// <summary>Runs the command for the player the event plays for.</summary>
    /// <param name="context">The tick and the running event the command belongs to.</param>
    /// <param name="command">The command as the content wrote it.</param>
    /// <returns>Whether the event goes on, waits here or ends, and the state a waiting command keeps.</returns>
    EventCommandResult Run(in EventCommandContext context, TCommand command);

    /// <summary>Answers a question or line this command is showing, when it takes an answer.</summary>
    /// <param name="context">The tick and the running event the command belongs to.</param>
    /// <param name="command">The command as the content wrote it.</param>
    /// <param name="answer">The player's answer.</param>
    /// <param name="nextStep">Where the event goes on when the answer is taken.</param>
    /// <returns><see langword="true"/> when the answer was taken.</returns>
    bool TryAnswer(in EventCommandContext context, TCommand command, AnswerEvent answer, out int nextStep) =>
        NoAnswer(out nextStep);

    private static bool NoAnswer(out int nextStep)
    {
        nextStep = 0;
        return false;
    }
}

/// <summary>A registered event command handler, whatever its command type.</summary>
internal abstract class EventCommandEntry
{
    internal abstract Type CommandType { get; }

    internal abstract EventCommandResult Run(in EventCommandContext context, EventCommand command);

    internal virtual bool TryAnswer(
        in EventCommandContext context,
        EventCommand command,
        AnswerEvent answer,
        out int nextStep
    )
    {
        nextStep = 0;
        return false;
    }
}

internal sealed class TypedEventCommandEntry<TCommand>(IEventCommandHandler<TCommand> handler) : EventCommandEntry
    where TCommand : EventCommand
{
    internal override Type CommandType => typeof(TCommand);

    internal override EventCommandResult Run(in EventCommandContext context, EventCommand command) =>
        handler.Run(in context, (TCommand)command);

    internal override bool TryAnswer(
        in EventCommandContext context,
        EventCommand command,
        AnswerEvent answer,
        out int nextStep
    ) => handler.TryAnswer(in context, (TCommand)command, answer, out nextStep);
}

/// <summary>The handlers of the built-in event commands and the event commands a game added.</summary>
public sealed class EventCommandHandlers
{
    private readonly Dictionary<Type, EventCommandEntry> _handlers = [];
    private readonly List<Type> _writes = [];

    /// <summary>The handlers the engine ships and a game without modules runs.</summary>
    public static EventCommandHandlers BuiltIn => BuiltInEventCommands.Handlers;

    internal IReadOnlyList<Type> Writes => _writes;

    internal void Add(EventCommandEntry entry, Type[] writes)
    {
        _handlers.Add(entry.CommandType, entry);
        _writes.AddRange(writes);
    }

    internal bool Contains(Type type) => _handlers.ContainsKey(type);

    internal bool TryRun(in EventCommandContext context, EventCommand command, out EventCommandResult result)
    {
        if (!_handlers.TryGetValue(command.GetType(), out var entry))
        {
            result = default;
            return false;
        }

        result = entry.Run(in context, command);
        return true;
    }

    internal bool TryAnswer(in EventCommandContext context, EventCommand command, AnswerEvent answer, out int nextStep)
    {
        if (!_handlers.TryGetValue(command.GetType(), out var entry))
        {
            nextStep = 0;
            return false;
        }

        return entry.TryAnswer(in context, command, answer, out nextStep);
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
                    new TypedEventCommandEntry<TCommand>(handler),
                    writes
                );
            return server;
        }
    }

    extension(ServerModel server)
    {
        /// <summary>The handlers of the engine's event commands and the game's own.</summary>
        public EventCommandHandlers EventCommandHandlers => server.Registry<EventCommandRegistrations>().Handlers;
    }
}

internal sealed class EventCommandRegistrations : IServerRegistry
{
    private readonly List<(string Module, EventCommandEntry Entry, Type[] Writes)> _added = [];

    public EventCommandHandlers Handlers { get; } = new();

    public void Add(string module, EventCommandEntry entry, Type[] writes) => _added.Add((module, entry, writes));

    public bool Handles(Type type) => Handlers.Contains(type);

    public void Complete(GameModel game)
    {
        foreach (var (module, entry, writes) in _added)
        {
            var type = entry.CommandType;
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

            Handlers.Add(entry, writes);
        }
    }
}
