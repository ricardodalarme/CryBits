using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Conditions;

/// <summary>The rules of quests, shared by the systems that accept, count and hand in.</summary>
public static class QuestRules
{
    /// <summary>Where an entity stands with a quest.</summary>
    public static QuestState State(
        World world,
        ContentSnapshot content,
        EntityHandle actor,
        ContentId<QuestDefinition> id,
        VariableStore? variables = null,
        IPartyQuery? parties = null,
        TickContext? tick = null,
        IGameDay? day = null,
        QuestHistoryStore? questHistory = null
    )
    {
        if (!content.Definitions.Get<QuestDefinition>().TryGet(id, out var quest))
        {
            return QuestState.Locked;
        }

        var log = world.Has<QuestLog>(actor) ? world.Read<QuestLog>(actor) : default;
        var slot = log.IndexOf(id);
        if (slot >= 0)
        {
            var entry = log[slot];
            if (entry.Done)
            {
                return QuestState.Done;
            }

            if (!IsMet(world, actor, quest, entry))
            {
                return QuestState.Active;
            }

            if (!quest.CompleteConditions.IsDefaultOrEmpty)
            {
                var condCtx = new ConditionContext(
                    world,
                    content,
                    actor,
                    variables: variables,
                    parties: parties,
                    tick: tick,
                    day: day,
                    questHistory: questHistory
                );
                if (!ConditionEvaluator.EvaluateAll(in condCtx, quest.CompleteConditions).Passed)
                {
                    return QuestState.Active;
                }
            }

            return QuestState.Ready;
        }

        var required =
            quest.Requires is not { } before
            || (log.IndexOf(before) is >= 0 and var index && log[index].Done)
            || questHistory?.GetNumber(world.Entities.Key(actor).Value, EverKey(before)) > 0;
        if (!required || Level(world, actor) < quest.MinLevel)
        {
            return QuestState.Locked;
        }

        if (!quest.StartConditions.IsDefaultOrEmpty)
        {
            var condCtx = new ConditionContext(
                world,
                content,
                actor,
                variables: variables,
                parties: parties,
                tick: tick,
                day: day,
                questHistory: questHistory
            );
            if (!ConditionEvaluator.EvaluateAll(in condCtx, quest.StartConditions).Passed)
            {
                return QuestState.Locked;
            }
        }

        return QuestState.Available;
    }

    /// <summary>Whether a condition of a dialogue holds for an entity.</summary>
    /// <summary>Counts a talk with an NPC for every quest the player has that asks for it.</summary>
    /// <param name="world">The world.</param>
    /// <param name="content">The pinned content.</param>
    /// <param name="actor">The player who talked.</param>
    /// <param name="speaker">The NPC talked to.</param>
    public static void CountTalk(
        World world,
        ContentSnapshot content,
        EntityHandle actor,
        ContentId<NpcDefinition> speaker
    )
    {
        if (!world.Has<QuestLog>(actor))
        {
            return;
        }

        var log = world.Read<QuestLog>(actor);
        var next = log;
        for (var slot = 0; slot < QuestLog.Capacity; slot++)
        {
            var entry = next[slot];
            if (
                entry.Quest.IsEmpty
                || entry.Done
                || !content.Definitions.Get<QuestDefinition>().TryGet(entry.Quest, out var quest)
            )
            {
                continue;
            }

            for (var index = 0; index < quest.Objectives.Length; index++)
            {
                var objective = quest.Objectives[index];
                if (objective.Talk == speaker && entry.Kills(index) < objective.Count)
                {
                    entry = entry.WithKills(index, entry.Kills(index) + 1);
                }
            }

            next = next.With(slot, entry);
        }

        if (next != log)
        {
            using var write = world.Write<QuestLog>(actor);
            write.Value = next;
        }
    }

    // The day a repeatable quest was handed in, and whether it ever was.
    internal static string FinishedKey(ContentId<QuestDefinition> quest) =>
        FormattableString.Invariant($"{quest.Value:N}.day");

    internal static string EverKey(ContentId<QuestDefinition> quest) =>
        FormattableString.Invariant($"{quest.Value:N}.done");

    public static bool Holds(
        World world,
        ContentSnapshot content,
        EntityHandle actor,
        in DialogueCondition condition,
        VariableStore? variables = null,
        IPartyQuery? parties = null,
        TickContext? tick = null,
        IGameDay? day = null,
        QuestHistoryStore? questHistory = null
    ) =>
        Level(world, actor) >= condition.MinLevel
        && (
            condition.Quest is not { } quest
            || State(world, content, actor, quest, variables, parties, tick, day, questHistory) == condition.Is
        );

    /// <summary>How many of an item an entity carries.</summary>
    public static int Carried(World world, EntityHandle actor, ContentId<ItemDefinition> item)
    {
        if (!world.Has<InventoryState>(actor))
        {
            return 0;
        }

        long total = 0;
        foreach (var stack in world.Read<InventoryState>(actor).Slots)
        {
            if (!stack.IsEmpty && stack.Item == item)
            {
                total += stack.Amount;
            }
        }

        return (int)Math.Min(total, int.MaxValue);
    }

    // Handing in takes every item objective, so two objectives for one item need their sum.
    private static long Needed(QuestDefinition quest, ContentId<ItemDefinition> item)
    {
        long total = 0;
        foreach (var objective in quest.Objectives)
        {
            if (objective.Item == item)
            {
                total += objective.Count;
            }
        }

        return total;
    }

    private static int Level(World world, EntityHandle actor) =>
        world.Has<ProgressionState>(actor) ? world.Read<ProgressionState>(actor).Level : 0;

    private static bool IsMet(World world, EntityHandle actor, QuestDefinition quest, in QuestEntry entry)
    {
        for (var index = 0; index < quest.Objectives.Length; index++)
        {
            var objective = quest.Objectives[index];
            var have = objective.Item is { } item ? Carried(world, actor, item) : entry.Kills(index);
            var need = objective.Item is { } asked ? Needed(quest, asked) : objective.Count;
            if (have < need)
            {
                return false;
            }
        }

        return true;
    }
}
