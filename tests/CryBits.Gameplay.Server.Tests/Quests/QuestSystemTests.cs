using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Quests;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Quests;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Tests.Dialogues;
using CryBits.Gameplay.Server.Tests.Inventory;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Game;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Quests;

/// <summary>Verifies quest kill counting, party sharing, and atomic hand-in.</summary>
public sealed class QuestSystemTests
{
    /// <summary>Kills count for the killer only up to the objective count.</summary>
    [Fact]
    public void Kill_counts_for_the_killer_up_to_the_objective_count()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var wolf = zone.AddNpc(10, new TilePosition(5, 5), DialogueQuestTestKit.Wolf);
        zone.AcceptQuest(player, DialogueQuestTestKit.KillQuest);

        Kill(zone, wolf, player, tick: 1);
        Assert.Equal(1, Kills(zone, player, DialogueQuestTestKit.KillQuest, objective: 0));
        Assert.Equal(
            QuestState.Active,
            QuestRules.State(zone.World, zone.Content, player, DialogueQuestTestKit.KillQuest)
        );

        Kill(zone, wolf, player, tick: 2);
        Assert.Equal(2, Kills(zone, player, DialogueQuestTestKit.KillQuest, objective: 0));
        Assert.Equal(
            QuestState.Ready,
            QuestRules.State(zone.World, zone.Content, player, DialogueQuestTestKit.KillQuest)
        );

        Kill(zone, wolf, player, tick: 3);
        Assert.Equal(2, Kills(zone, player, DialogueQuestTestKit.KillQuest, objective: 0));
    }

    /// <summary>A death with no killer, a non-NPC victim, or an unresolvable killer is ignored.</summary>
    [Fact]
    public void Kill_without_a_resolvable_killer_or_npc_victim_is_ignored()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var otherPlayer = zone.AddPlayer(2, new TilePosition(2, 1));
        var wolf = zone.AddNpc(10, new TilePosition(5, 5), DialogueQuestTestKit.Wolf);
        zone.AcceptQuest(player, DialogueQuestTestKit.KillQuest);

        Kill(zone, wolf, killer: null, tick: 1);
        Kill(zone, otherPlayer, player, tick: 2);
        Kill(zone, wolf, new EntityHandle(99, 1), tick: 3);

        Assert.Equal(0, Kills(zone, player, DialogueQuestTestKit.KillQuest, objective: 0));

        Kill(zone, wolf, player, tick: 4);
        Assert.Equal(1, Kills(zone, player, DialogueQuestTestKit.KillQuest, objective: 0));
    }

    /// <summary>Same-map party members share the kill; another map or another player does not.</summary>
    [Fact]
    public void Party_members_on_the_same_map_share_the_kill()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var killer = zone.AddPlayer(1, new TilePosition(1, 1));
        var sameMapMember = zone.AddPlayer(2, new TilePosition(2, 1));
        var otherMapMember = zone.AddPlayer(3, new TilePosition(1, 1), map: CoreSystemTestKit.WarpMap);
        var bystander = zone.AddPlayer(4, new TilePosition(3, 1));
        var wolf = zone.AddNpc(10, new TilePosition(5, 5), DialogueQuestTestKit.Wolf);

        zone.AcceptQuest(killer, DialogueQuestTestKit.KillQuest);
        zone.AcceptQuest(sameMapMember, DialogueQuestTestKit.KillQuest);
        zone.AcceptQuest(otherMapMember, DialogueQuestTestKit.KillQuest);
        zone.AcceptQuest(bystander, DialogueQuestTestKit.KillQuest);

        Assert.True(zone.Parties.TryInvite(new Tick(0), CoreSystemTestKit.Key(1), CoreSystemTestKit.Key(2), out _));
        Assert.True(zone.Parties.TryAccept(new Tick(1), CoreSystemTestKit.Key(1), CoreSystemTestKit.Key(2), out _));
        Assert.True(zone.Parties.TryInvite(new Tick(2), CoreSystemTestKit.Key(1), CoreSystemTestKit.Key(3), out _));
        Assert.True(zone.Parties.TryAccept(new Tick(3), CoreSystemTestKit.Key(1), CoreSystemTestKit.Key(3), out _));

        Kill(zone, wolf, killer, tick: 10);

        Assert.Equal(1, Kills(zone, killer, DialogueQuestTestKit.KillQuest, objective: 0));
        Assert.Equal(1, Kills(zone, sameMapMember, DialogueQuestTestKit.KillQuest, objective: 0));
        Assert.Equal(0, Kills(zone, otherMapMember, DialogueQuestTestKit.KillQuest, objective: 0));
        Assert.Equal(0, Kills(zone, bystander, DialogueQuestTestKit.KillQuest, objective: 0));
    }

    /// <summary>A dead party member on the same map does not share the kill.</summary>
    [Fact]
    public void Dead_party_member_does_not_share_the_kill()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var killer = zone.AddPlayer(1, new TilePosition(1, 1));
        var aliveMember = zone.AddPlayer(2, new TilePosition(2, 1));
        var deadMember = zone.AddPlayer(3, new TilePosition(3, 1));
        var wolf = zone.AddNpc(10, new TilePosition(5, 5), DialogueQuestTestKit.Wolf);

        zone.AcceptQuest(killer, DialogueQuestTestKit.KillQuest);
        zone.AcceptQuest(aliveMember, DialogueQuestTestKit.KillQuest);
        zone.AcceptQuest(deadMember, DialogueQuestTestKit.KillQuest);
        using (var write = zone.World.Write<VitalPools>(deadMember))
        {
            write.Value = write.Value with { Hp = 0 };
        }

        Assert.True(zone.Parties.TryInvite(new Tick(0), CoreSystemTestKit.Key(1), CoreSystemTestKit.Key(2), out _));
        Assert.True(zone.Parties.TryAccept(new Tick(1), CoreSystemTestKit.Key(1), CoreSystemTestKit.Key(2), out _));
        Assert.True(zone.Parties.TryInvite(new Tick(2), CoreSystemTestKit.Key(1), CoreSystemTestKit.Key(3), out _));
        Assert.True(zone.Parties.TryAccept(new Tick(3), CoreSystemTestKit.Key(1), CoreSystemTestKit.Key(3), out _));

        Kill(zone, wolf, killer, tick: 10);

        Assert.Equal(1, Kills(zone, killer, DialogueQuestTestKit.KillQuest, objective: 0));
        Assert.Equal(1, Kills(zone, aliveMember, DialogueQuestTestKit.KillQuest, objective: 0));
        Assert.Equal(0, Kills(zone, deadMember, DialogueQuestTestKit.KillQuest, objective: 0));
    }

    /// <summary>A handed-in quest no longer counts kills.</summary>
    [Fact]
    public void Done_quest_stops_counting()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var wolf = zone.AddNpc(10, new TilePosition(5, 5), DialogueQuestTestKit.Wolf);
        zone.AcceptQuest(player, DialogueQuestTestKit.KillQuest);
        Kill(zone, wolf, player, tick: 1);
        Kill(zone, wolf, player, tick: 2);

        MarkDone(zone, player, DialogueQuestTestKit.KillQuest);
        Kill(zone, wolf, player, tick: 3);

        Assert.Equal(2, Kills(zone, player, DialogueQuestTestKit.KillQuest, objective: 0));
        Assert.Equal(
            QuestState.Done,
            QuestRules.State(zone.World, zone.Content, player, DialogueQuestTestKit.KillQuest)
        );
    }

    /// <summary>Two objectives for one item ask for their sum, so a ready quest can always be handed in.</summary>
    [Fact]
    public void Two_objectives_for_one_item_need_their_sum()
    {
        var content = DialogueQuestTestKit.NewContent();
        var quests = content.Definitions.Get<QuestDefinition>();
        Assert.True(quests.TryGet(DialogueQuestTestKit.ItemQuest, out var quest));
        content = content.WithDefinitions(
            content.Definitions with
            {
                Quests = new DefinitionCatalog<QuestDefinition>([
                    quest with
                    {
                        Objectives =
                        [
                            new QuestObjective(null, DialogueQuestTestKit.Pelt, 2),
                            new QuestObjective(null, DialogueQuestTestKit.Pelt, 1),
                        ],
                    },
                ]),
            }
        );
        var zone = new DialogueQuestZone(content);
        var short1 = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: DialogueQuestTestKit.Inventory((DialogueQuestTestKit.Pelt, 2))
        );
        var enough = zone.AddPlayer(
            2,
            new TilePosition(3, 1),
            inventory: DialogueQuestTestKit.Inventory((DialogueQuestTestKit.Pelt, 3))
        );
        zone.AcceptQuest(short1, DialogueQuestTestKit.ItemQuest);
        zone.AcceptQuest(enough, DialogueQuestTestKit.ItemQuest);

        Assert.Equal(
            QuestState.Active,
            QuestRules.State(zone.World, zone.Content, short1, DialogueQuestTestKit.ItemQuest)
        );
        Assert.Equal(
            QuestState.Ready,
            QuestRules.State(zone.World, zone.Content, enough, DialogueQuestTestKit.ItemQuest)
        );
    }

    /// <summary>Finished quests stay in the log, so it must hold many more than a game has running at once.</summary>
    [Fact]
    public void The_log_has_room_after_thirty_two_finished_quests()
    {
        var log = default(QuestLog);
        for (var slot = 0; slot < 32; slot++)
        {
            var quest = new ContentId<QuestDefinition>(Guid.Parse($"40000000-0000-4000-8000-{slot + 1:D12}"));
            log = log.With(slot, new QuestEntry(quest, 0, 0, 0, 0, Done: true));
        }

        Assert.True(log.IndexOf(default) >= 0);
    }

    /// <summary>Handing in takes the items, pays the reward and experience, and marks the quest done once.</summary>
    [Fact]
    public void Handing_in_removes_items_pays_rewards_and_marks_done()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: DialogueQuestTestKit.Inventory((DialogueQuestTestKit.Pelt, 2))
        );
        var speaker = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);
        zone.AcceptQuest(player, DialogueQuestTestKit.ItemQuest);

        Interact(zone, player, speaker, tick: 1);
        var greeting = Assert.Single(zone.Events<DialogueShownEvent>().ToArray());
        Assert.Equal(DialogueQuestTestKit.ReadyItemChoices, greeting.Choices);

        Choose(zone, player, DialogueQuestTestKit.GreetNode, DialogueQuestTestKit.FinishItemChoice, tick: 2);

        var shown = Assert.Single(zone.Events<DialogueShownEvent>().ToArray());
        Assert.Equal(DialogueQuestTestKit.FinishedItemNode, shown.Node);
        Assert.Empty(zone.Events<CommandRejectedEvent>().ToArray());

        Assert.Equal(0, DialogueQuestTestKit.Quantity(zone, player, DialogueQuestTestKit.Pelt));
        Assert.Equal(5, DialogueQuestTestKit.Quantity(zone, player, DialogueQuestTestKit.Gold));
        Assert.True(
            zone.World.Read<QuestLog>(player)[
                zone.World.Read<QuestLog>(player).IndexOf(DialogueQuestTestKit.ItemQuest)
            ].Done
        );

        // The hand-in emits an experience fact; the leveling system applies it in the next phase, once.
        var awarded = Assert.Single(zone.Events<ExperienceAwardedEvent>().ToArray());
        Assert.Equal(player, awarded.Entity);
        Assert.Equal(20, awarded.Amount);
        Assert.Equal(0, zone.World.Read<ProgressionState>(player).Experience);
        zone.RunPhase(SystemPhase.PostSimulation, 2);
        Assert.Equal(20, zone.World.Read<ProgressionState>(player).Experience);
        zone.RunPhase(SystemPhase.PostSimulation, 2);
        Assert.Equal(20, zone.World.Read<ProgressionState>(player).Experience);
        Assert.Equal(
            QuestState.Done,
            QuestRules.State(zone.World, zone.Content, player, DialogueQuestTestKit.ItemQuest)
        );

        // The now-done quest is not offered again, and repeating the choice changes nothing.
        Interact(zone, player, speaker, tick: 3);
        var repeatedGreeting = Assert.Single(zone.Events<DialogueShownEvent>().ToArray());
        Assert.Equal(DialogueQuestTestKit.GreetingChoices, repeatedGreeting.Choices);

        Choose(zone, player, DialogueQuestTestKit.GreetNode, DialogueQuestTestKit.FinishItemChoice, tick: 4);
        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(5, DialogueQuestTestKit.Quantity(zone, player, DialogueQuestTestKit.Gold));
        Assert.Equal(20, zone.World.Read<ProgressionState>(player).Experience);
    }

    /// <summary>Handing in without enough items is rejected and leaves everything unchanged.</summary>
    [Fact]
    public void Handing_in_without_the_items_changes_nothing()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: DialogueQuestTestKit.Inventory((DialogueQuestTestKit.Pelt, 1))
        );
        var speaker = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);
        zone.AcceptQuest(player, DialogueQuestTestKit.ItemQuest);
        var inventoryBefore = zone.World.Read<InventoryState>(player);
        var logBefore = zone.World.Read<QuestLog>(player);

        Interact(zone, player, speaker, tick: 1);
        var greeting = Assert.Single(zone.Events<DialogueShownEvent>().ToArray());
        Assert.Equal(DialogueQuestTestKit.GreetingChoices, greeting.Choices);

        Choose(zone, player, DialogueQuestTestKit.GreetNode, DialogueQuestTestKit.FinishItemChoice, tick: 2);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Empty(zone.Events<DialogueShownEvent>().ToArray());
        Assert.True(inventoryBefore.Equals(zone.World.Read<InventoryState>(player)));
        Assert.True(logBefore.Equals(zone.World.Read<QuestLog>(player)));
        Assert.Equal(0, zone.World.Read<ProgressionState>(player).Experience);
        Assert.Equal(
            QuestState.Active,
            QuestRules.State(zone.World, zone.Content, player, DialogueQuestTestKit.ItemQuest)
        );
    }

    /// <summary>A hand-in whose reward cannot fit rolls back the item removal and quest progress.</summary>
    [Fact]
    public void Handing_in_is_atomic_when_the_reward_cannot_fit()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: DialogueQuestTestKit.FullExcept((DialogueQuestTestKit.Pelt, 1))
        );
        var speaker = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);
        zone.AcceptQuest(player, DialogueQuestTestKit.AtomicQuest);

        const int ReadyAtomicChoices =
            (1 << DialogueQuestTestKit.AcceptKillChoice)
            | (1 << DialogueQuestTestKit.FinishAtomicChoice)
            | (1 << DialogueQuestTestKit.OpenShopChoice)
            | (1 << DialogueQuestTestKit.LeaveChoice);

        var inventoryBefore = zone.World.Read<InventoryState>(player);
        var logBefore = zone.World.Read<QuestLog>(player);
        var progressionBefore = zone.World.Read<ProgressionState>(player);

        Interact(zone, player, speaker, tick: 1);
        var greeting = Assert.Single(zone.Events<DialogueShownEvent>().ToArray());
        Assert.Equal(ReadyAtomicChoices, greeting.Choices);

        Choose(zone, player, DialogueQuestTestKit.GreetNode, DialogueQuestTestKit.FinishAtomicChoice, tick: 2);

        AssertRejected(zone, CommandRejectionReason.InventoryFull);
        Assert.Empty(zone.Events<DialogueShownEvent>().ToArray());
        Assert.True(inventoryBefore.Equals(zone.World.Read<InventoryState>(player)));
        Assert.True(logBefore.Equals(zone.World.Read<QuestLog>(player)));
        Assert.True(progressionBefore.Equals(zone.World.Read<ProgressionState>(player)));
        Assert.Equal(0, DialogueQuestTestKit.Quantity(zone, player, DialogueQuestTestKit.Blade));
        Assert.Equal(0, DialogueQuestTestKit.Quantity(zone, player, DialogueQuestTestKit.Buckler));
        Assert.Equal(DialogueQuestTestKit.GreetNode, zone.World.Read<DialogueSession>(player).Node);
    }

    /// <summary>A reserved item slot blocks the hand-in without changing anything.</summary>
    [Fact]
    public void Handing_in_respects_a_reserved_item_slot()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent(), new StubReservations(0));
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: DialogueQuestTestKit.Inventory((DialogueQuestTestKit.Pelt, 2))
        );
        var speaker = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);
        zone.AcceptQuest(player, DialogueQuestTestKit.ItemQuest);
        var inventoryBefore = zone.World.Read<InventoryState>(player);
        var logBefore = zone.World.Read<QuestLog>(player);

        Interact(zone, player, speaker, tick: 1);
        Choose(zone, player, DialogueQuestTestKit.GreetNode, DialogueQuestTestKit.FinishItemChoice, tick: 2);

        AssertRejected(zone, CommandRejectionReason.ReservationConflict);
        Assert.Empty(zone.Events<DialogueShownEvent>().ToArray());
        Assert.True(inventoryBefore.Equals(zone.World.Read<InventoryState>(player)));
        Assert.True(logBefore.Equals(zone.World.Read<QuestLog>(player)));
    }

    /// <summary>Repeating the same fixed-seed command sequence produces the same state hash.</summary>
    [Fact]
    public void Repeated_runs_of_the_same_commands_produce_the_same_state_hash()
    {
        var first = RunScripted();
        var second = RunScripted();

        Assert.Equal(first.Hash, second.Hash);
        Assert.Equal(first.State, second.State);
    }

    private static (ulong Hash, string State) RunScripted()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent());
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: DialogueQuestTestKit.Inventory((DialogueQuestTestKit.Pelt, 2))
        );
        var speaker = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);
        var wolf = zone.AddNpc(10, new TilePosition(5, 5), DialogueQuestTestKit.Wolf);

        zone.AcceptQuest(player, DialogueQuestTestKit.ItemQuest);
        Interact(zone, player, speaker, tick: 1);
        Choose(zone, player, DialogueQuestTestKit.GreetNode, DialogueQuestTestKit.FinishItemChoice, tick: 2);
        zone.RunPhase(SystemPhase.PostSimulation, 2);
        zone.AcceptQuest(player, DialogueQuestTestKit.KillQuest);
        Kill(zone, wolf, player, tick: 3);
        Kill(zone, wolf, player, tick: 4);

        var log = zone.World.Read<QuestLog>(player);
        var kills = log[log.IndexOf(DialogueQuestTestKit.KillQuest)].Kills(0);
        var done = log[log.IndexOf(DialogueQuestTestKit.ItemQuest)].Done;
        var state =
            $"{kills}:{done}:"
            + DialogueQuestTestKit.Quantity(zone, player, DialogueQuestTestKit.Gold)
            + ":"
            + zone.World.Read<ProgressionState>(player).Experience;

        return (ZoneStateHash.Compute(zone.World), state);
    }

    private static void Interact(DialogueQuestZone zone, EntityHandle actor, EntityHandle target, long tick)
    {
        zone.AddCommand(new PlayerCommand<Interact>(actor, 1, new Interact(target)));
        zone.RunPhase(SystemPhase.Simulation, tick);
    }

    private static void Choose(DialogueQuestZone zone, EntityHandle actor, int node, int choice, long tick)
    {
        zone.AddCommand(new PlayerCommand<ChooseDialogue>(actor, (uint)tick, new ChooseDialogue(node, choice)));
        zone.RunPhase(SystemPhase.Simulation, tick);
    }

    /// <summary>Talk, place and variable goals fill the same counters the log already shows.</summary>
    [Fact]
    public void Talking_arriving_and_variables_fill_their_goals()
    {
        var content = DialogueQuestTestKit.NewContent();
        var errand = new ContentId<QuestDefinition>(Guid.Parse("c0de0000-0000-4000-8000-0000000000e1"));
        var quest = new QuestDefinition
        {
            Id = errand,
            Name = new("quest.errand.name"),
            Objectives =
            [
                new QuestObjective(null, null, 1, Talk: DialogueQuestTestKit.Speaker),
                new QuestObjective(null, null, 1, Reach: CoreSystemTestKit.WarpMap),
                new QuestObjective(null, null, 3, Variable: "bridge.planks"),
            ],
        };
        var zone = new DialogueQuestZone(
            new ContentSnapshot(
                content.Revision,
                content.SchemaVersion,
                content.Definitions with
                {
                    Quests = new([.. content.Definitions.Quests.Items, quest]),
                },
                content.Maps,
                content.Assets,
                content.Rules,
                content.Localization
            )
        );
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var traveller = zone.AddPlayer(2, new TilePosition(1, 1), map: CoreSystemTestKit.WarpMap);
        zone.AcceptQuest(player, errand);
        zone.AcceptQuest(traveller, errand);

        var speaker = zone.AddNpc(10, new TilePosition(1, 2), DialogueQuestTestKit.Speaker);
        zone.Face(player, new TilePosition(1, 2));
        zone.AddCommand(new PlayerCommand<Interact>(player, 1, new Interact(speaker)));
        zone.RunPhase(SystemPhase.Simulation, 1);
        zone.AddCommand(new PlayerCommand<Interact>(player, 2, new Interact(speaker)));
        zone.RunPhase(SystemPhase.Simulation, 2);
        var key = zone.World.Entities.Key(player);
        zone.Variables.SetNumber(VariableScope.Character, key.Value, "bridge.planks", 5);
        zone.RunPhase(SystemPhase.GlobalDomain, 3);

        Assert.Equal(1, Kills(zone, player, errand, objective: 0));
        Assert.Equal(0, Kills(zone, player, errand, objective: 1));
        Assert.Equal(3, Kills(zone, player, errand, objective: 2));
        Assert.Equal(1, Kills(zone, traveller, errand, objective: 1));
        Assert.Equal(0, Kills(zone, traveller, errand, objective: 0));

        // A variable goal follows the variable; a place once reached stays reached.
        zone.Variables.SetNumber(VariableScope.Character, key.Value, "bridge.planks", 2);
        zone.RunPhase(SystemPhase.GlobalDomain, 4);
        Assert.Equal(2, Kills(zone, player, errand, objective: 2));
    }

    /// <summary>A repeatable quest leaves the log when due; a daily one only on a later day.</summary>
    [Theory]
    [InlineData(QuestRepeat.Never, false, false)]
    [InlineData(QuestRepeat.Always, true, true)]
    [InlineData(QuestRepeat.Daily, false, true)]
    public void A_finished_quest_comes_back_when_due(QuestRepeat repeat, bool sameDay, bool nextDay)
    {
        var content = DialogueQuestTestKit.NewContent();
        var chore = new ContentId<QuestDefinition>(Guid.Parse("c0de0000-0000-4000-8000-0000000000e2"));
        var after = new ContentId<QuestDefinition>(Guid.Parse("c0de0000-0000-4000-8000-0000000000e3"));
        QuestObjective[] goals = [new(DialogueQuestTestKit.Wolf, null, 1)];
        var zone = new DialogueQuestZone(
            new ContentSnapshot(
                content.Revision,
                content.SchemaVersion,
                content.Definitions with
                {
                    Quests = new([
                        .. content.Definitions.Quests.Items,
                        new QuestDefinition
                        {
                            Id = chore,
                            Name = new("quest.chore"),
                            Repeat = repeat,
                            Objectives = [.. goals],
                        },
                        new QuestDefinition
                        {
                            Id = after,
                            Name = new("quest.after"),
                            Requires = chore,
                            Objectives = [.. goals],
                        },
                    ]),
                },
                content.Maps,
                content.Assets,
                content.Rules,
                content.Localization
            )
        );
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        zone.AcceptQuest(player, chore);
        MarkDone(zone, player, chore);
        var day = new Day { Today = 100 };
        var system = new QuestSystem(variables: zone.Variables, day: day, history: zone.QuestHistory);

        bool Run()
        {
            var context = zone.SystemContext(1);
            system.Execute(in context);
            system.Execute(in context);
            return zone.World.Read<QuestLog>(player).IndexOf(chore) < 0;
        }

        Assert.Equal(sameDay, Run());
        day.Today = 101;
        Assert.Equal(nextDay, Run());
        Assert.Equal(
            QuestState.Available,
            QuestRules.State(zone.World, zone.Content, player, after, zone.Variables, questHistory: zone.QuestHistory)
        );
    }

    private sealed class Day : IGameDay
    {
        public int Today { get; set; }
    }

    private static void Kill(DialogueQuestZone zone, EntityHandle victim, EntityHandle? killer, long tick)
    {
        zone.StageEvent(new EntityDiedEvent(victim, killer, new Tick(tick)));
        zone.RunPhase(SystemPhase.GlobalDomain, tick);
    }

    private static int Kills(
        DialogueQuestZone zone,
        EntityHandle player,
        ContentId<QuestDefinition> quest,
        int objective
    )
    {
        var log = zone.World.Read<QuestLog>(player);
        var slot = log.IndexOf(quest);
        return slot < 0 ? 0 : log[slot].Kills(objective);
    }

    private static void MarkDone(DialogueQuestZone zone, EntityHandle player, ContentId<QuestDefinition> quest)
    {
        var log = zone.World.Read<QuestLog>(player);
        var slot = log.IndexOf(quest);
        using var write = zone.World.Write<QuestLog>(player);
        write.Value = log.With(slot, log[slot] with { Done = true });
    }

    private static void AssertRejected(DialogueQuestZone zone, CommandRejectionReason expected)
    {
        var rejections = zone.Events<CommandRejectedEvent>();
        Assert.Equal(1, rejections.Length);
        Assert.Equal(expected, rejections[0].Reason);
    }
}
