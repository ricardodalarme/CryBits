using CryBits.Contracts.Modules;
using CryBits.Contracts.Common;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Server.Quests;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Gameplay.Shared.Events;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Scheduling;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Gameplay.Server.Conditions;

namespace CryBits.Gameplay.Server.Tests.Systems.Dialogues;

/// <summary>Verifies starting conversations, validating choices, quests, and shop choices.</summary>
public sealed class DialogueSystemTests
{
    /// <summary>An in-range interaction opens the first node whose condition holds and reports its offered choices.</summary>
    [Fact]
    public void Talking_needs_the_player_to_face_the_npc()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var speaker = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);

        // The NPC stands to the right of the player, who looks away from it.
        zone.Face(player, new TilePosition(0, 1));
        zone.AddCommand(new PlayerCommand<Interact>(player, 1, new Interact(speaker)));
        zone.RunPhase(SystemPhase.Simulation, 1);
        Assert.False(zone.World.Read<DialogueSession>(player).IsOpen);

        zone.Face(player, new TilePosition(2, 1));
        zone.AddCommand(new PlayerCommand<Interact>(player, 2, new Interact(speaker)));
        zone.RunPhase(SystemPhase.Simulation, 2);
        Assert.True(zone.World.Read<DialogueSession>(player).IsOpen);
    }

    [Fact]
    public void Interact_opens_the_dialogue_node_and_offers_its_choices()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var speaker = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);

        Interact(zone, player, speaker, tick: 1);

        var shown = Assert.Single(zone.Events<DialogueShownEvent>().ToArray());
        Assert.Equal(player, shown.Entity);
        Assert.Equal(DialogueQuestTestKit.Speaker, shown.Speaker);
        Assert.Equal(DialogueQuestTestKit.MainDialogue, shown.Dialogue);
        Assert.Equal(DialogueQuestTestKit.GreetNode, shown.Node);
        Assert.Equal(DialogueQuestTestKit.GreetingChoices, shown.Choices);
        Assert.Equal(new Tick(1), shown.Tick);

        var session = zone.World.Read<DialogueSession>(player);
        Assert.True(session.IsOpen);
        Assert.Equal(speaker, session.Speaker);
        Assert.Equal(DialogueQuestTestKit.MainDialogue, session.Dialogue);
        Assert.Equal(DialogueQuestTestKit.GreetNode, session.Node);
        Assert.Empty(zone.Events<ShopOpenedEvent>().ToArray());
    }

    /// <summary>An out-of-range NPC is refused without opening a conversation.</summary>
    [Fact]
    public void Interact_out_of_range_is_rejected()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var speaker = zone.AddNpc(2, new TilePosition(5, 5), DialogueQuestTestKit.Speaker);

        Interact(zone, player, speaker, tick: 1);

        AssertRejected(zone, CommandRejectionReason.OutOfRangeTarget);
        Assert.Empty(zone.Events<DialogueShownEvent>().ToArray());
        Assert.False(zone.World.Read<DialogueSession>(player).IsOpen);
    }

    /// <summary>A dead actor, a dead NPC, or a missing target is refused.</summary>
    [Fact]
    public void Interact_rejects_dead_entities_and_a_missing_target()
    {
        var deadActorZone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var deadActor = deadActorZone.AddPlayer(1, new TilePosition(1, 1), hp: 0);
        var speakerForDeadActor = deadActorZone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);
        Interact(deadActorZone, deadActor, speakerForDeadActor, tick: 1);
        AssertRejected(deadActorZone, CommandRejectionReason.InvalidState);
        Assert.Empty(deadActorZone.Events<DialogueShownEvent>().ToArray());

        var deadNpcZone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var actor = deadNpcZone.AddPlayer(1, new TilePosition(1, 1));
        var deadSpeaker = deadNpcZone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker, hp: 0);
        Interact(deadNpcZone, actor, deadSpeaker, tick: 1);
        AssertRejected(deadNpcZone, CommandRejectionReason.InvalidState);
        Assert.False(deadNpcZone.World.Read<DialogueSession>(actor).IsOpen);

        var missingZone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var listener = missingZone.AddPlayer(1, new TilePosition(1, 1));
        Interact(missingZone, listener, new EntityHandle(99, 1), tick: 1);
        AssertRejected(missingZone, CommandRejectionReason.UnknownTarget);
    }

    /// <summary>An NPC with only a line says it without opening a conversation.</summary>
    [Fact]
    public void Single_line_npc_says_its_line_without_a_session()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var npc = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.SingleLine);

        Interact(zone, player, npc, tick: 3);

        var shown = Assert.Single(zone.Events<DialogueShownEvent>().ToArray());
        Assert.Equal(player, shown.Entity);
        Assert.Equal(DialogueQuestTestKit.SingleLine, shown.Speaker);
        Assert.True(shown.Dialogue.IsEmpty);
        Assert.Equal(0, shown.Node);
        Assert.Equal(0, shown.Choices);
        Assert.Equal(new Tick(3), shown.Tick);
        Assert.False(zone.World.Read<DialogueSession>(player).IsOpen);
        Assert.Empty(zone.Events<CommandRejectedEvent>().ToArray());
    }

    /// <summary>An NPC with only a shop opens it at once.</summary>
    [Fact]
    public void Shop_only_npc_opens_the_shop()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var npc = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.ShopOnly);

        Interact(zone, player, npc, tick: 4);

        var opened = Assert.Single(zone.Events<ShopOpenedEvent>().ToArray());
        Assert.Equal(player, opened.Entity);
        Assert.Equal(DialogueQuestTestKit.Market, opened.Shop);
        Assert.Equal(new Tick(4), opened.Tick);

        var session = zone.World.Read<ShopSession>(player);
        Assert.True(session.IsOpen);
        Assert.Equal(DialogueQuestTestKit.Market, session.Shop);
        Assert.Empty(zone.Events<DialogueShownEvent>().ToArray());
        Assert.Empty(zone.Events<CommandRejectedEvent>().ToArray());
    }

    /// <summary>An NPC with no line, conversation, or shop refuses the interaction.</summary>
    [Fact]
    public void Plain_npc_without_dialogue_is_rejected()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var npc = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Plain);

        Interact(zone, player, npc, tick: 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Empty(zone.Events<DialogueShownEvent>().ToArray());
        Assert.False(zone.World.Read<ShopSession>(player).IsOpen);
    }

    /// <summary>A conversation with no node whose condition holds is rejected.</summary>
    [Fact]
    public void Conversation_without_a_matching_node_is_rejected()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var npc = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.GatedSpeaker);

        Interact(zone, player, npc, tick: 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Empty(zone.Events<DialogueShownEvent>().ToArray());
        Assert.False(zone.World.Read<DialogueSession>(player).IsOpen);
    }

    /// <summary>Accepting a choice starts the quest, moves to the next node, and selects the active greeting.</summary>
    [Fact]
    public void Choosing_accept_starts_the_quest_and_moves_to_the_next_node()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var speaker = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);

        Interact(zone, player, speaker, tick: 1);
        Choose(zone, player, DialogueQuestTestKit.GreetNode, DialogueQuestTestKit.AcceptKillChoice, tick: 2);

        var shown = Assert.Single(zone.Events<DialogueShownEvent>().ToArray());
        Assert.Equal(DialogueQuestTestKit.AcceptedKillNode, shown.Node);
        Assert.Equal(0, shown.Choices);

        var session = zone.World.Read<DialogueSession>(player);
        Assert.Equal(DialogueQuestTestKit.AcceptedKillNode, session.Node);

        var log = zone.World.Read<QuestLog>(player);
        var slot = log.IndexOf(DialogueQuestTestKit.KillQuest);
        Assert.True(slot >= 0);
        Assert.False(log[slot].Done);
        Assert.Equal(0, log[slot].Kills(0));
        Assert.Equal(
            QuestState.Active,
            QuestRules.State(zone.World, zone.Content, player, DialogueQuestTestKit.KillQuest));

        // The active greeting condition now holds, so the next interaction selects the earlier node.
        Interact(zone, player, speaker, tick: 3);
        var greeting = Assert.Single(zone.Events<DialogueShownEvent>().ToArray());
        Assert.Equal(DialogueQuestTestKit.ActiveGreetingNode, greeting.Node);
        Assert.Equal(DialogueQuestTestKit.ActiveGreetingNode, zone.World.Read<DialogueSession>(player).Node);
    }

    [Fact]
    public void The_first_accepted_quest_adds_the_log()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var speaker = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);

        zone.World.Remove<QuestLog>(player);
        Interact(zone, player, speaker, tick: 1);
        Choose(zone, player, DialogueQuestTestKit.GreetNode, DialogueQuestTestKit.AcceptKillChoice, tick: 2);

        Assert.True(zone.World.Read<QuestLog>(player).IndexOf(DialogueQuestTestKit.KillQuest) >= 0);
    }

    /// <summary>Choices with a stale node, an unknown index, or an unsatisfied condition are rejected.</summary>
    [Fact]
    public void Choices_validate_node_index_and_conditions()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var speaker = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);
        Interact(zone, player, speaker, tick: 1);

        // A command for another node is stale.
        Choose(zone, player, DialogueQuestTestKit.ActiveGreetingNode, DialogueQuestTestKit.AcceptKillChoice, tick: 2);
        AssertRejected(zone, CommandRejectionReason.InvalidState);

        // An index past the node's choices is refused.
        Choose(zone, player, DialogueQuestTestKit.GreetNode, 99, tick: 3);
        AssertRejected(zone, CommandRejectionReason.InvalidState);

        // The item hand-in condition needs the quest to be ready.
        Choose(zone, player, DialogueQuestTestKit.GreetNode, DialogueQuestTestKit.FinishItemChoice, tick: 4);
        AssertRejected(zone, CommandRejectionReason.InvalidState);

        // The secret choice needs a higher level.
        Choose(zone, player, DialogueQuestTestKit.GreetNode, DialogueQuestTestKit.SecretChoice, tick: 5);
        AssertRejected(zone, CommandRejectionReason.InvalidState);

        var session = zone.World.Read<DialogueSession>(player);
        Assert.True(session.IsOpen);
        Assert.Equal(DialogueQuestTestKit.GreetNode, session.Node);
        Assert.Equal(-1, zone.World.Read<QuestLog>(player).IndexOf(DialogueQuestTestKit.KillQuest));
        Assert.Equal(-1, zone.World.Read<QuestLog>(player).IndexOf(DialogueQuestTestKit.ItemQuest));
    }

    /// <summary>Leave ends the conversation and reports the close fact.</summary>
    [Fact]
    public void Leave_closes_the_conversation()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var speaker = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);
        Interact(zone, player, speaker, tick: 1);

        zone.AddCommand(new PlayerCommand<ChooseDialogue>(player, 2, new ChooseDialogue(DialogueQuestTestKit.GreetNode, ChooseDialogue.Leave)));
        zone.RunPhase(SystemPhase.Simulation, 2);

        var closed = Assert.Single(zone.Events<DialogueClosedEvent>().ToArray());
        Assert.Equal(player, closed.Entity);
        Assert.Equal(new Tick(2), closed.Tick);
        Assert.False(zone.World.Read<DialogueSession>(player).IsOpen);
        Assert.Empty(zone.Events<DialogueShownEvent>().ToArray());
    }

    /// <summary>Leave closes an open session even when its dialogue no longer resolves.</summary>
    [Fact]
    public void Leave_closes_an_open_session_before_resolving_the_dialogue()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var speaker = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);
        Interact(zone, player, speaker, tick: 1);

        using (var write = zone.World.Write<DialogueSession>(player))
        {
            write.Value = new DialogueSession(
                speaker,
                new ContentId<DialogueDefinition>(Guid.Parse("4fffffff-0000-4000-8000-000000000001")),
                0);
        }

        zone.AddCommand(new PlayerCommand<ChooseDialogue>(player, 2, new ChooseDialogue(0, ChooseDialogue.Leave)));
        zone.RunPhase(SystemPhase.Simulation, 2);

        Assert.Empty(zone.Events<CommandRejectedEvent>().ToArray());
        var closed = Assert.Single(zone.Events<DialogueClosedEvent>().ToArray());
        Assert.Equal(player, closed.Entity);
        Assert.False(zone.World.Read<DialogueSession>(player).IsOpen);
    }

    /// <summary>A choice that both starts and finishes a quest is rejected before any state changes.</summary>
    [Fact]
    public void Combined_start_and_finish_choice_changes_nothing()
    {
        var content = WithDialogue(
            DialogueQuestTestKit.NewContent(),
            new DialogueDefinition
            {
                Id = DialogueQuestTestKit.MainDialogue,
                Name = LocalizationKey.Empty,
                Nodes =
                [
                    new DialogueNode
                    {
                        Key = "greet",
                        Text = new LocalizationKey("dialogue.greet"),
                        Choices =
                        [
                            new DialogueChoice
                            {
                                Text = new LocalizationKey("dialogue.accept_kill"),
                                When = new DialogueCondition(DialogueQuestTestKit.ItemQuest, QuestState.Ready, 0),
                                StartsQuest = DialogueQuestTestKit.KillQuest,
                                FinishesQuest = DialogueQuestTestKit.ItemQuest,
                            },
                        ],
                    },
                ],
            });
        var zone = new DialogueQuestZone(content);
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: DialogueQuestTestKit.Inventory((DialogueQuestTestKit.Pelt, 2)));
        var speaker = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);
        zone.AcceptQuest(player, DialogueQuestTestKit.ItemQuest);
        var inventoryBefore = zone.World.Read<InventoryState>(player);
        var logBefore = zone.World.Read<QuestLog>(player);
        var progressionBefore = zone.World.Read<CryBits.Gameplay.Shared.Progression.ProgressionState>(player);

        Interact(zone, player, speaker, tick: 1);
        var shown = Assert.Single(zone.Events<DialogueShownEvent>().ToArray());
        Assert.Equal(1, shown.Choices);

        Choose(zone, player, 0, 0, tick: 2);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Empty(zone.Events<DialogueShownEvent>().ToArray());
        Assert.True(inventoryBefore.Equals(zone.World.Read<InventoryState>(player)));
        Assert.True(logBefore.Equals(zone.World.Read<QuestLog>(player)));
        Assert.True(progressionBefore.Equals(zone.World.Read<CryBits.Gameplay.Shared.Progression.ProgressionState>(player)));
        Assert.Equal(2, DialogueQuestTestKit.Quantity(zone, player, DialogueQuestTestKit.Pelt));
        Assert.Equal(0, DialogueQuestTestKit.Quantity(zone, player, DialogueQuestTestKit.Gold));
        Assert.Equal(0, zone.World.Read<CryBits.Gameplay.Shared.Progression.ProgressionState>(player).Experience);
        Assert.Equal(0, zone.World.Read<DialogueSession>(player).Node);
        Assert.True(zone.World.Read<DialogueSession>(player).IsOpen);
    }

    /// <summary>A choice whose quest cannot start because the log is full changes nothing.</summary>
    [Fact]
    public void Start_failure_with_a_full_quest_log_changes_nothing()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var speaker = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);
        var log = zone.World.Read<QuestLog>(player);
        for (var slot = 0; slot < QuestLog.Capacity; slot++)
        {
            var unknown = new ContentId<QuestDefinition>(
                Guid.Parse(FormattableString.Invariant($"5fffffff-0000-4000-8000-{slot:D12}")));
            log = log.With(slot, new QuestEntry(unknown, 0, 0, 0, 0, Done: false));
        }

        using (var write = zone.World.Write<QuestLog>(player))
        {
            write.Value = log;
        }

        var inventoryBefore = zone.World.Read<InventoryState>(player);
        var progressionBefore = zone.World.Read<CryBits.Gameplay.Shared.Progression.ProgressionState>(player);
        Interact(zone, player, speaker, tick: 1);
        Choose(zone, player, DialogueQuestTestKit.GreetNode, DialogueQuestTestKit.AcceptKillChoice, tick: 2);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Empty(zone.Events<DialogueShownEvent>().ToArray());
        Assert.True(log.Equals(zone.World.Read<QuestLog>(player)));
        Assert.True(inventoryBefore.Equals(zone.World.Read<InventoryState>(player)));
        Assert.True(progressionBefore.Equals(zone.World.Read<CryBits.Gameplay.Shared.Progression.ProgressionState>(player)));
        Assert.True(zone.World.Read<DialogueSession>(player).IsOpen);
        Assert.Equal(DialogueQuestTestKit.GreetNode, zone.World.Read<DialogueSession>(player).Node);
    }

    /// <summary>Leave and plain choices without an open session are rejected.</summary>
    [Fact]
    public void Choosing_without_an_open_session_is_rejected()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));

        zone.AddCommand(new PlayerCommand<ChooseDialogue>(player, 1, new ChooseDialogue(0, ChooseDialogue.Leave)));
        zone.RunPhase(SystemPhase.Simulation, 1);
        AssertRejected(zone, CommandRejectionReason.InvalidState);

        zone.AddCommand(new PlayerCommand<ChooseDialogue>(player, 2, new ChooseDialogue(0, 0)));
        zone.RunPhase(SystemPhase.Simulation, 2);
        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Empty(zone.Events<DialogueClosedEvent>().ToArray());
    }

    /// <summary>Walking away closes the conversation.</summary>
    [Fact]
    public void Walking_away_closes_the_conversation()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var speaker = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);
        Interact(zone, player, speaker, tick: 1);

        zone.MoveTo(player, new TilePosition(9, 9));
        zone.RunPhase(SystemPhase.Simulation, 2);

        var closed = Assert.Single(zone.Events<DialogueClosedEvent>().ToArray());
        Assert.Equal(player, closed.Entity);
        Assert.False(zone.World.Read<DialogueSession>(player).IsOpen);
    }

    /// <summary>Dying closes the conversation.</summary>
    [Fact]
    public void Dying_closes_the_conversation()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var speaker = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);
        Interact(zone, player, speaker, tick: 1);

        using (var write = zone.World.Write<VitalPools>(player))
        {
            write.Value = write.Value with { Hp = 0 };
        }

        zone.RunPhase(SystemPhase.Simulation, 2);

        Assert.Single(zone.Events<DialogueClosedEvent>().ToArray());
        Assert.False(zone.World.Read<DialogueSession>(player).IsOpen);
    }

    /// <summary>A shop choice opens the NPC's shop and moves to the next node.</summary>
    [Fact]
    public void Shop_choice_opens_the_shop_and_shows_the_next_node()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var speaker = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);
        Interact(zone, player, speaker, tick: 1);

        Choose(zone, player, DialogueQuestTestKit.GreetNode, DialogueQuestTestKit.OpenShopChoice, tick: 2);

        var opened = Assert.Single(zone.Events<ShopOpenedEvent>().ToArray());
        Assert.Equal(player, opened.Entity);
        Assert.Equal(DialogueQuestTestKit.Market, opened.Shop);

        var session = zone.World.Read<ShopSession>(player);
        Assert.True(session.IsOpen);
        Assert.Equal(DialogueQuestTestKit.Market, session.Shop);

        var shown = Assert.Single(zone.Events<DialogueShownEvent>().ToArray());
        Assert.Equal(DialogueQuestTestKit.ShopOpenNode, shown.Node);
        Assert.Equal(DialogueQuestTestKit.ShopOpenNode, zone.World.Read<DialogueSession>(player).Node);
    }

    private static ContentSnapshot WithDialogue(ContentSnapshot content, DialogueDefinition dialogue)
    {
        var existing = content.Definitions.Get<DialogueDefinition>();
        var others = existing.Items.Where(candidate => candidate.Id != dialogue.Id).ToArray();
        var definitions = content.Definitions with
        {
            Dialogues = new DefinitionCatalog<DialogueDefinition>([.. others, dialogue]),
        };
        return new ContentSnapshot(
            content.Revision,
            content.SchemaVersion,
            definitions,
            content.Maps,
            content.Assets,
            content.Rules,
            content.Localization);
    }

    private static void Interact(
        DialogueQuestZone zone,
        EntityHandle actor,
        EntityHandle target,
        long tick)
    {
        zone.AddCommand(new PlayerCommand<Interact>(actor, 1, new Interact(target)));
        zone.RunPhase(SystemPhase.Simulation, tick);
    }

    private static void Choose(
        DialogueQuestZone zone,
        EntityHandle actor,
        int node,
        int choice,
        long tick)
    {
        zone.AddCommand(new PlayerCommand<ChooseDialogue>(actor, (uint)tick, new ChooseDialogue(node, choice)));
        zone.RunPhase(SystemPhase.Simulation, tick);
    }

    private static void AssertRejected(DialogueQuestZone zone, CommandRejectionReason expected)
    {
        var rejections = zone.Events<CommandRejectedEvent>();
        Assert.Equal(1, rejections.Length);
        Assert.Equal(expected, rejections[0].Reason);
    }
}
