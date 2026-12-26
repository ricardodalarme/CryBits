using CryBits.Client.Quests;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Client.Replication;
using CryBits.Client.Screens;
using CryBits.Client.Session;
using CryBits.Client.Startup;
using CryBits.Client.Tests.Replication;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;
using CryBits.Server.Replication;
using System.Buffers;

namespace CryBits.Client.Tests.Screens.Quests;

/// <summary>The quest tracker and log read the replicated QuestLog and localize its content.</summary>
public sealed class QuestScreenTests
{
    private static readonly EntityKey Local = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));

    [Fact]
    public void Quest_tracker_shows_active_quest_progress_from_the_replica()
    {
        QuestLog log = default(QuestLog)
            .With(0, new QuestEntry(ClientContentFixture.SpiderQuest, 1, 0, 0, 0, Done: false));
        (ScreenList screens, _) = ScreensWithLog(log);

        Assert.NotNull(screens.Get<QuestsWindow>().QuestLog);
        QuestLine quest = Assert.Single(screens.Get<QuestsWindow>().Quests());
        Assert.Equal(ClientContentFixture.SpiderQuest, quest.Quest);
        Assert.Equal("Spider patrol", quest.Name);
        Assert.Equal("Clear the road east.", quest.Description);
        Assert.False(quest.Done);
        Assert.False(quest.Ready);
        QuestObjectiveLine objective = Assert.Single(quest.Objectives);
        Assert.Equal("Forest spider 1/2", objective.Text);
        Assert.Equal(1, objective.Current);
        Assert.Equal(2, objective.Count);
        Assert.False(objective.Met);
        Assert.Equal("50 experience, Gold x25", quest.Rewards);

        Assert.Equal("Spider patrol (active)\n  [ ] Forest spider 1/2", screens.Get<QuestsWindow>().QuestTrackerText());
        Assert.Equal("Spider patrol (active)\n  [ ] Forest spider 1/2", screens.Bindings.Values["quest.tracker"]());
        Assert.True(screens.Bindings.Flags["quest.tracker.visible"]());
        string journal = screens.Bindings.Values["quest.log"]();
        Assert.Contains("[Active] Spider patrol", journal, StringComparison.Ordinal);
        Assert.Contains("Clear the road east.", journal, StringComparison.Ordinal);
        Assert.Contains("[ ] Forest spider 1/2", journal, StringComparison.Ordinal);
        Assert.Contains("Rewards: 50 experience, Gold x25", journal, StringComparison.Ordinal);
        Assert.False(screens.Bindings.Flags["window.quest_log"]());
    }

    [Fact]
    public void Quest_log_window_toggles_through_its_actions()
    {
        (ScreenList screens, _) = ScreensWithLog(default(QuestLog));

        Assert.False(screens.Get<QuestsWindow>().IsOpen);
        screens.Bindings.Actions["rpg.toggle_quest_log"]();
        Assert.True(screens.Get<QuestsWindow>().IsOpen);
        Assert.True(screens.Bindings.Flags["window.quest_log"]());
        screens.Bindings.Actions["rpg.close_quest_log"]();
        Assert.False(screens.Get<QuestsWindow>().IsOpen);
        Assert.False(screens.Bindings.Flags["window.quest_log"]());
        Assert.Equal("No quests yet.", screens.Get<QuestsWindow>().QuestLogText());
        Assert.Equal(string.Empty, screens.Get<QuestsWindow>().QuestTrackerText());
        Assert.False(screens.Bindings.Flags["quest.tracker.visible"]());
    }

    [Fact]
    public void Quest_acceptance_readiness_and_hand_in_are_logged_live()
    {
        (ScreenList screens, ReplicaSynchronizer sync) = ScreensWithLog(default(QuestLog));
        screens.Update();
        Assert.Empty(screens.Get<QuestsWindow>().Quests());

        QuestLog accepted = default(QuestLog)
            .With(0, new QuestEntry(ClientContentFixture.SpiderQuest, 0, 0, 0, 0, Done: false));
        ApplyQuestLogUpdate(sync, 2, accepted);
        screens.Update();

        Assert.Contains("Quest accepted: Spider patrol", screens.Bindings.Values["chat.log"](), StringComparison.Ordinal);
        Assert.True(screens.Bindings.Flags["quest.tracker.visible"]());
        Assert.False(screens.Get<QuestsWindow>().Quests()[0].Ready);

        QuestLog ready = default(QuestLog)
            .With(0, new QuestEntry(ClientContentFixture.SpiderQuest, 2, 0, 0, 0, Done: false));
        ApplyQuestLogUpdate(sync, 3, ready);
        screens.Update();

        QuestLine readyLine = screens.Get<QuestsWindow>().Quests()[0];
        Assert.True(readyLine.Ready);
        Assert.True(readyLine.Objectives[0].Met);
        Assert.Equal("Spider patrol (ready to hand in)\n  [x] Forest spider 2/2", screens.Get<QuestsWindow>().QuestTrackerText());
        Assert.Contains(
            "Quest ready to hand in: Spider patrol",
            screens.Bindings.Values["chat.log"](),
            StringComparison.Ordinal);

        QuestLog done = default(QuestLog)
            .With(0, new QuestEntry(ClientContentFixture.SpiderQuest, 2, 0, 0, 0, Done: true));
        ApplyQuestLogUpdate(sync, 4, done);
        screens.Update();

        Assert.True(screens.Get<QuestsWindow>().Quests()[0].Done);
        Assert.Empty(screens.Get<QuestsWindow>().ActiveQuests());
        Assert.Equal(string.Empty, screens.Get<QuestsWindow>().QuestTrackerText());
        Assert.False(screens.Bindings.Flags["quest.tracker.visible"]());
        Assert.Contains("[Done] Spider patrol", screens.Get<QuestsWindow>().QuestLogText(), StringComparison.Ordinal);
        Assert.Contains(
            "Quest complete: Spider patrol",
            screens.Bindings.Values["chat.log"](),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Quest_objective_item_count_comes_from_the_carried_inventory()
    {
        ContentSnapshot content = ClientContentFixture.StorySnapshot();
        QuestDefinition itemQuest = new()
        {
            Id = new ContentId<QuestDefinition>(Guid.Parse("f3333333-3333-4333-8333-333333333333")),
            Name = new CryBits.Content.Localization.LocalizationKey("quest.spiders.name"),
            Objectives = [new QuestObjective(null, ClientContentFixture.Potion, 3)],
        };
        content = content.WithDefinitions(
            content.Definitions with
            {
                Quests = new CryBits.Content.Catalogs.DefinitionCatalog<QuestDefinition>(
                [
                    content.Definitions.Quests.Items[0],
                    itemQuest,
                ]),
            });
        QuestLog log = default(QuestLog)
            .With(0, new QuestEntry(itemQuest.Id, 0, 0, 0, 0, Done: false));
        (ScreenList screens, _) = ScreensWithLog(log, content, [(ClientContentFixture.Potion.Value, 2)]);

        QuestObjectiveLine objective = Assert.Single(screens.Get<QuestsWindow>().Quests()[0].Objectives);
        Assert.Equal("Potion 2/3", objective.Text);
        Assert.False(objective.Met);
        Assert.False(screens.Get<QuestsWindow>().Quests()[0].Ready);
    }

    [Fact]
    public void A_quest_that_asks_for_one_item_twice_is_not_announced_ready_before_both_are_carried()
    {
        ContentSnapshot content = ClientContentFixture.StorySnapshot();
        QuestDefinition spiders = content.Definitions.Get<QuestDefinition>().Items[0];
        QuestDefinition twice = new()
        {
            Id = new ContentId<QuestDefinition>(Guid.Parse("f4444444-4444-4444-8444-444444444444")),
            Name = spiders.Name,
            Objectives =
            [
                spiders.Objectives[0],
                new QuestObjective(null, ClientContentFixture.Potion, 2),
                new QuestObjective(null, ClientContentFixture.Potion, 2),
            ],
        };
        content = content.WithDefinitions(content.Definitions with
        {
            Quests = new CryBits.Content.Catalogs.DefinitionCatalog<QuestDefinition>([spiders, twice]),
        });
        QuestLog log = default(QuestLog).With(0, new QuestEntry(twice.Id, 0, 0, 0, 0, Done: false));
        (ScreenList screens, ReplicaSynchronizer sync) =
            ScreensWithLog(log, content, [(ClientContentFixture.Potion.Value, 3)]);
        screens.Update();

        ApplyQuestLogUpdate(sync, 2, default(QuestLog).With(0, new QuestEntry(twice.Id, 2, 0, 0, 0, Done: false)));
        screens.Update();

        Assert.False(screens.Get<QuestsWindow>().Quests()[0].Ready);
        Assert.DoesNotContain("ready", screens.Bindings.Values["chat.log"](), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void An_npc_is_marked_for_a_quest_on_offer_and_one_ready_to_hand_in()
    {
        ContentSnapshot content = ClientContentFixture.StorySnapshot();
        var giver = content.Definitions.Npcs.Items[0];
        var talk = new ContentId<DialogueDefinition>(Guid.Parse("f5555555-5555-4555-8555-555555555555"));
        var spiders = ClientContentFixture.SpiderQuest;
        var dialogue = new DialogueDefinition
        {
            Id = talk,
            Name = new("quest.spiders.name"),
            Nodes =
            [
                new DialogueNode
                {
                    Key = "start",
                    Text = new("quest.spiders.name"),
                    Choices =
                    [
                        new DialogueChoice { Text = new("quest.spiders.name"), StartsQuest = spiders },
                        new DialogueChoice { Text = new("quest.spiders.name"), FinishesQuest = spiders },
                    ],
                },
            ],
        };
        var set = content.Definitions;
        content = content.WithDefinitions(new DefinitionSet(
            set.Classes, set.Items, new([giver with { Conversation = talk }]), set.Shops, set.Tilesets)
        {
            Dialogues = new([dialogue]),
            Quests = set.Quests,
        });

        string Mark(QuestLog log) => ScreensWithLog(log, content).Screens.Get<QuestsWindow>().MarkFor(giver.Id);

        QuestLog With(int kills, bool done) =>
            default(QuestLog).With(0, new QuestEntry(spiders, kills, 0, 0, 0, done));

        Assert.Equal("!", Mark(default));
        Assert.Equal(string.Empty, Mark(With(1, done: false)));
        Assert.Equal("?", Mark(With(2, done: false)));
        Assert.Equal(string.Empty, Mark(With(2, done: true)));
    }

    private static (ScreenList Screens, ReplicaSynchronizer Sync) ScreensWithLog(
        QuestLog log,
        ContentSnapshot? content = null,
        (Guid? Item, int Amount)[]? inventory = null)
    {
        content ??= ClientContentFixture.StorySnapshot();
        inventory ??= [];
        var world = new ReplicaWorld { CurrentMap = ClientContentFixture.Map };
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: Local);
        var runtime = new ClientRuntime(sync);
        var player = new ClientUiLocalPlayer { Key = Local };
        var screens = new ScreenList(
            HostTestKit.Session(HostTestKit.OnlineOptions()),
            runtime,
            world,
            player,
            () => content);

        var classId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        byte[] profile = CryBits.Client.Tests.Replication.SnapshotFactory.Profile(classId, "Hero");
        byte[] components = SnapshotFactory.Set(
            (SnapshotComponentId.Position, SnapshotFactory.Position(
                4,
                6,
                (4 * CryBits.Core.Math.WorldUnits.PerTile) + 512,
                (6 * CryBits.Core.Math.WorldUnits.PerTile) + 512,
                CryBits.Core.Math.Direction.Down)),
            (SnapshotComponentId.Movement, SnapshotFactory.Movement()),
            (CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>(), SnapshotFactory.Vitals(100, 50, 100, 50)),
            (SnapshotComponentId.Appearance, SnapshotFactory.Appearance(
                Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)),
            (CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Characters.PlayerProfile>(), profile),
            (SnapshotComponentId.Inventory, SnapshotFactory.Inventory(inventory)),
            (CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Quests.QuestLog>(), QuestLogBody(log)));
        SnapshotSyncResult applied = sync.Apply(SnapshotFactory.Decode(SnapshotFactory.Encode(
            1,
            keyframe: true,
            serverTick: 100,
            spawns: [SnapshotFactory.Spawn(7, Local, CryBits.Contracts.Common.EntityKind.Player, components)],
            map: ClientContentFixture.Map)));
        Assert.True(applied.Applied);
        return (screens, sync);
    }

    private static void ApplyQuestLogUpdate(ReplicaSynchronizer sync, uint sequence, QuestLog log)
    {
        var update = new EntityUpdateSnapshot(
            new WireEntityId(7),
            SnapshotComponentId.Mask(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Quests.QuestLog>()),
            SnapshotFactory.Set((CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Quests.QuestLog>(), QuestLogBody(log))));
        SnapshotSyncResult result = sync.Apply(SnapshotFactory.Decode(SnapshotFactory.Encode(
            sequence,
            baselineSequence: sequence - 1,
            serverTick: 100 + sequence,
            updates: [update],
            map: ClientContentFixture.Map)));
        Assert.True(result.Applied);
    }

    private static byte[] QuestLogBody(QuestLog log)
    {
        return CryBits.Contracts.Modules.ComponentBytes.Of(in log).ToArray();
    }
}
