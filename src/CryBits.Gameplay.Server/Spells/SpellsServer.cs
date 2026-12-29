using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Server.Variables;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Spells;

/// <summary>The server part of spells, registered like any game module.</summary>
public sealed class SpellsServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server.AddSystem(services => new SpellSystem(
            Find<PartyRegistry>(services),
            Find<VariableStore>(services),
            Find<TradeRegistry>(services),
            Find<IGameDay>(services),
            Find<IItemHistoryJournal>(services),
            server.Registry<PlaceRegistrations>().Resolve(services)
        ));
    }

    private static T? Find<T>(IServiceProvider services)
        where T : class => services.GetService(typeof(T)) as T;
}
