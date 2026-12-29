using System.Collections.Immutable;
using System.Text.Json;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Serialization;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Events;
using CryBits.Gameplay.Server.Tests.Dialogues;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;
using Mining.Server;
using Mining.Shared;

namespace CryBits.Gameplay.Server.Tests.Events;

public sealed class EventSceneTests
{
    private static readonly ContentId<EventDefinition> Scene = new(Guid.Parse("e0000000-0000-4000-8000-0000000000a1"));
    private static readonly TilePosition Start = new(3, 4);

    [Fact]
    public void A_shop_opened_by_an_event_stays_open_without_a_keeper_until_the_player_walks_away()
    {
        var game = new Game(holds: false, new ShopCommand(DialogueQuestTestKit.Market));
        var player = game.Join(1);

        game.Use(player);
        game.Run(30);

        Assert.Equal(DialogueQuestTestKit.Market, game.World.World.Read<ShopSession>(player).Shop);
        Assert.True(game.World.World.Read<ShopSession>(player).IsOpen);

        game.World.MoveTo(player, new TilePosition(3, 9));
        game.Run(2);

        Assert.False(game.World.World.Read<ShopSession>(player).IsOpen);
    }

    [Fact]
    public void An_event_opens_a_crafting_place_where_the_player_stands()
    {
        var game = new Game(holds: false, new CraftingCommand(DialogueQuestTestKit.Campfire));
        var player = game.Join(1);

        game.Use(player);
        game.Run(2);

        Assert.Equal(DialogueQuestTestKit.Campfire, game.World.World.Read<CraftingSession>(player).Station);
    }

    [Fact]
    public void A_walked_player_arrives_is_held_on_the_way_and_is_free_again_after()
    {
        var game = new Game(holds: false, new WalkCommand(default, Direction.Right, 3));
        var player = game.Join(1);
        var from = game.Position(player);

        game.Use(player);
        game.Run(2);
        Assert.True(game.Prompt(player).IsOpen);
        game.Run(90);

        Assert.Equal(from.X + (3 * WorldUnits.PerTile), game.Position(player).X);
        Assert.Equal(from.Y, game.Position(player).Y);
        Assert.False(game.Prompt(player).IsOpen);
        Assert.False(game.World.World.Read<MovementState>(player).Moving);
    }

    [Fact]
    public void A_walked_npc_turns_to_the_player_and_stays_until_the_scene_ends()
    {
        var game = new Game(
            holds: true,
            new WalkCommand(DialogueQuestTestKit.Plain, Direction.Down, 2),
            new FaceCommand(DialogueQuestTestKit.Plain, Direction.None),
            new SayCommand(new("event.hello"))
        );
        var player = game.Join(1);
        var npc = game.World.AddNpc(50, new TilePosition(6, 2), DialogueQuestTestKit.Plain);
        var from = game.Position(npc);

        game.Use(player);
        game.Run(90);

        Assert.Equal(from.Y + (2 * WorldUnits.PerTile), game.Position(npc).Y);
        Assert.Equal(Direction.Left, game.World.World.Read<Position>(npc).Facing);
        Assert.True(game.Prompt(player).IsOpen);

        // A plan of its own must not move it while the player is still in the scene.
        using (var path = game.World.World.Write<PathFollow>(npc))
        {
            path.Value = new PathFollow(from, Active: true);
        }

        game.Run(30);
        Assert.Equal(from.Y + (2 * WorldUnits.PerTile), game.Position(npc).Y);

        game.World.AddCommand(
            new PlayerCommand<AnswerEvent>(player, 1, new AnswerEvent(game.Prompt(player).Step, AnswerEvent.Continue))
        );
        game.Run(90);

        Assert.False(game.Prompt(player).IsOpen);
        Assert.Equal(from.Y, game.Position(npc).Y);
    }

    [Fact]
    public void A_player_who_leaves_in_the_middle_of_a_scene_lets_the_npc_go()
    {
        var game = new Game(
            holds: true,
            new WalkCommand(DialogueQuestTestKit.Plain, Direction.Down, 2),
            new SayCommand(new("event.hello"))
        );
        var player = game.Join(1);
        var npc = game.World.AddNpc(50, new TilePosition(6, 2), DialogueQuestTestKit.Plain);
        var home = game.Position(npc);
        game.Use(player);
        game.Run(90);

        Assert.NotEqual(home, game.Position(npc));
        game.World.Spatial.Remove(player);
        game.World.World.Destroy(player);
        game.Run(90);

        Assert.Equal(home, game.Position(npc));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(10)]
    [InlineData(80)]
    public void A_second_player_waits_for_the_npc_and_both_scenes_play_whole(int ticksLater)
    {
        var game = new Game(
            holds: true,
            new WalkCommand(DialogueQuestTestKit.Plain, Direction.Down, 6),
            new SayCommand(new("event.hello")),
            new WalkCommand(DialogueQuestTestKit.Plain, Direction.Up, 6)
        );
        var first = game.Join(1);
        var second = game.Join(2);
        var npc = game.World.AddNpc(50, new TilePosition(6, 1), DialogueQuestTestKit.Plain);
        var home = game.Position(npc);
        var there = home.Y + (6 * WorldUnits.PerTile);

        game.Use(first);
        game.Run(ticksLater);
        game.Use(second);
        game.Run(200);

        // The first has the NPC: it walked its whole way, and the second has not started.
        Assert.Equal(there, game.Position(npc).Y);
        Assert.Equal(1, game.Prompt(first).Step);
        Assert.Equal(0, game.Prompt(second).Step);

        game.Continue(first);
        game.Run(400);
        Assert.Equal(1, game.Prompt(second).Step);
        Assert.Equal(there, game.Position(npc).Y);

        game.Continue(second);
        game.Run(200);
        Assert.False(game.Prompt(first).IsOpen);
        Assert.False(game.Prompt(second).IsOpen);
        Assert.Equal(home, game.Position(npc));
    }

    [Fact]
    public void A_scene_that_waited_too_long_goes_on_without_moving_the_npc()
    {
        var game = new Game(
            holds: true,
            new WalkCommand(DialogueQuestTestKit.Plain, Direction.Down, 2),
            new SayCommand(new("event.hello"))
        );
        var first = game.Join(1);
        var second = game.Join(2);
        var npc = game.World.AddNpc(50, new TilePosition(6, 2), DialogueQuestTestKit.Plain);
        var home = game.Position(npc);

        game.Use(first);
        game.Run(5);
        game.Use(second);
        game.Run(700);

        Assert.Equal(1, game.Prompt(second).Step);
        Assert.Equal(home.Y + (2 * WorldUnits.PerTile), game.Position(npc).Y);
    }

    [Fact]
    public void An_npc_walks_back_around_the_corner_it_came()
    {
        var game = new Game(
            holds: true,
            new WalkCommand(DialogueQuestTestKit.Plain, Direction.Down, 2),
            new WalkCommand(DialogueQuestTestKit.Plain, Direction.Right, 2)
        );
        var player = game.Join(1);
        var npc = game.World.AddNpc(50, new TilePosition(5, 2), DialogueQuestTestKit.Plain);
        var home = game.Position(npc);

        game.Use(player);
        game.Run(200);

        Assert.Equal(home, game.Position(npc));
    }

    [Fact]
    public void A_scene_that_never_ends_lets_the_player_go_after_two_minutes()
    {
        var game = new Game(holds: true, new RepeatCommand([new WaitCommand(30)]));
        var player = game.Join(1);
        game.Use(player);
        game.Run(EventSystem.MaxHeldTicks - 30);
        Assert.True(game.Prompt(player).IsOpen);

        game.Run(60);

        Assert.False(game.Prompt(player).IsOpen);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void An_npc_a_scene_walked_back_itself_stays_home_afterwards(int rounds)
    {
        EventCommand[] there =
        [
            new WalkCommand(DialogueQuestTestKit.Plain, Direction.Down, 3),
            new SayCommand(new("event.hello")),
        ];
        EventCommand[] back = [new WalkCommand(DialogueQuestTestKit.Plain, Direction.Up, 3)];
        var game = new Game(holds: true, [.. Enumerable.Repeat(there.Concat(back), rounds).SelectMany(static x => x)]);
        var player = game.Join(1);
        var npc = game.World.AddNpc(50, new TilePosition(6, 1), DialogueQuestTestKit.Plain);
        var home = game.Position(npc);
        game.Use(player);
        for (var round = 0; round < rounds; round++)
        {
            game.Run(120);
            game.Continue(player);
        }

        for (var tick = 0; tick < 200 && game.Prompt(player).IsOpen; tick++)
        {
            game.Run(1);
        }

        Assert.False(game.Prompt(player).IsOpen);
        for (var tick = 0; tick < 200; tick++)
        {
            Assert.Equal(home, game.Position(npc));
            game.Run(1);
        }
    }

    [Fact]
    public void A_long_wait_that_does_not_repeat_is_left_to_finish()
    {
        var game = new Game(
            holds: true,
            new WaitCommand(EventSystem.MaxHeldTicks + 300),
            new SayCommand(new("event.hello"))
        );
        var player = game.Join(1);

        game.Use(player);
        game.Run(EventSystem.MaxHeldTicks + 330);

        Assert.True(game.Prompt(player).IsOpen);
        Assert.Equal(1, game.Prompt(player).Step);
    }

    [Fact]
    public void Effects_play_where_the_command_says_and_music_is_told_to_the_player()
    {
        var sparkle = new ContentId<VisualEffectDefinition>(Guid.Parse("e27f0000-0000-4000-8000-0000000000a1"));
        var game = new Game(
            holds: false,
            new VisualCommand(sparkle, AtEvent: true, default),
            new VisualCommand(sparkle, AtEvent: false, DialogueQuestTestKit.Plain),
            new MusicCommand(default)
        );
        var player = game.Join(1);
        var npc = game.World.AddNpc(50, new TilePosition(6, 2), DialogueQuestTestKit.Plain);

        game.Use(player);

        var shown = game.World.Events<VisualCueEvent>().ToArray();
        Assert.Equal(2, shown.Length);
        Assert.Equal((EntityHandle.None, new TilePosition(3, 3).ToWorldCenter()), (shown[0].Entity, shown[0].At));
        Assert.Equal((npc, game.Position(npc)), (shown[1].Entity, shown[1].At));
        Assert.Single(game.World.Events<EventCueEvent>().ToArray());
    }

    [Fact]
    public void Spawned_npcs_top_up_to_the_count_and_leave_when_removed_or_killed()
    {
        var game = new Game(
            holds: false,
            new SpawnNpcCommand(DialogueQuestTestKit.Plain, 2),
            new SayCommand(new("event.hello")),
            new RemoveNpcCommand(DialogueQuestTestKit.Plain)
        );
        var player = game.Join(1);
        var placed = game.World.AddNpc(50, new TilePosition(9, 9), DialogueQuestTestKit.Plain);

        game.Use(player);
        game.RunWhole(2);
        var spawned = game.Npcs().Where(npc => npc != placed).ToArray();
        Assert.Equal(2, spawned.Length);

        using (var write = game.World.World.Write<NpcState>(spawned[0]))
        {
            write.Value = write.Value with { RespawnTick = long.MaxValue };
        }

        game.RunWhole(2);
        Assert.Equal([spawned[1]], game.Npcs().Where(npc => npc != placed));

        game.Continue(player);
        game.RunWhole(3);

        Assert.Equal([placed], game.Npcs());
    }

    [Fact]
    public void Running_a_spawn_again_does_not_crowd_the_map()
    {
        var game = new Game(holds: false, new SpawnNpcCommand(DialogueQuestTestKit.Plain, 3));
        var player = game.Join(1);

        for (var time = 0; time < 3; time++)
        {
            game.Use(player);
            game.RunWhole(3);
        }

        Assert.Equal(3, game.Npcs().Length);
    }

    [Fact]
    public void A_hidden_npc_is_gone_for_one_player_only_and_is_remembered()
    {
        var game = new Game(holds: false, new HideNpcCommand(DialogueQuestTestKit.Plain, true));
        var player = game.Join(1);
        var other = game.Join(2);
        var npc = game.World.AddNpc(50, new TilePosition(6, 2), DialogueQuestTestKit.Plain);

        game.Use(player);
        game.RunWhole(2);

        Assert.True(NpcSight.Apart(game.World.World, player, npc));
        Assert.True(NpcSight.Apart(game.World.World, npc, player));
        Assert.False(NpcSight.Apart(game.World.World, other, npc));
        Assert.True(
            game.World.Variables.GetSwitch(
                VariableScope.Character,
                game.World.World.Entities.Key(player).Value,
                $"npc_hidden.{DialogueQuestTestKit.Plain.Value:N}"
            )
        );
    }

    [Fact]
    public void A_character_that_comes_back_still_has_the_npc_hidden_until_shown()
    {
        // A restart: the variables are all that is left.
        var again = new Game(holds: false, new HideNpcCommand(DialogueQuestTestKit.Plain, false));
        var back = again.World.AddPlayer(1, Start);
        again.World.Variables.SetSwitch(
            VariableScope.Character,
            again.World.World.Entities.Key(back).Value,
            $"npc_hidden.{DialogueQuestTestKit.Plain.Value:N}",
            true
        );
        again.RunWhole(2);
        var there = again.World.AddNpc(50, new TilePosition(6, 2), DialogueQuestTestKit.Plain);
        Assert.True(NpcSight.Apart(again.World.World, back, there));

        again.Use(back);
        again.RunWhole(2);
        Assert.False(NpcSight.Apart(again.World.World, back, there));
    }

    [Fact]
    public void A_scene_holds_the_player_through_a_wait_and_ignores_their_input()
    {
        var game = new Game(holds: true, new WaitCommand(20));
        var player = game.Join(1);
        var from = game.Position(player);

        game.Use(player);
        game.Run(1);
        game.World.AddCommand(
            new MoveCommand(player, 1, Contracts.Movement.Free.Heading.Right.Value, MovementMode.Walk)
        );
        game.Run(5);
        Assert.Equal(from, game.Position(player));

        game.Run(30);
        Assert.False(game.Prompt(player).IsOpen);
    }

    [Fact]
    public void An_event_changes_the_look_of_a_character_only_to_one_their_class_offers()
    {
        var game = new Game(
            holds: false,
            new LookCommand(DialogueQuestTestKit.HeroLook),
            new LookCommand(new(Guid.Parse("10000000-0000-4000-8000-0000000000ff")))
        );
        var player = game.Join(1);

        game.Use(player);

        Assert.Equal(DialogueQuestTestKit.HeroLook, game.World.World.Read<Appearance>(player).Look);
    }

    [Fact]
    public void A_title_and_name_colour_are_shown_and_remembered()
    {
        var game = new Game(
            holds: false,
            new TitleCommand(new("event.title")),
            new NameColorCommand(new LookTint(255, 215, 0))
        );
        var player = game.Join(1);

        game.Use(player);

        var style = game.World.World.Read<NameStyle>(player);
        Assert.Equal(("event.title", 0xFFFFD700u), (style.Title.ToString(), style.Color));
        var saved = new List<ModuleSaveSection>();
        var scope = new SaveScope(game.World.Content, new Core.Time.Tick(1));
        game.World.World.Components.CaptureSaved(game.World.World, player, in scope, saved);
        var section = Assert.Single(saved, s => s.Name == "rpg.name_style");
        using (var write = game.World.World.Write<NameStyle>(player))
        {
            write.Value = default;
        }

        Assert.True(game.World.World.Components.TryRestoreSaved(game.World.World, player, in scope, section));
        Assert.Equal(
            ("event.title", 0xFFFFD700u),
            (game.World.World.Read<NameStyle>(player).Title.ToString(), game.World.World.Read<NameStyle>(player).Color)
        );
    }

    [Fact]
    public void An_event_gives_a_quest_and_hands_it_in_once_its_goals_are_met()
    {
        var game = new Game(holds: false, new QuestCommand(DialogueQuestTestKit.ItemQuest, Finish: true));
        var player = game.World.AddPlayer(1, Start, DialogueQuestTestKit.Inventory((DialogueQuestTestKit.Pelt, 2)));
        game.Run(8);
        var gives = new Game(holds: false, new QuestCommand(DialogueQuestTestKit.ItemQuest, Finish: false));
        var taker = gives.Join(1);

        gives.Use(taker);
        Assert.Equal(DialogueQuestTestKit.ItemQuest, gives.World.World.Read<QuestLog>(taker)[0].Quest);

        // Not taken yet, so there is nothing to hand in.
        game.Use(player);
        Assert.Equal(2, DialogueQuestTestKit.Quantity(game.World, player, DialogueQuestTestKit.Pelt));

        using (var write = game.World.World.Write<QuestLog>(player))
        {
            write.Value = write.Value.With(0, new QuestEntry(DialogueQuestTestKit.ItemQuest, 0, 0, 0, 0, Done: false));
        }

        game.Use(player);

        Assert.True(game.World.World.Read<QuestLog>(player)[0].Done);
        Assert.Equal(0, DialogueQuestTestKit.Quantity(game.World, player, DialogueQuestTestKit.Pelt));
        Assert.Equal(5, DialogueQuestTestKit.Quantity(game.World, player, DialogueQuestTestKit.Gold));
    }

    [Fact]
    public void Each_line_keeps_its_own_text_code_values()
    {
        var game = new Game(
            holds: false,
            new NoticeCommand(new("event.gold")),
            new NoticeCommand(new("event.logs")),
            new NoticeCommand(new("event.gold")),
            new SayCommand(new("event.logs"))
        );
        var player = game.Join(1);
        var character = game.World.World.Entities.Key(player).Value;
        game.World.Variables.SetNumber(VariableScope.Character, character, "gold", 7);
        game.World.Variables.SetNumber(VariableScope.Character, character, "logs", 3);

        game.Use(player);

        Assert.Equal(
            ["7", "3", "7"],
            game.World.Events<EventCueEvent>().ToArray().Select(static cue => cue.Values[0].ToString())
        );
        Assert.Equal("3", game.World.World.Read<TextValues>(player)[0].ToString());
    }

    private static readonly LocalizationSet Words = new(
        ImmutableDictionary<string, LocalizationCatalog>.Empty.Add(
            "en",
            new LocalizationCatalog(
                "en",
                ImmutableDictionary<LocalizationKey, string>
                    .Empty.Add(new("event.gold"), "{var.gold} gold, {name}.")
                    .Add(new("event.logs"), "{var.logs} logs.")
            )
        ),
        "en"
    );

    [Fact]
    public void A_game_adds_its_own_condition_and_event_command()
    {
        var model = new GameBuilder().Add<RpgShared>().Add<MiningShared>().AddServer<MiningServer>().Build();
        var written = new EventPage
        {
            Conditions = [new MiningLevelCondition(2)],
            Commands = [new TrainMiningCommand(250)],
        };
        var options = ContentJson.Options(model.Effects);
        var read = JsonSerializer.Deserialize<EventPage>(JsonSerializer.Serialize(written, options), options)!;
        Assert.Equal(written.Conditions[0], Assert.Single(read.Conditions));
        var command = Assert.Single(read.Commands);
        Assert.Equal(written.Commands[0], command);

        var game = new Game(
            holds: false,
            model.Server().EventCommandHandlers,
            components => components.Register<MiningSkill>(model.Components.NumberOf<MiningSkill>()),
            command
        );
        game.World.World.Share(model.Server().ConditionHandlers);
        var player = game.Join(1);
        game.World.World.Add(player, new MiningSkill(1, 0));
        var context = new ConditionContext(game.World.World, game.World.Content, player);
        Assert.False(ConditionEvaluator.EvaluateAll(in context, read.Conditions).Passed);

        game.Use(player);
        game.Run(2);

        Assert.Equal(3, game.World.World.Read<MiningSkill>(player).Level);
        Assert.True(ConditionEvaluator.EvaluateAll(in context, read.Conditions).Passed);
    }

    private sealed class Game
    {
        private long _tick;

        public Game(bool holds, params EventCommand[] commands)
            : this(holds, null, null, commands) { }

        public Game(bool holds, EventCommandHandlers? handlers, params EventCommand[] commands)
            : this(holds, handlers, null, commands) { }

        public Game(
            bool holds,
            EventCommandHandlers? handlers,
            Action<ComponentRegistry>? registerComponents,
            params EventCommand[] commands
        )
        {
            var content = DialogueQuestTestKit.NewContent();
            var map = content.Maps.Items.Single(one => one.Definition.Id == CoreSystemTestKit.Map);
            var events = new DefinitionCatalog<EventDefinition>([
                new EventDefinition
                {
                    Id = Scene,
                    Name = new("event.name"),
                    Pages = [new EventPage { HoldsPlayer = holds, Commands = [.. commands] }],
                },
            ]);
            World = new DialogueQuestZone(
                new ContentSnapshot(
                    content.Revision,
                    content.SchemaVersion,
                    content.Definitions with
                    {
                        Events = events,
                        VisualEffects = new DefinitionCatalog<VisualEffectDefinition>([
                            new VisualEffectDefinition
                            {
                                Id = new(Guid.Parse("e27f0000-0000-4000-8000-0000000000a1")),
                                Name = new("effect.name"),
                            },
                        ]),
                    },
                    new MapCatalog([
                        new MapContent(
                            map.Definition with
                            {
                                Events =
                                [
                                    new EventPlacement(
                                        Guid.Parse("e1000000-0000-4000-8000-0000000000a1"),
                                        Scene,
                                        new TilePosition(3, 3)
                                    ),
                                ],
                            },
                            map.Chunks
                        ),
                    ]),
                    content.Assets,
                    content.Rules,
                    Words
                ),
                commands: handlers,
                registerComponents: registerComponents
            );
        }

        public DialogueQuestZone World { get; }

        public EntityHandle Join(int key)
        {
            var player = World.AddPlayer(key, Start);
            Run(8);
            return player;
        }

        public void Run(int ticks)
        {
            for (var i = 0; i < ticks; i++)
            {
                World.RunPhase(SystemPhase.Simulation, ++_tick);
            }
        }

        // Whole ticks, to the end, where NPCs come and go.
        public void RunWhole(int ticks)
        {
            for (var i = 0; i < ticks; i++)
            {
                World.RunPhase(SystemPhase.Simulation, ++_tick);
                World.RunPhase(SystemPhase.GlobalDomain, _tick);
            }
        }

        public void Use(EntityHandle player)
        {
            var map = World.Content.Maps.Items.Single(one =>
                one.Definition.Id == World.World.Read<Position>(player).Map
            );
            World.Face(player, map.Definition.Events[0].Position);
            World.AddCommand(new PlayerCommand<UseEvent>(player, 1, new UseEvent(0)));
            Run(1);
        }

        public void Continue(EntityHandle player)
        {
            World.AddCommand(
                new PlayerCommand<AnswerEvent>(player, 2, new AnswerEvent(Prompt(player).Step, AnswerEvent.Continue))
            );
            Run(1);
        }

        public EntityHandle[] Npcs()
        {
            var found = new List<EntityHandle>();
            foreach (var npc in World.World.Query<NpcState>())
            {
                found.Add(npc);
            }

            return [.. found];
        }

        public WorldPosition Position(EntityHandle entity) => World.World.Read<Position>(entity).World;

        public EventPrompt Prompt(EntityHandle player) => World.World.Read<EventViews>(player).Prompt;
    }
}
