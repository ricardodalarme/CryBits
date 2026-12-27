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
            .SendEvent<DamageDealtEvent>(static (in DamageDealtEvent f, IEventViewer viewer) => viewer.Sees(f.Attacker) && viewer.Sees(f.Victim))
            .SendEvent<SwungEvent>(static (in SwungEvent f, IEventViewer viewer) => viewer.Sees(f.Attacker));
    }
}
