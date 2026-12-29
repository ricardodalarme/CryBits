using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Events;
using CryBits.Gameplay.Server.Tests.Dialogues;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Events;

public sealed partial class EventTriggerTests
{
    private static readonly TilePosition Start = new(3, 4);

    [Fact]
    public void Each_level_gained_runs_the_event_once_for_the_player_who_gained_it()
    {
        var game = new Game(Counting(EventTrigger.LevelUp));
        var first = game.Join(1);
        var second = game.Join(2);

        game.SetLevel(first, 3);
        game.Run(10);

        Assert.Equal(2, game.Ran(first, "levelup"));
        Assert.Equal(0, game.Ran(second, "levelup"));
    }

    [Fact]
    public void The_first_login_counts_once_and_every_login_counts()
    {
        var game = new Game(Counting(EventTrigger.FirstLogin), Counting(EventTrigger.Login));
        var player = game.Join(1);
        game.LogIn(player, isNew: true);
        game.Run(35);
        game.LogIn(player, isNew: true);
        game.Run(35);

        Assert.Equal(1, game.Ran(player, "firstlogin"));
        Assert.Equal(2, game.Ran(player, "login"));
    }

    [Fact]
    public void What_was_waiting_runs_once_after_a_restart()
    {
        var game = new Game(Counting(EventTrigger.LevelUp));
        var player = game.Join(1);
        game.SetLevel(player, 2);
        game.Whole(1);
        var saved = game.Save(player);

        var again = new Game(Counting(EventTrigger.LevelUp));
        var back = again.Join(1, saved, level: 2);
        again.Run(10);

        Assert.Equal(1, again.Ran(back, "levelup"));
    }

    [Fact]
    public void A_death_shows_at_once_and_what_it_gives_waits_until_the_player_is_up()
    {
        var death = Counting(EventTrigger.Death);
        death = death with
        {
            Pages =
            [
                death.Pages[0] with
                {
                    Commands = [new NoticeCommand(new("event.died")), .. death.Pages[0].Commands],
                },
            ],
        };
        var game = new Game(death, Counting(EventTrigger.Respawn));
        var player = game.Join(1);

        game.SetHealth(player, 0);
        game.Whole(1);
        game.World.RunPhase(SystemPhase.Simulation, 500);
        Assert.Single(game.World.Events<EventCueEvent>().ToArray());
        game.Run(5);
        Assert.Equal((0, 0), (game.Ran(player, "death"), game.Ran(player, "respawn")));

        game.SetHealth(player, 100);
        game.Run(5);
        Assert.Equal((1, 1), (game.Ran(player, "death"), game.Ran(player, "respawn")));
    }

    [Fact]
    public void An_item_gained_counts_for_the_item_the_page_names()
    {
        var game = new Game(Counting(EventTrigger.ItemGained, DialogueQuestTestKit.Pelt.Value.ToString("D")));
        var player = game.Join(1);

        game.Put(player, DialogueQuestTestKit.Gold, 5);
        game.Run(5);
        Assert.Equal(0, game.Ran(player, "itemgained"));

        game.Put(player, DialogueQuestTestKit.Pelt, 1);
        game.Run(5);
        Assert.Equal(1, game.Ran(player, "itemgained"));
    }

    [Fact]
    public void A_reward_that_does_not_fit_is_given_once_when_there_is_room()
    {
        var reward = new EventDefinition
        {
            Id = new(Guid.Parse("e0000000-0000-4000-8000-0000000000b1")),
            Name = new("event.name"),
            Pages =
            [
                new EventPage
                {
                    Trigger = EventTrigger.LevelUp,
                    Commands = [new EffectsCommand([new GiveItemEffect(DialogueQuestTestKit.Pelt, 1)])],
                },
            ],
        };
        var game = new Game(reward);
        var player = game.Join(1);
        game.Fill(player);

        game.SetLevel(player, 2);
        game.Run(10);
        Assert.Equal(0, game.Has(player, DialogueQuestTestKit.Pelt));

        game.Empty(player);
        game.Run(10);
        game.Put(player, DialogueQuestTestKit.Gold, 1);
        game.Run(10);

        Assert.Equal(1, game.Has(player, DialogueQuestTestKit.Pelt));
    }

    [Fact]
    public void A_watched_variable_runs_the_event_when_it_changes()
    {
        var game = new Game(Counting(EventTrigger.VariableChanged, "bell"));
        var player = game.Join(1);
        var character = game.World.World.Entities.Key(player).Value;

        game.World.Variables.SetNumber(VariableScope.Character, character, "bell", 4);
        game.Run(10);

        Assert.Equal(1, game.Ran(player, "variablechanged"));
    }

    [Fact]
    public void Defeating_the_named_character_runs_the_event()
    {
        var game = new Game(Counting(EventTrigger.Kill, DialogueQuestTestKit.Wolf.Value.ToString("D")));
        var player = game.Join(1);
        var wolf = game.World.AddNpc(50, new TilePosition(4, 4), DialogueQuestTestKit.Wolf);

        game.World.StageEvent(new EntityDiedEvent(wolf, player, default));
        game.World.RunPhase(SystemPhase.GlobalDomain, 1000);
        game.Run(5);

        Assert.Equal(1, game.Ran(player, "kill"));
    }

    [Fact]
    public void Putting_something_on_and_handing_in_a_quest_each_run_once()
    {
        var game = new Game(Counting(EventTrigger.Equipment), Counting(EventTrigger.QuestFinished));
        var player = game.Join(1);
        var quest = new QuestEntry(DialogueQuestTestKit.KillQuest, 0, 0, 0, 0, Done: false);
        game.SetQuest(player, quest);
        game.Run(3);

        game.Wear(player, DialogueQuestTestKit.Blade);
        game.SetQuest(player, quest with { Done = true });
        game.Run(10);

        Assert.Equal(1, game.Ran(player, "equipment"));
        Assert.Equal(1, game.Ran(player, "questfinished"));
    }

    [Fact]
    public void One_event_can_wait_for_two_things()
    {
        var both = Counting(EventTrigger.Login);
        both = both with { Pages = [both.Pages[0], Counting(EventTrigger.LevelUp).Pages[0]] };
        var game = new Game(both);
        var player = game.Join(1);

        game.LogIn(player, isNew: false);
        game.SetLevel(player, 2);
        game.Run(35);

        Assert.Equal((1, 1), (game.Ran(player, "login"), game.Ran(player, "levelup")));
    }

    [Fact]
    public void A_page_with_nothing_to_do_means_already_taken()
    {
        var gift = Counting(EventTrigger.Login);
        var first = gift.Pages[0] with
        {
            Commands =
            [
                new NoticeCommand(new("event.gift")),
                new EffectsCommand([
                    new GiveItemEffect(DialogueQuestTestKit.Pelt, 1),
                    new SetVariableEffect("self.taken"),
                ]),
            ],
        };
        var taken = new EventPage { Trigger = EventTrigger.Login, Conditions = [new VariableCondition("self.taken")] };
        var game = new Game(gift with { Pages = [first, taken] });
        var player = game.Join(1);
        game.LogIn(player, isNew: false);
        game.Run(35);

        for (var login = 0; login < 10; login++)
        {
            game.LogIn(player, isNew: false);
            game.Whole(31);
            game.World.RunPhase(SystemPhase.Simulation, 10_000 + login);
            Assert.Empty(game.World.Events<EventCueEvent>().ToArray());
        }

        Assert.Equal(1, game.Has(player, DialogueQuestTestKit.Pelt));
        Assert.Equal(0, game.World.Variables.GetCharacterNumber(game.World.World.Entities.Key(player), "rpg.q.held"));
    }

    [Fact]
    public void A_cost_that_could_not_be_paid_is_not_taken_later()
    {
        var fee = Counting(EventTrigger.LevelUp);
        var game = new Game(
            fee with
            {
                Pages =
                [
                    fee.Pages[0] with
                    {
                        Commands = [new EffectsCommand([new TakeItemEffect(DialogueQuestTestKit.Gold, 5)])],
                    },
                ],
            }
        );
        var player = game.Join(1);

        game.SetLevel(player, 2);
        game.Run(10);
        game.Put(player, DialogueQuestTestKit.Gold, 20);
        game.Run(10);

        Assert.Equal(20, game.Has(player, DialogueQuestTestKit.Gold));
    }

    // Counts its runs in a variable named after what starts it.
    private static EventDefinition Counting(EventTrigger trigger, string about = "") =>
        new()
        {
            Id = new(Guid.Parse($"e0000000-0000-4000-8000-0000000000{(int)trigger + 16:x2}")),
            Name = new("event.name"),
            Pages =
            [
                new EventPage
                {
                    Trigger = trigger,
                    About = about,
                    Commands =
                    [
                        new EffectsCommand([
                            new SetVariableEffect(
                                trigger.ToString().ToLowerInvariant(),
                                Operation: VariableOperation.Add
                            ),
                        ]),
                    ],
                },
            ],
        };

    private sealed partial class Game
    {
        private long _tick;

        public Game(params EventDefinition[] events)
        {
            var content = DialogueQuestTestKit.NewContent();
            World = new DialogueQuestZone(
                new ContentSnapshot(
                    content.Revision,
                    content.SchemaVersion,
                    content.Definitions with
                    {
                        Events = new DefinitionCatalog<EventDefinition>(events),
                    },
                    content.Maps,
                    content.Assets,
                    content.Rules,
                    content.Localization
                )
            );
        }

        public DialogueQuestZone World { get; }

        public EntityHandle Join(int key, ModuleSaveSection? saved = null, int level = 1)
        {
            var player = World.AddPlayer(key, Start, level: level);
            if (saved is not null)
            {
                World.EventState.TryRestoreCharacterSection(World.World.Entities.Key(player), saved.Data);
            }

            Whole(35);
            return player;
        }

        public ModuleSaveSection Save(EntityHandle player) =>
            World.EventState.CaptureCharacterSection(World.World.Entities.Key(player))!;

        public void LogIn(EntityHandle player, bool isNew) =>
            EventTriggers.LoggedIn(World.EventState, World.Content, World.World.Entities.Key(player), isNew);

        public void Whole(int ticks)
        {
            for (var i = 0; i < ticks; i++)
            {
                World.RunPhase(SystemPhase.Simulation, ++_tick);
                World.RunPhase(SystemPhase.GlobalDomain, _tick);
            }
        }

        public void Run(int ticks) => Whole(ticks);

        public long Ran(EntityHandle player, string name) =>
            World.Variables.GetCharacterNumber(World.World.Entities.Key(player), name);

        public void SetLevel(EntityHandle player, int level)
        {
            var progression = World.World.Read<ProgressionState>(player);
            using var write = World.World.Write<ProgressionState>(player);
            write.Value = progression with { Level = level };
        }

        public void SetHealth(EntityHandle player, int health)
        {
            var vitals = World.World.Read<VitalPools>(player);
            using var write = World.World.Write<VitalPools>(player);
            write.Value = vitals with { Hp = health };
        }

        public void SetQuest(EntityHandle player, QuestEntry entry)
        {
            var log = World.World.Read<QuestLog>(player);
            using var write = World.World.Write<QuestLog>(player);
            write.Value = log.With(0, entry);
        }

        public void Wear(EntityHandle player, ContentId<ItemDefinition> item)
        {
            var worn = World.World.Read<EquipmentState>(player);
            using var write = World.World.Write<EquipmentState>(player);
            write.Value = worn.With(0, new ItemStack(item, 1));
        }

        public void Put(EntityHandle player, ContentId<ItemDefinition> item, int amount)
        {
            var bag = World.World.Read<InventoryState>(player);
            var slot = 0;
            while (!bag.GetSlot(slot).IsEmpty)
            {
                slot++;
            }

            using var write = World.World.Write<InventoryState>(player);
            write.Value = bag.WithSlot(slot, new ItemStack(item, amount));
        }

        public void Fill(EntityHandle player)
        {
            for (var slot = 0; slot < InventoryState.Capacity; slot++)
            {
                Put(player, DialogueQuestTestKit.Filler, 1);
            }
        }

        public void Empty(EntityHandle player)
        {
            using var write = World.World.Write<InventoryState>(player);
            write.Value = InventoryState.Empty;
        }

        public int Has(EntityHandle player, ContentId<ItemDefinition> item)
        {
            var total = 0;
            foreach (var stack in World.World.Read<InventoryState>(player).Slots)
            {
                total += stack.Item == item ? stack.Amount : 0;
            }

            return total;
        }
    }
}
