using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Services;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Ai;

/// <summary>The server part of NPC AI: aggro, brain and threat systems.</summary>
public sealed class AiServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .AddSystem<AggroSystem>()
            .AddSystem(services => new NpcBrainSystem(
                ZoneServiceLookup.Require<PartyRegistry>(services),
                server.Registry<PlaceRegistrations>().Resolve(services)
            ))
            .AddSystem<ThreatSystem>();
    }
}
