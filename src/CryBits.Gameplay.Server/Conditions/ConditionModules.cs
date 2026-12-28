using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Conditions;

/// <summary>Adds the server handlers of a game's conditions.</summary>
public static class ConditionModules
{
    extension(ServerBuilder server)
    {
        /// <summary>Adds the handler of a condition a game added with <c>AddCondition</c>.</summary>
        /// <typeparam name="TCondition">The condition record type.</typeparam>
        /// <param name="handler">What decides it.</param>
        public ServerBuilder AddConditionHandler<TCondition>(IConditionHandler<TCondition> handler)
            where TCondition : Condition
        {
            ArgumentNullException.ThrowIfNull(handler);
            server
                .Registry<ConditionRegistrations>()
                .Add(server.Game.CurrentModule?.Name ?? "(program)", typeof(TCondition), handlers =>
                    handlers.Register(handler)
                );
            return server;
        }
    }

    extension(ServerModel server)
    {
        /// <summary>The built-in condition handlers and the game's own.</summary>
        public ConditionHandlerRegistry ConditionHandlers => server.Registry<ConditionRegistrations>().Handlers;
    }
}

internal sealed class ConditionRegistrations : IServerRegistry
{
    private readonly List<(
        string Module,
        Type Type,
        Func<ConditionHandlerRegistry, ConditionHandlerRegistry> Register
    )> _added = [];
    public ConditionHandlerRegistry Handlers { get; private set; } = ConditionHandlerRegistry.BuiltIn;

    public void Add(string module, Type type, Func<ConditionHandlerRegistry, ConditionHandlerRegistry> register) =>
        _added.Add((module, type, register));

    public bool Handles(Type type) => Handlers.TryGet(type, out _);

    public void Attach(World world) => world.Share(Handlers);

    public void Complete(GameModel game)
    {
        foreach (var (module, type, register) in _added)
        {
            if (Handles(type))
            {
                throw new ModuleException($"{module}: the condition {type.Name} already has a handler.");
            }

            Handlers = register(Handlers);
        }
    }
}
