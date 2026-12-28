using CryBits.Gameplay.Shared.Combat;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Combat;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class CombatServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .SendEvent<DamageDealtEvent, DamageDealtEvent>(ShowDamage)
            .SendEvent<SwungEvent>(static (in SwungEvent f, IEventViewer viewer) => viewer.Sees(f.Attacker));
    }

    private static bool ShowDamage(in DamageDealtEvent fact, IEventViewer viewer, out DamageDealtEvent shown)
    {
        shown = fact with
        {
            Credit = fact.Credit is { } credit && !viewer.Sees(credit) ? null : fact.Credit,
        };
        return viewer.Sees(fact.Attacker) && viewer.Sees(fact.Victim);
    }
}
