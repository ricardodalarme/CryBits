using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Effects;

/// <summary>Adds effect handlers to the module API.</summary>
public static class EffectModules
{
    extension(ServerBuilder server)
    {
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
            Type[]? writes = null
        )
            where TEffect : Effect
        {
            ArgumentNullException.ThrowIfNull(handler);
            server
                .Registry<EffectRegistrations>()
                .Add(
                    new EffectHandlerRegistration(
                        typeof(TEffect),
                        server.Game.CurrentModule?.Name ?? "(program)",
                        reads is null ? null : [.. reads],
                        writes is null ? null : [.. writes],
                        registry => registry.Register(handler, reads, writes)
                    )
                );
            return server;
        }
    }

    extension(ServerModel server)
    {
        /// <summary>The effect handlers registered by the engine and the game's modules.</summary>
        public EffectHandlerRegistry EffectHandlers => server.Registry<EffectRegistrations>().Handlers;
    }
}

internal sealed class EffectRegistrations : IServerRegistry
{
    private readonly List<EffectHandlerRegistration> _added = [];

    public EffectHandlerRegistry Handlers { get; private set; } = EffectHandlerRegistry.BuiltIn;

    public void Add(EffectHandlerRegistration registration) => _added.Add(registration);

    public bool Handles(Type effectType) => Handlers.Contains(effectType);

    public void Complete(GameModel game)
    {
        var handlers = EffectHandlerRegistry.BuiltIn;
        foreach (var registration in _added)
        {
            foreach (var component in (registration.Reads ?? []).Concat(registration.Writes ?? []))
            {
                if (!game.Components.Contains(component))
                {
                    throw new ModuleException(
                        $"{registration.Module}: the effect handler for {registration.EffectType.Name} uses {component.Name}, which no module registers with AddComponent."
                    );
                }
            }

            if (handlers.Contains(registration.EffectType))
            {
                throw new ModuleException(
                    $"{registration.Module}: the effect type {registration.EffectType.Name} already has a handler."
                );
            }

            handlers = registration.Register(handlers);
        }

        Handlers = handlers;
    }
}

internal sealed record EffectHandlerRegistration(
    Type EffectType,
    string Module,
    Type[]? Reads,
    Type[]? Writes,
    Func<EffectHandlerRegistry, EffectHandlerRegistry> Register
);
