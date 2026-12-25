using CryBits.Contracts.Movement.Free;
using CryBits.Core.Determinism;
using CryBits.Core.History;
using CryBits.Content.Definitions;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Conditions;
using CryBits.Simulation.Domain.History;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Effects;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Chat;
using CryBits.Simulation.Systems.Common;
using CryBits.Simulation.Systems.Inventory;
using CryBits.Simulation.Systems.Progression;
using CryBits.Simulation.Systems.Quests;
using CryBits.Simulation.Systems.Shops;
using CryBits.Simulation.Systems.Statuses;
using CryBits.Simulation.Variables;
using ProgressionComponent = CryBits.Contracts.Components.Progression;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Systems.Dialogues;

/// <summary>
/// Talks: an <see cref="InteractCommand"/> makes an NPC speak and a <see cref="DialogueChooseCommand"/> answers it.
/// </summary>
/// <remarks>
/// An answer can accept a quest, hand one in or open the shop. A hand-in takes the items, gives the reward
/// and marks the quest in one tick, or changes nothing. An NPC with no conversation says its line, and one
/// with a shop and no conversation opens it at once.
/// </remarks>
[System(
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(DialogueSession),
        typeof(QuestLog),
        typeof(InventoryState),
        typeof(ProgressionComponent),
        typeof(VitalsComponent),
        typeof(PlayerProfile),
        typeof(EquipmentState),
        typeof(Position),
        typeof(NpcState),
        typeof(ZoneTransfer),
        typeof(ShopSession),
        typeof(ActiveStatuses),
    ],
    Writes = [
        typeof(DialogueSession),
        typeof(QuestLog),
        typeof(InventoryState),
        typeof(ShopSession),
    ],
    After = [typeof(ShopSystem)],
    Before = [typeof(ChatSystem)],
    Cadence = 1)]
public sealed class DialogueSystem : ISystem
{
    /// <summary>The distance, in world units, at which a conversation can start.</summary>
    public const int InteractionRange = ShopSystem.InteractionRange;

    /// <summary>The distance at which a conversation ends.</summary>
    public const int LeaveRange = ShopSystem.LeaveRange;

    private readonly IInventoryReservationQuery? _reservations;
    private readonly IItemHistoryJournal? _history;
    private readonly VariableStore? _variables;
    private readonly IPartyQuery? _parties;

    /// <summary>Initializes the system.</summary>
    /// <param name="reservations">The trade reservations, so a hand-in cannot take an offered item.</param>
    /// <param name="history">The item history port, or <see langword="null"/> when history is off.</param>
    /// <param name="variables">Optional variable store for dialogue conditions.</param>
    /// <param name="parties">Optional party query for dialogue conditions.</param>
    public DialogueSystem(
        IInventoryReservationQuery? reservations = null,
        IItemHistoryJournal? history = null,
        VariableStore? variables = null,
        IPartyQuery? parties = null)
    {
        _reservations = reservations;
        _history = history;
        _variables = variables;
        _parties = parties;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        CloseInvalid(context, world);

        if (context.Commands is not { } commands)
        {
            return;
        }

        var interactions = commands.Get<InteractCommand>();
        for (var index = 0; index < interactions.Length; index++)
        {
            Interact(context, interactions[index]);
        }

        var answers = commands.Get<DialogueChooseCommand>();
        for (var index = 0; index < answers.Length; index++)
        {
            Choose(context, answers[index]);
        }
    }

    private void Interact(in SystemContext context, in InteractCommand command)
    {
        var world = context.World;
        var actor = command.Actor;
        var npc = command.Target;
        if (!world.Entities.IsAlive(actor) || !world.Entities.IsAlive(npc))
        {
            Reject(context, actor, command.Sequence, CommandRejectionReason.UnknownTarget);
            return;
        }

        if (StatusRules.HasRestriction(context.Content, world, actor, StatusRestriction.CannotTalk))
        {
            Reject(context, actor, command.Sequence, CommandRejectionReason.StatusPrevented);
            return;
        }

        if (!world.Has<DialogueSession>(actor)
            || !world.Has<Position>(actor)
            || !world.Has<Position>(npc)
            || !world.Has<NpcState>(npc)
            || IsDead(world, actor)
            || IsDead(world, npc)
            || NpcSight.Apart(world, actor, npc)
            || !context.Content.Definitions.Npcs.TryGet(world.Read<NpcState>(npc).Definition, out var speaker))
        {
            Reject(context, actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var from = world.Read<Position>(actor);
        var to = world.Read<Position>(npc);
        if (!Within(from, to, InteractionRange) || !TalkFacing.Faces(from.World, from.Facing, to.World))
        {
            Reject(context, actor, command.Sequence, CommandRejectionReason.OutOfRangeTarget);
            return;
        }

        // Counted before the dialogue opens, so the talk that finishes a quest can also hand it in.
        QuestRules.CountTalk(context.World, context.Content, actor, speaker.Id);

        if (speaker.Conversation is { } conversation
            && context.Content.Definitions.Get<DialogueDefinition>().TryGet(conversation, out var dialogue))
        {
            for (var node = 0; node < dialogue.Nodes.Length; node++)
            {
                if (NodeHolds(context, actor, dialogue.Nodes[node]))
                {
                    Show(context, actor, npc, speaker.Id, dialogue, node);
                    return;
                }
            }

            Reject(context, actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var refusal = CommandRejectionReason.InvalidState;
        var opened = speaker.Shop is not null && OpenShop(context, actor, npc, out refusal);
        if (speaker.Dialogue is not null)
        {
            context.Events?.Emit(new DialogueShownEvent(actor, speaker.Id, default, 0, 0, context.Tick.Tick));
        }
        else if (!opened)
        {
            Reject(context, actor, command.Sequence, refusal);
        }
    }

    private void Choose(in SystemContext context, in DialogueChooseCommand command)
    {
        var world = context.World;
        var actor = command.Actor;
        if (!world.Entities.IsAlive(actor)
            || !world.Has<DialogueSession>(actor)
            || world.Read<DialogueSession>(actor) is not { IsOpen: true } session)
        {
            Reject(context, actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (command.Choice == DialogueChooseCommand.Leave)
        {
            Close(context, actor);
            return;
        }

        if (!context.Content.Definitions.Get<DialogueDefinition>().TryGet(session.Dialogue, out var dialogue))
        {
            Reject(context, actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (command.Node != session.Node
            || (uint)session.Node >= (uint)dialogue.Nodes.Length
            || (uint)command.Choice >= (uint)dialogue.Nodes[session.Node].Choices.Length
            || !ChoiceHolds(
                context,
                actor,
                dialogue.Nodes[session.Node].Choices[command.Choice],
                ChoiceSeed(session.Roll, command.Choice)))
        {
            Reject(context, actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var choice = dialogue.Nodes[session.Node].Choices[command.Choice];
        if (!TryPrepareChoice(
                context,
                actor,
                in choice,
                out var nextInventory,
                out var nextLog,
                out var hasInventory,
                out var hasLog,
                out var experience,
                out var reason))
        {
            Reject(context, actor, command.Sequence, reason);
            return;
        }

        if (hasInventory)
        {
            var previousInventory = world.Read<InventoryState>(actor);
            if (!nextInventory.Equals(previousInventory))
            {
                using var write = world.Write<InventoryState>(actor);
                write.Value = nextInventory;
                ItemHistoryFacts.RecordInventoryDelta(
                    in context, _history, actor, previousInventory, nextInventory, ItemHistoryReason.Quest);
            }
        }

        if (hasLog)
        {
            using var write = world.Write<QuestLog>(actor);
            write.Value = nextLog;
        }

        if (experience > 0)
        {
            context.Events?.Emit(new ExperienceAwardedEvent(actor, experience, context.Tick.Tick));
        }

        if (!choice.Effects.IsDefaultOrEmpty && context.Commands is { } commandBuffer)
        {
            var action = new EffectAction(
                command.Sequence,
                ConditionGate.Volatile(choice.Conditions),
                ChoiceSeed(session.Roll, command.Choice));
            for (var effectIndex = 0; effectIndex < choice.Effects.Length; effectIndex++)
            {
                commandBuffer.Add(new EffectRequest(actor, actor, choice.Effects[effectIndex], Action: action));
            }
        }

        var speaker = session.Speaker;
        if (choice.OpensShop)
        {
            if (!OpenShop(context, actor, speaker, out var closed) && closed == CommandRejectionReason.ShopClosed)
            {
                Reject(context, actor, command.Sequence, closed);
            }
        }

        for (var node = 0; node < dialogue.Nodes.Length; node++)
        {
            if (dialogue.Nodes[node].Key == choice.Next)
            {
                var speakerDefinition = world.Has<NpcState>(speaker)
                    ? world.Read<NpcState>(speaker).Definition
                    : default;
                Show(context, actor, speaker, speakerDefinition, dialogue, node);
                return;
            }
        }

        Close(context, actor);
    }

    private void Show(
        in SystemContext context,
        EntityHandle actor,
        EntityHandle npc,
        ContentId<NpcDefinition> speaker,
        DialogueDefinition dialogue,
        int node)
    {
        var world = context.World;
        var choices = dialogue.Nodes[node].Choices;
        var roll = (uint)ConditionRandom.Seed(context, actor, (uint)node);
        var offered = 0;
        for (var index = 0; index < choices.Length; index++)
        {
            if (ChoiceHolds(context, actor, choices[index], ChoiceSeed(roll, index)))
            {
                offered |= 1 << index;
            }
        }

        var session = new DialogueSession(npc, dialogue.Id, node, roll);
        if (world.Read<DialogueSession>(actor) != session)
        {
            using var write = world.Write<DialogueSession>(actor);
            write.Value = session;
        }

        context.Events?.Emit(new DialogueShownEvent(actor, speaker, dialogue.Id, node, offered, context.Tick.Tick));
    }

    private bool OpenShop(
        in SystemContext context,
        EntityHandle actor,
        EntityHandle npc,
        out CommandRejectionReason reason)
    {
        if (!ShopSystem.TryOpen(context.World, context.Content, actor, npc, out reason, WorldTime.Hour(context), _variables, _parties))
        {
            return false;
        }

        context.Events?.Emit(
            new ShopOpenedEvent(actor, context.World.Read<ShopSession>(actor).Shop, context.Tick.Tick));
        return true;
    }

    private bool TryPrepareChoice(
        in SystemContext context,
        EntityHandle actor,
        in DialogueChoice choice,
        out InventoryState nextInventory,
        out QuestLog nextLog,
        out bool hasInventory,
        out bool hasLog,
        out long experience,
        out CommandRejectionReason reason)
    {
        nextInventory = default;
        nextLog = default;
        hasInventory = false;
        hasLog = false;
        experience = 0;
        reason = CommandRejectionReason.InvalidState;

        if (choice.StartsQuest is not null && choice.FinishesQuest is not null)
        {
            return false;
        }

        if (choice.FinishesQuest is { } finished)
        {
            if (!TryPrepareFinish(context, actor, finished, out nextInventory, out nextLog, out experience, out reason))
            {
                return false;
            }

            hasInventory = true;
            hasLog = true;
            return true;
        }

        if (choice.StartsQuest is { } started)
        {
            if (!TryPrepareStart(context, actor, started, out nextLog, out reason))
            {
                return false;
            }

            hasLog = true;
            return true;
        }

        return true;
    }

    private bool TryPrepareStart(
        in SystemContext context,
        EntityHandle actor,
        ContentId<QuestDefinition> quest,
        out QuestLog nextLog,
        out CommandRejectionReason reason)
    {
        var world = context.World;
        nextLog = default;
        reason = CommandRejectionReason.InvalidState;

        if (QuestRules.State(world, context.Content, actor, quest, _variables, _parties) != QuestState.Available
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

    private bool TryPrepareFinish(
        in SystemContext context,
        EntityHandle actor,
        ContentId<QuestDefinition> id,
        out InventoryState nextInventory,
        out QuestLog nextLog,
        out long experience,
        out CommandRejectionReason reason)
    {
        var world = context.World;
        nextInventory = default;
        nextLog = default;
        experience = 0;
        reason = CommandRejectionReason.InvalidState;

        if (QuestRules.State(world, context.Content, actor, id, _variables, _parties) != QuestState.Ready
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
                        context.Content, next, item, objective.Count, _reservations, owner, out var removed)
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
                    context.Content, next, reward.Item, reward.Amount, _reservations, owner, out var added)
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

    private static void CloseInvalid(in SystemContext context, World world)
    {
        foreach (var actor in world.Query<DialogueSession>())
        {
            var session = world.Read<DialogueSession>(actor);
            if (!session.IsOpen)
            {
                continue;
            }

            var npc = session.Speaker;
            if (IsDead(world, actor)
                || (world.Has<ZoneTransfer>(actor) && world.Read<ZoneTransfer>(actor).HasTarget)
                || !world.Entities.IsAlive(npc)
                || IsDead(world, npc)
                || !world.Has<Position>(actor)
                || !world.Has<Position>(npc)
                || !Within(world.Read<Position>(actor), world.Read<Position>(npc), LeaveRange))
            {
                Close(context, actor);
            }
        }
    }

    private bool NodeHolds(in SystemContext context, EntityHandle actor, DialogueNode node)
    {
        if (!QuestRules.Holds(context.World, context.Content, actor, node.When, _variables, _parties))
        {
            return false;
        }

        if (node.Conditions.IsDefaultOrEmpty)
        {
            return true;
        }

        var condCtx = new ConditionContext(
            context.World,
            context.Content,
            actor,
            variables: _variables,
            parties: _parties,
            random: ConditionRandom.For(context, actor, 0));
        return ConditionEvaluator.EvaluateAll(in condCtx, node.Conditions).Passed;
    }

    private static ulong ChoiceSeed(uint roll, int choice) => ((ulong)roll << 32) | (uint)choice;

    private bool ChoiceHolds(in SystemContext context, EntityHandle actor, DialogueChoice choice, ulong seed)
    {
        if (!QuestRules.Holds(context.World, context.Content, actor, choice.When, _variables, _parties))
        {
            return false;
        }

        if (choice.Conditions.IsDefaultOrEmpty)
        {
            return true;
        }

        var condCtx = new ConditionContext(
            context.World,
            context.Content,
            actor,
            variables: _variables,
            parties: _parties,
            random: DeterministicRandom.Create(seed));
        return ConditionEvaluator.EvaluateAll(in condCtx, choice.Conditions).Passed;
    }

    private static void Close(in SystemContext context, EntityHandle actor)
    {
        using (var write = context.World.Write<DialogueSession>(actor))
        {
            write.Value = default;
        }

        context.Events?.Emit(new DialogueClosedEvent(actor, context.Tick.Tick));
    }

    private static bool Within(in Position from, in Position to, long range) =>
        from.Map == to.Map && from.World.DistanceSquared(to.World) <= range * range;

    private static bool IsDead(World world, EntityHandle entity) =>
        world.Has<VitalsComponent>(entity) && world.Read<VitalsComponent>(entity).IsDead;

    private static void Reject(in SystemContext context, EntityHandle actor, uint sequence, CommandRejectionReason reason) =>
        context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
