using CryBits.Contracts.Combat;
using CryBits.Contracts.Modules;
using CryBits.Simulation.Modules;

namespace CryBits.Simulation.Combat;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class CombatServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .ReceiveCommand<Attack, AttackCommand>(static c =>
                new AttackCommand(c.Actor, c.Sequence, c.Command.Target))
            .SendEvent<DamageDealtEvent>(static (in DamageDealtEvent f, IEventViewer viewer) => viewer.Sees(f.Attacker) && viewer.Sees(f.Victim));
    }
}
