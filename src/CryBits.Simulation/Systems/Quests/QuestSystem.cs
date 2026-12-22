using CryBits.Content.Definitions;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Core.Ids;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.GroundItems;
using CryBits.Simulation.Systems.Spawning;

namespace CryBits.Simulation.Systems.Quests;

/// <summary>Counts defeated NPCs towards the quests of the killer and of the killer's party on the same map.</summary>
[System(
    Phase = SystemPhase.GlobalDomain,
    Reads = [typeof(QuestLog), typeof(NpcState), typeof(Position)],
    Writes = [typeof(QuestLog)],
    After = [typeof(GroundItemSystem), typeof(NpcSpawnSystem)],
    Cadence = 1)]
public sealed class QuestSystem(PartyRegistry? parties = null) : ISystem
{
    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        if (context.Events is not { } events)
        {
            return;
        }

        var world = context.World;
        var deaths = events.Read<EntityDiedEvent>();
        Span<EntityKey> members = stackalloc EntityKey[64];
        for (var index = 0; index < deaths.Length; index++)
        {
            var death = deaths[index];
            if (death.Killer is not { } killer
                || !world.Entities.IsAlive(death.Entity)
                || !world.Has<NpcState>(death.Entity)
                || !world.Entities.IsAlive(killer)
                || !world.Has<QuestLog>(killer))
            {
                continue;
            }

            var victim = world.Read<NpcState>(death.Entity).Definition;
            Count(context, killer, victim);

            if (parties is null || !world.Has<Position>(killer))
            {
                continue;
            }

            var self = world.Entities.Key(killer);
            var map = world.Read<Position>(killer).Map;
            var count = parties.CopyPartyMembers(self, members);
            foreach (var handle in world.Query<QuestLog>())
            {
                if (handle != killer
                    && members[..count].Contains(world.Entities.Key(handle))
                    && world.Has<Position>(handle)
                    && world.Read<Position>(handle).Map == map)
                {
                    Count(context, handle, victim);
                }
            }
        }
    }

    private static void Count(in SystemContext context, EntityHandle player, ContentId<NpcDefinition> victim)
    {
        var world = context.World;
        var log = world.Read<QuestLog>(player);
        var next = log;
        for (var slot = 0; slot < QuestLog.Capacity; slot++)
        {
            var entry = next[slot];
            if (entry.Quest.IsEmpty
                || entry.Done
                || !context.Content.Definitions.Get<QuestDefinition>().TryGet(entry.Quest, out var quest))
            {
                continue;
            }

            for (var index = 0; index < quest.Objectives.Length; index++)
            {
                var objective = quest.Objectives[index];
                if (objective.Kill == victim && entry.Kills(index) < objective.Count)
                {
                    entry = entry.WithKills(index, entry.Kills(index) + 1);
                }
            }

            next = next.With(slot, entry);
        }

        if (next != log)
        {
            using var write = world.Write<QuestLog>(player);
            write.Value = next;
        }
    }
}
