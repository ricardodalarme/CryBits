using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Simulation.Scheduling;

namespace CryBits.Simulation.Systems.Ai;

/// <summary>Makes an NPC angry at whoever hurt it, so it can answer from farther than it can see.</summary>
[System(
    Phase = SystemPhase.PostSimulation,
    Reads = [typeof(NpcState), typeof(Position), typeof(NpcMind)],
    Writes = [typeof(NpcMind)],
    After = [typeof(Spawning.NpcRespawnSystem)],
    Cadence = 1)]
public sealed class ThreatSystem : ISystem
{
    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        if (context.Events is not { } events)
        {
            return;
        }

        var world = context.World;
        foreach (var hit in events.Read<DamageDealtEvent>())
        {
            if (hit.Outcome == HitOutcome.Heal
                || hit.Attacker == hit.Victim
                || hit.Attacker.IsNone
                || !world.Entities.IsAlive(hit.Attacker)
                || !world.Entities.IsAlive(hit.Victim)
                || !world.Has<NpcMind>(hit.Victim))
            {
                continue;
            }

            var mind = world.Read<NpcMind>(hit.Victim);
            if (mind.Returning)
            {
                continue;
            }

            using var write = world.Write<NpcMind>(hit.Victim);
            write.Value = mind.Angered(hit.Attacker, (int)Math.Min((long)hit.Amount + hit.ShieldAbsorbed, int.MaxValue));
        }
    }
}
