using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Bank;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class BankServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .AddPlace(services => new BankPlaceHandler(ZoneServiceLookup.Optional<IBankVaults>(services)))
            .AddSystem(services => new BankSystem(
                ZoneServiceLookup.Require<IBankVaults>(services),
                ZoneServiceLookup.Require<TradeRegistry>(services)
            ))
            .SendEvent(
                static (in BankShownEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity)
            )
            .SendEvent(
                static (in BankClosedEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity)
            );
    }
}
