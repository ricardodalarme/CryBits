using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Services;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Statuses;

/// <summary>The server part of status effects: registers <see cref="StatusSystem"/>.</summary>
public sealed class StatusesServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server.AddSystem(services => new StatusSystem(
            ZoneServiceLookup.Require<PartyRegistry>(services),
            server.Registry<PlaceRegistrations>().Resolve(services)
        ));
    }
}
