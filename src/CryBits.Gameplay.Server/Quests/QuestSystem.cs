using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Quests;

/// <summary>Counts defeated NPCs towards the quests of the killer and of the killer's party on the same map.</summary>
[System(
    Name = "rpg.quests",
    Phase = SystemPhase.GlobalDomain,
    Reads = [
        typeof(QuestLog),
        typeof(NpcState),
        typeof(Spawn),
        typeof(Position),
        typeof(VitalPools),
        typeof(SummonState),
    ],
    Writes = [typeof(QuestLog)],
    RunsAfter = ["rpg.ground_items", "rpg.npc_spawn"],
    Cadence = 1
)]
public sealed class QuestSystem : ISystem
{
    private readonly PartyRegistry? _parties;

    private readonly VariableStore? _variables;
    private readonly IGameDay? _day;
    private readonly QuestHistoryStore? _history;

    /// <summary>Creates the system.</summary>
    /// <param name="parties">The parties, whose members share kills.</param>
    /// <param name="variables">The variables that variable goals read.</param>
    /// <param name="day">What day it is, which brings daily quests back.</param>
    /// <param name="history">Where completed and repeatable quest history is kept.</param>
    public QuestSystem(
        PartyRegistry? parties = null,
        VariableStore? variables = null,
        IGameDay? day = null,
        QuestHistoryStore? history = null
    )
    {
        _day = day;
        _parties = parties;
        _variables = variables;
        _history = history;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        Track(context);
        Reopen(context);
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
            if (
                death.Killer is not { } killer
                || !world.Entities.IsAlive(death.Entity)
                || !world.Has<NpcState>(death.Entity)
                || (world.Components.TryGet<SummonState>(out _) && world.Has<SummonState>(death.Entity))
                || !world.Entities.IsAlive(killer)
                || !world.Has<QuestLog>(killer)
                || !world.Has<VitalPools>(killer)
                || world.Read<VitalPools>(killer).IsDead
            )
            {
                continue;
            }

            var victim = world.Read<NpcState>(death.Entity).Definition;
            // A rare version also counts for the kind it appeared in place of.
            var kind = world.Has<Spawn>(death.Entity) ? world.Read<Spawn>(death.Entity).Definition : victim;
            Count(context, killer, victim, kind);

            if (_parties is null || !world.Has<Position>(killer))
            {
                continue;
            }

            var self = world.Entities.Key(killer);
            var map = world.Read<Position>(killer).Map;
            var count = _parties.CopyPartyMembers(self, members);
            foreach (var handle in world.Query<QuestLog, VitalPools>())
            {
                if (
                    handle != killer
                    && !world.Read<VitalPools>(handle).IsDead
                    && members[..count].Contains(world.Entities.Key(handle))
                    && world.Has<Position>(handle)
                    && world.Read<Position>(handle).Map == map
                )
                {
                    Count(context, handle, victim, kind);
                }
            }
        }
    }

    // Places and variables have no event to count, so their counters follow the world.
    private void Track(in SystemContext context)
    {
        var world = context.World;
        var definitions = context.Content.Definitions.Get<QuestDefinition>();
        foreach (var player in world.Query<QuestLog, Position>())
        {
            var log = world.Read<QuestLog>(player);
            var next = log;
            for (var slot = 0; slot < QuestLog.Capacity; slot++)
            {
                var entry = next[slot];
                if (entry.Quest.IsEmpty || entry.Done || !definitions.TryGet(entry.Quest, out var quest))
                {
                    continue;
                }

                for (var index = 0; index < quest.Objectives.Length; index++)
                {
                    var objective = quest.Objectives[index];
                    if (objective.Reach is { } place && world.Read<Position>(player).Map == place)
                    {
                        entry = entry.WithKills(index, objective.Count);
                    }
                    else if (objective.Variable is { } key && _variables is not null)
                    {
                        var value = _variables.GetCharacterNumber(world.Entities.Key(player), key);
                        entry = entry.WithKills(index, (int)Math.Clamp(value, 0, objective.Count));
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

    // A finished quest that repeats leaves the log when it is due, so it is offered and taken as if new.
    private void Reopen(in SystemContext context)
    {
        if (_history is null)
        {
            return;
        }

        var world = context.World;
        var definitions = context.Content.Definitions.Get<QuestDefinition>();
        foreach (var player in world.Query<QuestLog>())
        {
            var log = world.Read<QuestLog>(player);
            var next = log;
            var owner = world.Entities.Key(player).Value;
            for (var slot = 0; slot < QuestLog.Capacity; slot++)
            {
                var entry = next[slot];
                if (
                    entry.Quest.IsEmpty
                    || !entry.Done
                    || !definitions.TryGet(entry.Quest, out var quest)
                    || quest.Repeat == QuestRepeat.Never
                )
                {
                    continue;
                }

                // The first sight only notes the day, so the player sees the quest finished before it goes.
                var finished = QuestRules.FinishedKey(entry.Quest);
                var day = _history.GetNumber(owner, finished);
                if (day == 0)
                {
                    _history.SetNumber(owner, finished, _day?.Today ?? 1);
                }
                else if (quest.Repeat == QuestRepeat.Always || (_day is not null && _day.Today > day))
                {
                    // Quests that require this one still find that it was finished.
                    _history.SetNumber(owner, QuestRules.EverKey(entry.Quest), 1);
                    _history.Remove(owner, finished);
                    next = next.With(slot, default);
                }
            }

            if (next != log)
            {
                using var write = world.Write<QuestLog>(player);
                write.Value = next;
            }
        }
    }

    private static void Count(
        in SystemContext context,
        EntityHandle player,
        ContentId<NpcDefinition> victim,
        ContentId<NpcDefinition> kind
    )
    {
        var world = context.World;
        var log = world.Read<QuestLog>(player);
        var next = log;
        for (var slot = 0; slot < QuestLog.Capacity; slot++)
        {
            var entry = next[slot];
            if (
                entry.Quest.IsEmpty
                || entry.Done
                || !context.Content.Definitions.Get<QuestDefinition>().TryGet(entry.Quest, out var quest)
            )
            {
                continue;
            }

            for (var index = 0; index < quest.Objectives.Length; index++)
            {
                var objective = quest.Objectives[index];
                if ((objective.Kill == victim || objective.Kill == kind) && entry.Kills(index) < objective.Count)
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
