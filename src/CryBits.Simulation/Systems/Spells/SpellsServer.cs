using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Domain.Trade;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Systems.Common;
using CryBits.Simulation.Variables;

namespace CryBits.Simulation.Systems.Spells;

/// <summary>The server part of spells, registered like any game module.</summary>
public sealed class SpellsServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server.AddSystem(
            services => new SpellSystem(
                Find<PartyRegistry>(services),
                Find<VariableStore>(services),
                Find<TradeRegistry>(services),
                Find<IGameDay>(services)),
            name: SystemNames.Spells);
    }

    private static T? Find<T>(IServiceProvider services)
        where T : class => services.GetService(typeof(T)) as T;
}
