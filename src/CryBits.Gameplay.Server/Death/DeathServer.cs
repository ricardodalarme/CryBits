using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Death;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Death;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class DeathServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .AddSystem(services => new DeathSystem(
                ZoneServiceLookup.Require<PartyRegistry>(services),
                ZoneServiceLookup.Optional<VariableStore>(services)
            ))
            .SendEvent<EntityDiedEvent, EntityDiedEvent>(ShowDeath);
    }

    private static bool ShowDeath(in EntityDiedEvent fact, IEventViewer viewer, out EntityDiedEvent shown)
    {
        shown = fact.Killer is { } killer && !viewer.Sees(killer) ? fact with { Killer = null } : fact;
        return viewer.Sees(fact.Entity);
    }
}
