using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Components;
using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;
using ProgressionComponent = CryBits.Contracts.Components.Progression;

namespace CryBits.Simulation.Systems.Quests;

/// <summary>The rules of quests, shared by the systems that accept, count and hand in.</summary>
public static class QuestRules
{
    /// <summary>Where an entity stands with a quest.</summary>
    public static QuestState State(World world, ContentSnapshot content, EntityHandle actor, ContentId<QuestDefinition> id)
    {
        if (!world.Has<QuestLog>(actor) || !content.Definitions.Get<QuestDefinition>().TryGet(id, out var quest))
        {
            return QuestState.Locked;
        }

        var log = world.Read<QuestLog>(actor);
        var slot = log.IndexOf(id);
        if (slot >= 0)
        {
            var entry = log[slot];
            return entry.Done ? QuestState.Done
                : IsMet(world, actor, quest, entry) ? QuestState.Ready
                : QuestState.Active;
        }

        var required = quest.Requires is not { } before
            || (log.IndexOf(before) is >= 0 and var index && log[index].Done);
        return required && Level(world, actor) >= quest.MinLevel ? QuestState.Available : QuestState.Locked;
    }

    /// <summary>Whether a condition of a dialogue holds for an entity.</summary>
    public static bool Holds(World world, ContentSnapshot content, EntityHandle actor, in DialogueCondition condition) =>
        Level(world, actor) >= condition.MinLevel
        && (condition.Quest is not { } quest || State(world, content, actor, quest) == condition.Is);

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
        world.Has<ProgressionComponent>(actor) ? world.Read<ProgressionComponent>(actor).Level : 0;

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
