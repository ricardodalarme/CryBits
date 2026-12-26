using CryBits.Simulation.Systems.Common;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.History;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Core.Ids;
using CryBits.Simulation.Domain.History;
using CryBits.Simulation.Systems.Inventory;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Variables;

namespace CryBits.Simulation.Systems.Quests;

/// <summary>Accepting and handing in quests, shared by conversations and events. Both change all or nothing.</summary>
internal static class QuestHandIn
{
    internal static void Commit(
        in SystemContext context,
        EntityHandle actor,
        InventoryState? nextInventory,
        QuestLog? nextLog,
        long experience,
        IItemHistoryJournal? history)
    {
        var world = context.World;
        if (nextInventory is { } inventory)
        {
            var previous = world.Read<InventoryState>(actor);
            if (!inventory.Equals(previous))
            {
                using var write = world.Write<InventoryState>(actor);
                write.Value = inventory;
                ItemHistoryFacts.RecordInventoryDelta(
                    in context, history, actor, previous, inventory, ItemHistoryReason.Quest);
            }
        }

        if (nextLog is { } log)
        {
            using var write = world.Write<QuestLog>(actor);
            write.Value = log;
        }

        if (experience > 0)
        {
            context.Events?.Emit(new ExperienceAwardedEvent(actor, experience, context.Tick.Tick));
        }
    }

    internal static bool TryPrepareStart(
        in SystemContext context,
        EntityHandle actor,
        ContentId<QuestDefinition> quest,
        VariableStore? variables,
        IPartyQuery? parties,
        out QuestLog nextLog,
        out CommandRejectionReason reason,
        IGameDay? day = null)
    {
        var world = context.World;
        nextLog = default;
        reason = CommandRejectionReason.InvalidState;

        if (QuestRules.State(world, context.Content, actor, quest, variables, parties, context.Tick, day) != QuestState.Available
            || !world.Has<QuestLog>(actor))
        {
            return false;
        }

        var log = world.Read<QuestLog>(actor);
        var slot = log.IndexOf(default);
        if (slot < 0)
        {
            return false;
        }

        nextLog = log.With(slot, new QuestEntry(quest, 0, 0, 0, 0, Done: false));
        return true;
    }

    internal static bool TryPrepareFinish(
        in SystemContext context,
        EntityHandle actor,
        ContentId<QuestDefinition> id,
        IInventoryReservationQuery? reservations,
        VariableStore? variables,
        IPartyQuery? parties,
        out InventoryState nextInventory,
        out QuestLog nextLog,
        out long experience,
        out CommandRejectionReason reason,
        IGameDay? day = null)
    {
        var world = context.World;
        nextInventory = default;
        nextLog = default;
        experience = 0;
        reason = CommandRejectionReason.InvalidState;

        if (QuestRules.State(world, context.Content, actor, id, variables, parties, context.Tick, day) != QuestState.Ready
            || !context.Content.Definitions.Get<QuestDefinition>().TryGet(id, out var quest)
            || !world.Has<InventoryState>(actor)
            || !world.Has<QuestLog>(actor))
        {
            return false;
        }

        var log = world.Read<QuestLog>(actor);
        var slot = log.IndexOf(id);
        if (slot < 0)
        {
            return false;
        }

        var owner = world.Entities.Key(actor);
        var inventory = world.Read<InventoryState>(actor);
        var next = inventory;
        foreach (var objective in quest.Objectives)
        {
            if (objective.Item is { } item)
            {
                if (InventoryOperations.TryRemove(
                        context.Content, next, item, objective.Count, reservations, owner, out var removed)
                    != InventoryFailure.None)
                {
                    reason = CommandRejectionReason.ReservationConflict;
                    return false;
                }

                next = removed;
            }
        }

        foreach (var reward in quest.Rewards)
        {
            if (InventoryOperations.TryAdd(
                    context.Content, next, reward.Item, reward.Amount, reservations, owner, out var added)
                != InventoryFailure.None)
            {
                reason = CommandRejectionReason.InventoryFull;
                return false;
            }

            next = added;
        }

        nextInventory = next;
        nextLog = log.With(slot, log[slot] with { Done = true });
        experience = quest.Experience;
        return true;
    }
}
