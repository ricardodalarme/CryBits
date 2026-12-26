using CryBits.Contracts.Death;
using CryBits.Contracts.Modules;
using CryBits.Simulation.Modules;

namespace CryBits.Simulation.Death;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class DeathServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .SendEvent<EntityDiedEvent, EntityDiedEvent>(ShowDeath);
    }

    private static bool ShowDeath(in EntityDiedEvent fact, IEventViewer viewer, out EntityDiedEvent shown)
    {
        shown = fact.Killer is { } killer && !viewer.Sees(killer) ? fact with { Killer = null } : fact;
        return viewer.Sees(fact.Entity);
    }
}
