using CryBits.Content.Definitions.Combat;
using CryBits.Contracts.Movement;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Ai;

/// <summary>Makes an NPC angry at whoever hurt it, so it can answer from farther than it can see.</summary>
[System(
    Name = "rpg.threat",
    Phase = SystemPhase.PostSimulation,
    Reads = [typeof(NpcState), typeof(Position), typeof(NpcMind), typeof(PlayerProfile), typeof(SummonState)],
    Writes = [typeof(NpcMind)],
    RunsAfter = ["rpg.npc_respawn"],
    Cadence = 1
)]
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
            if (
                hit.Outcome == HitOutcome.Heal
                || hit.Attacker == hit.Victim
                || hit.Attacker.IsNone
                || !world.Entities.IsAlive(hit.Attacker)
                || !world.Entities.IsAlive(hit.Victim)
                || !world.Has<NpcMind>(hit.Victim)
            )
            {
                continue;
            }

            var mind = world.Read<NpcMind>(hit.Victim);
            if (mind.Returning)
            {
                continue;
            }

            var amount = (int)Math.Min((long)hit.Amount + hit.ShieldAbsorbed, int.MaxValue);
            var credited = hit.Credit ?? FightRules.Credit(world, hit.Attacker);
            var next = mind.Angered(hit.Attacker, amount);
            if (
                amount > 0
                && world.Entities.IsAlive(credited)
                && world.Has<PlayerProfile>(credited)
                && world.Has<NpcState>(hit.Victim)
                && context.Content.Definitions.Npcs.TryGet(
                    world.Read<NpcState>(hit.Victim).Definition,
                    out var definition
                )
                && definition.Boss
            )
            {
                next = next.Remembering(world.Entities.Key(credited));
            }

            using var write = world.Write<NpcMind>(hit.Victim);
            write.Value = next;
        }
    }
}
